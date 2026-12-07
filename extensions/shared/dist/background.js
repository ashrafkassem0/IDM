// Service worker or event page. It asks the host for capture settings and forwards one intent per address.
// It does not transfer the file, and it does not keep the extension list after the worker stops.
// Media addresses this tab already requested are recorded here. The page title is only a suggested file name.
// A quality click sends one VideoPanel intent for that media address. Closing the tab does not cancel it.
import { getBrowser } from "./browserApi.js";
import { IntentSource, VideoPanelSource, collectLinks, createIntentMessage, } from "./intake.js";
import { DefaultCaptureExtensions, DefaultForceKey, DefaultPreventKey, GetSettingsCommand, LeaveToBrowserCommand, PageRequestHeaderCommand, decideCapture, isCapturedDownload, parseCaptureSettings, withDefaultExtensions, } from "./captureRules.js";
import { GetObservedRequestsCommand, MediaRequestsChangedCommand, MediaWatchCommand, MediaWatchField, createMediaWatchMessage, isMediaFileAddress, parseObservedUrlField, rememberObservedUrl, requestWatchFilter, shouldShowVideoPanel, } from "./mediaWatch.js";
import { SelectQualityCommand, assembleQualityList, chosenQualityId, flattenQualityItems, selectQualityItem, } from "./qualityList.js";
const noModifiers = { alt: false, ctrl: false, shift: false, meta: false };
const observedByTab = new Map();
const recordedByTab = new Map();
const pendingIntents = new Map();
const leftToBrowser = new Map();
let captureSettings = null;
let settingsRequest = null;
function sendIntent(url, source, referrer, cookieHeader) {
    const existing = pendingIntents.get(url);
    if (existing !== undefined) {
        return existing;
    }
    const userAgent = navigator.userAgent;
    const message = createIntentMessage(url, source, referrer, userAgent.length > 0 ? userAgent : undefined, cookieHeader);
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
function hostAccepted(response) {
    return typeof response === "object"
        && response !== null
        && response.ok === true;
}
function requestSettings() {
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
function contextMenuSends(url) {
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
function installDownloadHandoff() {
    const downloads = extensionApi.downloads;
    if (downloads === undefined) {
        return;
    }
    downloads.onDeterminingFilename.addListener((item, suggest) => {
        suggest();
        void takeDownload(item);
    });
}
async function takeDownload(item) {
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
function installMenus() {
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
async function handleMenuClick(info, tab) {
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
async function requestCookieHeader(tabId, frameId) {
    if (tabId === undefined) {
        return undefined;
    }
    try {
        const response = await getBrowser().tabs.sendMessage(tabId, { command: PageRequestHeaderCommand }, frameId);
        return readCookieHeader(response);
    }
    catch {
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
function noteObservedRequest(tabId, url, type) {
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
function sameUrls(left, right) {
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
function observedField(tabId) {
    if (tabId === undefined) {
        return "";
    }
    return (observedByTab.get(tabId) ?? []).join("\n");
}
function recordMediaReport(tabId, message, sender) {
    if (tabId === undefined) {
        return hiddenPanel();
    }
    const observed = new Set(observedByTab.get(tabId) ?? []);
    const built = createMediaWatchMessage(readClaimedUrls(message).filter((url) => observed.has(url)), readSuggestedFileName(message));
    if (built === null) {
        recordedByTab.delete(tabId);
        return hiddenPanel();
    }
    const urls = parseObservedUrlField(built[MediaWatchField.urls]);
    const previous = recordedByTab.get(tabId);
    const record = {
        urls,
        suggestedFileName: built[MediaWatchField.suggestedFileName] ?? "",
        groups: assembleQualityList(mediaQualityRequests(urls, readPageAddress(message, sender)), previous === undefined ? "" : chosenQualityId(previous.groups)),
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
function recordQualitySelection(tabId, message) {
    if (tabId === undefined) {
        return hiddenPanel();
    }
    const record = recordedByTab.get(tabId);
    if (record === undefined || !shouldShowVideoPanel(record.urls)) {
        recordedByTab.delete(tabId);
        return hiddenPanel();
    }
    const groups = selectQualityItem(record.groups, readQualityItemId(message));
    const stored = {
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
function hiddenPanel() {
    return { show: false, suggestedFileName: "", qualities: [] };
}
function mediaQualityRequests(urls, pageAddress) {
    const requests = [];
    for (const url of urls) {
        requests.push({ url, pageAddress });
    }
    return requests;
}
function readPageAddress(message, sender) {
    if (typeof message === "object" && message !== null) {
        const value = message.pageAddress;
        if (typeof value === "string" && value.trim().length > 0) {
            return value.trim();
        }
    }
    if (typeof sender === "object" && sender !== null) {
        const tab = sender.tab;
        if (tab !== undefined && typeof tab.url === "string" && tab.url.trim().length > 0) {
            return tab.url.trim();
        }
    }
    return "";
}
function readQualityItemId(message) {
    if (typeof message !== "object" || message === null) {
        return "";
    }
    const value = message.id;
    return typeof value === "string" ? value : "";
}
function readClaimedUrls(message) {
    if (typeof message !== "object" || message === null) {
        return [];
    }
    return parseObservedUrlField(message.urls);
}
function readSuggestedFileName(message) {
    if (typeof message !== "object" || message === null) {
        return "";
    }
    const value = message.suggestedFileName;
    return typeof value === "string" ? value : "";
}
function tabIdFrom(sender) {
    if (typeof sender !== "object" || sender === null) {
        return undefined;
    }
    const tab = sender.tab;
    if (tab === undefined || typeof tab.id !== "number" || !Number.isInteger(tab.id) || tab.id < 0) {
        return undefined;
    }
    return tab.id;
}
function isObservedRequestQuery(message) {
    return commandIs(message, GetObservedRequestsCommand);
}
function isMediaWatchReport(message) {
    return commandIs(message, MediaWatchCommand);
}
function isQualitySelection(message) {
    return commandIs(message, SelectQualityCommand);
}
function isVideoPanelIntent(message) {
    if (typeof message !== "object" || message === null) {
        return false;
    }
    const record = message;
    return record.source === VideoPanelSource && typeof record.url === "string" && record.url.length > 0;
}
/**
 * Forwards the panel message. The media address and the page referrer are copied as sent.
 * No cancel command is written here, and this function does not listen for the tab to close.
 */
function forwardVideoPanelIntent(message) {
    const userAgent = navigator.userAgent;
    const intent = {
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
function commandIs(message, command) {
    if (typeof message !== "object" || message === null) {
        return false;
    }
    return message.command === command;
}
function isSettingsRequest(message) {
    if (typeof message !== "object" || message === null) {
        return false;
    }
    return message.command === GetSettingsCommand;
}
function rememberLeftToBrowser(message) {
    if (typeof message !== "object" || message === null) {
        return;
    }
    const record = message;
    if (record.command !== LeaveToBrowserCommand || typeof record.url !== "string" || record.url.length === 0) {
        return;
    }
    leftToBrowser.set(record.url, Date.now());
}
function readBrowserClick(message) {
    if (typeof message !== "object" || message === null) {
        return null;
    }
    const record = message;
    if (record.source !== IntentSource.BrowserClick || typeof record.url !== "string" || record.url.length === 0) {
        return null;
    }
    const referrer = typeof record.referrer === "string" && record.referrer.length > 0
        ? record.referrer
        : undefined;
    return { url: record.url, referrer, cookieHeader: readCookieHeader(message) };
}
function readCookieHeader(message) {
    if (typeof message !== "object" || message === null) {
        return undefined;
    }
    const value = message.cookieHeader;
    if (typeof value !== "string" || value.length === 0) {
        return undefined;
    }
    return value;
}
