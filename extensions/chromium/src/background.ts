// Service worker. It asks the host for capture settings and forwards one intent per address.
// It does not transfer the file, and it does not keep the extension list after the worker stops.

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
    decideCapture,
    parseCaptureSettings,
    type CaptureModifiers,
    type CaptureSettings,
} from "./captureRules.js";

const noModifiers: CaptureModifiers = { alt: false, ctrl: false, shift: false, meta: false };

let captureSettings: CaptureSettings | null = null;
let settingsRequest: Promise<CaptureSettings | null> | null = null;

function sendIntent(url: string, source: IntentSourceName, referrer?: string): void {
    const message = createIntentMessage(url, source, referrer);
    chrome.runtime.sendNativeMessage("com.idm.host", message, () => {
        void chrome.runtime.lastError;
    });
}

function requestSettings(): Promise<CaptureSettings | null> {
    if (captureSettings !== null) {
        return Promise.resolve(captureSettings);
    }

    if (settingsRequest !== null) {
        return settingsRequest;
    }

    settingsRequest = new Promise((resolve) => {
        chrome.runtime.sendNativeMessage("com.idm.host", { command: GetSettingsCommand }, (response) => {
            void chrome.runtime.lastError;
            const parsed = parseCaptureSettings(response);
            if (parsed !== null) {
                captureSettings = parsed;
            }

            settingsRequest = null;
            resolve(parsed);
        });
    });

    return settingsRequest;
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
    chrome.contextMenus.removeAll(() => {
        chrome.contextMenus.create({
            id: "idm-context-link",
            title: "Download link with Internet Download Manager",
            contexts: ["link"],
        });
        chrome.contextMenus.create({
            id: "idm-context-selection",
            title: "Download selected links with Internet Download Manager",
            contexts: ["selection"],
        });
    });
}

chrome.runtime.onInstalled.addListener(() => {
    installMenus();
    void requestSettings();
});

void requestSettings();

chrome.contextMenus.onClicked.addListener((info) => {
    if (info.menuItemId === "idm-context-link" && typeof info.linkUrl === "string" && info.linkUrl.length > 0) {
        if (contextMenuSends(info.linkUrl)) {
            sendIntent(info.linkUrl, IntentSource.ContextMenu, info.pageUrl);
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
});

chrome.runtime.onMessage.addListener((message, sender, sendResponse) => {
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

    sendIntent(click.url, IntentSource.BrowserClick, click.referrer);
});

function isSettingsRequest(message: unknown): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === GetSettingsCommand;
}

function readBrowserClick(message: unknown): { url: string; referrer?: string } | null {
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
    return { url: record.url, referrer };
}
