// Runs in the page. Capture rules come from the host through the background script.
// A prevented click is left to the page. This script does not keep an extension list of its own.

import { getBrowser } from "./browserApi.js";
import { createBrowserIntent, IntentSource } from "./intake.js";
import { decideCapture, PageRequestHeaderCommand, parseCaptureSettings, type CaptureSettings } from "./captureRules.js";

let rules: CaptureSettings | null = null;

void getBrowser().runtime.sendMessage({ command: "GetSettings" }).then((response) => {
    const parsed = parseCaptureSettings(response);
    if (parsed !== null) {
        rules = parsed;
    }
});

document.addEventListener("click", (event) => {
    if (event.button !== 0 || rules === null) {
        return;
    }

    const url = clickedLink(event.target);
    if (url === null) {
        return;
    }

    const action = decideCapture({
        url,
        channel: "automatic",
        modifiers: {
            alt: event.altKey,
            ctrl: event.ctrlKey,
            shift: event.shiftKey,
            meta: event.metaKey,
        },
        extensions: rules.captureExtensions,
        siteExceptions: rules.siteExceptions,
        forceKey: rules.forceKey,
        preventKey: rules.preventKey,
    });
    if (action !== "send") {
        return;
    }

    event.preventDefault();
    event.stopPropagation();
    const referrer = location.href;
    void getBrowser().runtime.sendMessage(createBrowserIntent({
        url,
        source: IntentSource.BrowserClick,
        referrer: referrer.length > 0 ? referrer : undefined,
        cookieHeader: pageCookieHeader(),
    }));
}, true);

getBrowser().runtime.onMessage.addListener((message, sender, sendResponse) => {
    void sender;
    if (!isPageRequestHeader(message)) {
        return;
    }

    const reply: Record<string, string> = { command: PageRequestHeaderCommand };
    const header = pageCookieHeader();
    if (header !== undefined) {
        reply.cookieHeader = header;
    }

    sendResponse(reply);
});

function pageCookieHeader(): string | undefined {
    try {
        const header = document.cookie;
        if (header.length === 0) {
            return undefined;
        }

        return header;
    } catch {
        return undefined;
    }
}

function isPageRequestHeader(message: unknown): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === PageRequestHeaderCommand;
}

function clickedLink(target: EventTarget | null): string | null {
    if (!(target instanceof Element)) {
        return null;
    }

    const anchor = target.closest("a");
    if (anchor instanceof HTMLAnchorElement && anchor.href.length > 0) {
        return anchor.href;
    }

    return null;
}
