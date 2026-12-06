// Service worker or event page. It asks the host for capture settings and forwards one intent per address.
// It does not transfer the file, and it does not keep the extension list after the worker stops.

import { getBrowser } from "./browserApi.js";
import {
    IntentSource,
    collectLinks,
    createIntentMessage,
    type IntentSourceName,
} from "./intake.js";
import {
    DefaultForceKey,
    DefaultPreventKey,
    GetSettingsCommand,
    PageRequestHeaderCommand,
    decideCapture,
    parseCaptureSettings,
    type CaptureModifiers,
    type CaptureSettings,
} from "./captureRules.js";

const noModifiers: CaptureModifiers = { alt: false, ctrl: false, shift: false, meta: false };

let captureSettings: CaptureSettings | null = null;
let settingsRequest: Promise<CaptureSettings | null> | null = null;

function sendIntent(url: string, source: IntentSourceName, referrer?: string, cookieHeader?: string): void {
    const userAgent = navigator.userAgent;
    const message = createIntentMessage(
        url,
        source,
        referrer,
        userAgent.length > 0 ? userAgent : undefined,
        cookieHeader,
    );
    void getBrowser().runtime.sendNativeMessage("com.idm.host", message);
}

function requestSettings(): Promise<CaptureSettings | null> {
    if (captureSettings !== null) {
        return Promise.resolve(captureSettings);
    }

    if (settingsRequest !== null) {
        return settingsRequest;
    }

    const pending = getBrowser()
        .runtime.sendNativeMessage("com.idm.host", { command: GetSettingsCommand })
        .then((response) => {
            const parsed = parseCaptureSettings(response);
            if (parsed !== null) {
                captureSettings = parsed;
            }

            settingsRequest = null;
            return parsed;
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

extensionApi.runtime.onInstalled.addListener(() => {
    installMenus();
    void requestSettings();
});

void requestSettings();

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
    void sender;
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

    const click = readBrowserClick(message);
    if (click === null) {
        return;
    }

    sendIntent(click.url, IntentSource.BrowserClick, click.referrer, click.cookieHeader);
});

function isSettingsRequest(message: unknown): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === GetSettingsCommand;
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
