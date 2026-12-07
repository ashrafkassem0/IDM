// Service worker or event page. It asks the host for capture settings and forwards one intent per address.
// It does not transfer the file, and it does not keep the extension list after the worker stops.
// Media addresses this tab already requested are recorded here. The page title is only a suggested file name.
// A quality click sends one VideoPanel intent for that media address. Closing the tab does not cancel it.

import { getBrowser } from "./browserApi.js";
import {
    IntentSource,
    VideoPanelSource,
    collectLinks,
    createIntentMessage,
    type IntentSourceName,
} from "./intake.js";
import {
    DefaultCaptureExtensions,
    DefaultForceKey,
    DefaultPreventKey,
    GetSettingsCommand,
    LeaveToBrowserCommand,
    PageRequestHeaderCommand,
    decideCapture,
    isCapturedDownload,
    parseCaptureSettings,
    withDefaultExtensions,
    type CaptureModifiers,
    type CaptureSettings,
} from "./captureRules.js";
import {
    GetObservedRequestsCommand,
    MediaRequestsChangedCommand,
    MediaWatchCommand,
    MediaWatchField,
    createMediaWatchMessage,
    isMediaFileAddress,
    parseObservedUrlField,
    rememberObservedUrl,
    requestWatchFilter,
    shouldShowVideoPanel,
} from "../mediaWatch.js";
import {
    SelectQualityCommand,
    assembleQualityList,
    chosenQualityId,
    flattenQualityItems,
    selectQualityItem,
    type MediaQualityRequest,
    type QualityGroup,
    type QualityItem,
} from "../qualityList.js";

const noModifiers: CaptureModifiers = { alt: false, ctrl: false, shift: false, meta: false };

interface RecordedMedia {
    urls: readonly string[];
    suggestedFileName: string;
    groups: readonly QualityGroup[];
}

interface PanelState {
    show: boolean;
    suggestedFileName: string;
    qualities: QualityItem[];
}

const observedByTab = new Map<number, string[]>();
const recordedByTab = new Map<number, RecordedMedia>();
const pendingIntents = new Map<string, Promise<boolean>>();
const leftToBrowser = new Map<string, number>();

let captureSettings: CaptureSettings | null = null;
let settingsRequest: Promise<CaptureSettings | null> | null = null;

function sendIntent(url: string, source: IntentSourceName, referrer?: string, cookieHeader?: string): Promise<boolean> {
    const existing = pendingIntents.get(url);
    if (existing !== undefined) {
        return existing;
    }

    const userAgent = navigator.userAgent;
    const message = createIntentMessage(
        url,
        source,
        referrer,
        userAgent.length > 0 ? userAgent : undefined,
        cookieHeader,
    );
    const pending = getBrowser().runtime.sendNativeMessage("com.idm.manager.host", message)
        .then((response) => hostAccepted(response))
        .finally(() => {
            setTimeout(() => {
                if (pendingIntents.get(url) === pending) {
                    pendingIntents.delete(url);
                }
            }, 15000);
        });
    pendingIntents.set(url, pending);
    return pending;
}

function hostAccepted(response: unknown): boolean {
    return typeof response === "object"
        && response !== null
        && (response as { ok?: unknown }).ok === true;
}

function requestSettings(): Promise<CaptureSettings | null> {
    if (captureSettings !== null) {
        return Promise.resolve(captureSettings);
    }

    if (settingsRequest !== null) {
        return settingsRequest;
    }

    const pending = getBrowser()
        .runtime.sendNativeMessage("com.idm.manager.host", { command: GetSettingsCommand })
        .then((response) => {
            const parsed = parseCaptureSettings(response);
            if (parsed !== null) {
                captureSettings = withDefaultExtensions(parsed);
            }

            settingsRequest = null;
            return captureSettings;
        });
    settingsRequest = pending;
    return pending;
}

function contextMenuSends(url: string): boolean {
    const settings = captureSettings ?? {
        captureExtensions: [],
        siteExceptions: [],
        forceKey: DefaultForceKey,
        preventKey: DefaultPreventKey,
    };

    return decideCapture({
        url,
        channel: "contextMenu",
        modifiers: noModifiers,
        extensions: settings.captureExtensions,
        siteExceptions: settings.siteExceptions,
        forceKey: settings.forceKey,
        preventKey: settings.preventKey,
    }) === "send";
}

