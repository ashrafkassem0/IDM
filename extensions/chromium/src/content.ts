// Runs in the page. Capture rules come from the host through the service worker.
// A prevented click is left to the browser. This script does not keep an extension list of its own.

import { IntentSource } from "./intake.js";
import { decideCapture, parseCaptureSettings, type CaptureSettings } from "./captureRules.js";

let rules: CaptureSettings | null = null;

chrome.runtime.sendMessage({ command: "GetSettings" }, (response) => {
    void chrome.runtime.lastError;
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
    const message: Record<string, string> = {
        url,
        source: IntentSource.BrowserClick,
    };
    if (referrer.length > 0) {
        message.referrer = referrer;
    }

    chrome.runtime.sendMessage(message, () => {
        void chrome.runtime.lastError;
    });
}, true);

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