function installDownloadHandoff(): void {
    const downloads = extensionApi.downloads;
    if (downloads === undefined) {
        return;
    }

    downloads.onDeterminingFilename.addListener((item, suggest) => {
        suggest();
        void takeDownload(item);
    });
}

async function takeDownload(item: { id: number; url: string; filename: string; referrer?: string }): Promise<void> {
    await new Promise((resolve) => {
        setTimeout(resolve, 250);
    });
    if (leftToBrowser.has(item.url) && Date.now() - (leftToBrowser.get(item.url) ?? 0) < 15000) {
        return;
    }

    const settings = await requestSettings();
    const extensions = settings?.captureExtensions ?? DefaultCaptureExtensions;
    if (!isCapturedDownload(item.url, item.filename, extensions)) {
        return;
    }

    const accepted = await sendIntent(item.url, IntentSource.BrowserClick, item.referrer);
    if (!accepted) {
        return;
    }

    const downloads = extensionApi.downloads;
    if (downloads === undefined) {
        return;
    }

    await downloads.cancel(item.id);
    await downloads.erase(item.id);
}

function installMenus(): void {
    const menus = getBrowser().contextMenus;
    void menus.removeAll().then(() => {
        void menus.create({
            id: "idm-context-link",
            title: "Download link with Internet Download Manager",
            contexts: ["link"],
        });
        void menus.create({
            id: "idm-context-selection",
            title: "Download selected links with Internet Download Manager",
            contexts: ["selection"],
        });
    });
}

const extensionApi = getBrowser();

extensionApi.webRequest.onResponseStarted.addListener((details) => {
    noteObservedRequest(details.tabId, details.url, details.type);
}, requestWatchFilter());

extensionApi.runtime.onInstalled.addListener(() => {
    installMenus();
    void requestSettings();
});

void requestSettings();
installDownloadHandoff();

extensionApi.contextMenus.onClicked.addListener((info, tab) => {
    void handleMenuClick(info, tab);
});

async function handleMenuClick(
    info: { menuItemId: string | number; linkUrl?: string; selectionText?: string; pageUrl?: string; frameId?: number },
    tab?: { id?: number },
): Promise<void> {
    if (info.menuItemId === "idm-context-link" && typeof info.linkUrl === "string" && info.linkUrl.length > 0) {
        if (contextMenuSends(info.linkUrl)) {
            const header = await requestCookieHeader(tab?.id, info.frameId ?? 0);
            sendIntent(info.linkUrl, IntentSource.ContextMenu, info.pageUrl, header);
        }

        return;
    }

    if (info.menuItemId === "idm-context-selection" && typeof info.selectionText === "string") {
        for (const url of collectLinks(info.selectionText)) {
            if (contextMenuSends(url)) {
                sendIntent(url, IntentSource.Selection, info.pageUrl);
            }
        }
    }
}

async function requestCookieHeader(tabId: number | undefined, frameId: number): Promise<string | undefined> {
    if (tabId === undefined) {
        return undefined;
    }

    try {
        const response = await getBrowser().tabs.sendMessage(
            tabId,
            { command: PageRequestHeaderCommand },
            frameId,
        );
        return readCookieHeader(response);
    } catch {
        return undefined;
    }
}

extensionApi.runtime.onMessage.addListener((message, sender, sendResponse) => {
    if (isSettingsRequest(message)) {
        void requestSettings().then((settings) => {
            if (settings === null) {
                sendResponse({ ok: false });
                return;
            }

            sendResponse({
                ok: true,
                captureExtensions: [...settings.captureExtensions],
                siteExceptions: [...settings.siteExceptions],
                forceKey: settings.forceKey,
                preventKey: settings.preventKey,
            });
        });
        return true;
    }

    if (isObservedRequestQuery(message)) {
        sendResponse({ urls: observedField(tabIdFrom(sender)) });
        return;
    }

    if (isMediaWatchReport(message)) {
        sendResponse(recordMediaReport(tabIdFrom(sender), message, sender));
        return;
    }

    if (isQualitySelection(message)) {
        sendResponse(recordQualitySelection(tabIdFrom(sender), message));
        return;
    }

    if (isVideoPanelIntent(message)) {
        forwardVideoPanelIntent(message);
        return;
    }

    const click = readBrowserClick(message);
    if (click === null) {
        rememberLeftToBrowser(message);
        return;
    }

    sendIntent(click.url, IntentSource.BrowserClick, click.referrer, click.cookieHeader);
});

function noteObservedRequest(tabId: number, url: string, type: string): void {
    if (!Number.isInteger(tabId) || tabId < 0 || url.length === 0) {
        return;
    }

    const previous = observedByTab.get(tabId) ?? [];
    const next = rememberObservedUrl(previous, url, type);
    observedByTab.set(tabId, next);
    if (type === "main_frame") {
        recordedByTab.delete(tabId);
    }

    if (!sameUrls(previous, next) && isMediaFileAddress(url)) {
        void extensionApi.tabs.sendMessage(tabId, { command: MediaRequestsChangedCommand });
    }
}

function sameUrls(left: readonly string[], right: readonly string[]): boolean {
    if (left.length !== right.length) {
        return false;
    }

    for (let index = 0; index < left.length; index += 1) {
        if (left[index] !== right[index]) {
            return false;
        }
    }

    return true;
}

function observedField(tabId: number | undefined): string {
    if (tabId === undefined) {
        return "";
    }

    return (observedByTab.get(tabId) ?? []).join("\n");
}

function recordMediaReport(tabId: number | undefined, message: unknown, sender: unknown): PanelState {
    if (tabId === undefined) {
        return hiddenPanel();
    }

    const observed = new Set(observedByTab.get(tabId) ?? []);
    const built = createMediaWatchMessage(
        readClaimedUrls(message).filter((url) => observed.has(url)),
        readSuggestedFileName(message),
    );
    if (built === null) {
        recordedByTab.delete(tabId);
        return hiddenPanel();
    }

    const urls = parseObservedUrlField(built[MediaWatchField.urls]);
    const previous = recordedByTab.get(tabId);
    const record: RecordedMedia = {
        urls,
        suggestedFileName: built[MediaWatchField.suggestedFileName] ?? "",
        groups: assembleQualityList(
            mediaQualityRequests(urls, readPageAddress(message, sender)),
            previous === undefined ? "" : chosenQualityId(previous.groups),
        ),
    };
    recordedByTab.set(tabId, record);
    const stored = recordedByTab.get(tabId);
    if (stored === undefined || !shouldShowVideoPanel(stored.urls)) {
        return hiddenPanel();
    }

    return {
        show: true,
        suggestedFileName: stored.suggestedFileName,
        qualities: flattenQualityItems(stored.groups),
    };
}

function recordQualitySelection(tabId: number | undefined, message: unknown): PanelState {
    if (tabId === undefined) {
        return hiddenPanel();
    }

    const record = recordedByTab.get(tabId);
    if (record === undefined || !shouldShowVideoPanel(record.urls)) {
        recordedByTab.delete(tabId);
        return hiddenPanel();
    }

    const groups = selectQualityItem(record.groups, readQualityItemId(message));
    const stored: RecordedMedia = {
        urls: record.urls,
        suggestedFileName: record.suggestedFileName,
        groups,
    };
    recordedByTab.set(tabId, stored);
    return {
        show: true,
        suggestedFileName: stored.suggestedFileName,
        qualities: flattenQualityItems(groups),
    };
}

function hiddenPanel(): PanelState {
    return { show: false, suggestedFileName: "", qualities: [] };
}

function mediaQualityRequests(urls: readonly string[], pageAddress: string): MediaQualityRequest[] {
    const requests: MediaQualityRequest[] = [];
    for (const url of urls) {
        requests.push({ url, pageAddress });
    }

    return requests;
}

function readPageAddress(message: unknown, sender: unknown): string {
    if (typeof message === "object" && message !== null) {
        const value = (message as { pageAddress?: unknown }).pageAddress;
        if (typeof value === "string" && value.trim().length > 0) {
            return value.trim();
        }
    }

    if (typeof sender === "object" && sender !== null) {
        const tab = (sender as { tab?: { url?: unknown } }).tab;
        if (tab !== undefined && typeof tab.url === "string" && tab.url.trim().length > 0) {
            return tab.url.trim();
        }
    }

    return "";
}

function readQualityItemId(message: unknown): string {
    if (typeof message !== "object" || message === null) {
        return "";
    }

    const value = (message as { id?: unknown }).id;
    return typeof value === "string" ? value : "";
}

function readClaimedUrls(message: unknown): string[] {
    if (typeof message !== "object" || message === null) {
        return [];
    }

    return parseObservedUrlField((message as { urls?: unknown }).urls);
}

function readSuggestedFileName(message: unknown): string {
    if (typeof message !== "object" || message === null) {
        return "";
    }

    const value = (message as { suggestedFileName?: unknown }).suggestedFileName;
    return typeof value === "string" ? value : "";
}

function tabIdFrom(sender: unknown): number | undefined {
    if (typeof sender !== "object" || sender === null) {
        return undefined;
    }

    const tab = (sender as { tab?: { id?: unknown } }).tab;
    if (tab === undefined || typeof tab.id !== "number" || !Number.isInteger(tab.id) || tab.id < 0) {
        return undefined;
    }

    return tab.id;
}

function isObservedRequestQuery(message: unknown): boolean {
    return commandIs(message, GetObservedRequestsCommand);
}

function isMediaWatchReport(message: unknown): boolean {
    return commandIs(message, MediaWatchCommand);
}

function isQualitySelection(message: unknown): boolean {
    return commandIs(message, SelectQualityCommand);
}

function isVideoPanelIntent(message: unknown): message is {
    url: string;
    source: string;
    referrer?: string;
    suggestedFileName?: string;
    userAgent?: string;
} {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    const record = message as { url?: unknown; source?: unknown };
    return record.source === VideoPanelSource && typeof record.url === "string" && record.url.length > 0;
}

/**
 * Forwards the panel message. The media address and the page referrer are copied as sent.
 * No cancel command is written here, and this function does not listen for the tab to close.
 */
function forwardVideoPanelIntent(message: {
    url: string;
    source: string;
    referrer?: string;
    suggestedFileName?: string;
    userAgent?: string;
}): void {
    const userAgent = navigator.userAgent;
    const intent: Record<string, string> = {
        url: message.url,
        source: message.source,
    };
    if (typeof message.referrer === "string" && message.referrer.length > 0) {
        intent.referrer = message.referrer;
    }

    if (typeof message.suggestedFileName === "string" && message.suggestedFileName.length > 0) {
        intent.suggestedFileName = message.suggestedFileName;
    }

    const agent = typeof message.userAgent === "string" && message.userAgent.length > 0
        ? message.userAgent
        : userAgent;
    if (agent.length > 0) {
        intent.userAgent = agent;
    }

    void getBrowser().runtime.sendNativeMessage("com.idm.manager.host", intent);
}

function commandIs(message: unknown, command: string): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === command;
}

function isSettingsRequest(message: unknown): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === GetSettingsCommand;
}

function rememberLeftToBrowser(message: unknown): void {
    if (typeof message !== "object" || message === null) {
        return;
    }

    const record = message as { command?: unknown; url?: unknown };
    if (record.command !== LeaveToBrowserCommand || typeof record.url !== "string" || record.url.length === 0) {
        return;
    }

    leftToBrowser.set(record.url, Date.now());
}

function readBrowserClick(message: unknown): { url: string; referrer?: string; cookieHeader?: string } | null {
    if (typeof message !== "object" || message === null) {
        return null;
    }

    const record = message as { url?: unknown; source?: unknown; referrer?: unknown };
    if (record.source !== IntentSource.BrowserClick || typeof record.url !== "string" || record.url.length === 0) {
        return null;
    }

    const referrer = typeof record.referrer === "string" && record.referrer.length > 0
        ? record.referrer
        : undefined;
    return { url: record.url, referrer, cookieHeader: readCookieHeader(message) };
}

function readCookieHeader(message: unknown): string | undefined {
    if (typeof message !== "object" || message === null) {
        return undefined;
    }

    const value = (message as { cookieHeader?: unknown }).cookieHeader;
    if (typeof value !== "string" || value.length === 0) {
        return undefined;
    }

    return value;
}
