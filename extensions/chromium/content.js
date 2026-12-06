// Pure helpers for the extension and the node test. This file does not call browser APIs.
const NativeHostName = "com.idm.host";
const WatchedExtensionsKey = "watchedExtensions";
const IntentSource = {
    BrowserClick: "BrowserClick",
    ContextMenu: "ContextMenu",
    Selection: "Selection",
};
/**
 * Extensions seeded by the app's download categories, including zip.
 * General has an empty list there, so it adds nothing here.
 */
const DefaultWatchedExtensions = [
    "zip",
    "rar",
    "7z",
    "arj",
    "pdf",
    "doc",
    "docx",
    "xls",
    "xlsx",
    "ppt",
    "pptx",
    "txt",
    "rtf",
    "csv",
    "mp3",
    "wav",
    "flac",
    "aac",
    "ogg",
    "m4a",
    "wma",
    "exe",
    "msi",
    "msix",
    "apk",
    "mp4",
    "mkv",
    "avi",
    "mov",
    "wmv",
    "webm",
    "flv",
    "mpg",
    "mpeg",
];
/**
 * Returns every http, https, ftp, and mms address in selected text, in order.
 * A scheme outside that set is left out. Trailing punctuation that is not part of the address is removed.
 */
function collectLinks(text) {
    if (text.length === 0) {
        return [];
    }
    const pattern = /(?:https|http|ftp|mms):\/\/[^\s<>"']+/gi;
    const urls = [];
    for (const match of text.matchAll(pattern)) {
        const index = match.index ?? 0;
        if (index > 0 && isSchemeContinuation(text[index - 1] ?? "")) {
            continue;
        }
        const url = trimTrailing(match[0]);
        if (url !== null) {
            urls.push(url);
        }
    }
    return urls;
}
/**
 * True when the address has an allowed scheme and its file extension is in the watched list.
 * The match ignores case and a leading dot. The query and fragment are not part of the file name.
 * An empty list watches nothing.
 */
function isWatchedUrl(url, extensions) {
    if (extensions.length === 0) {
        return false;
    }
    const parsed = parseDownloadUrl(url);
    if (parsed?.extension == null) {
        return false;
    }
    const wanted = parsed.extension.toLowerCase();
    for (const listed of extensions) {
        const core = listed.trim().replace(/^\.+/, "").toLowerCase();
        if (core.length > 0 && core === wanted) {
            return true;
        }
    }
    return false;
}
/**
 * Native-messaging object the host already reads. The host uses url. source names match IntentSource in C#.
 */
function createIntentMessage(url, source, referrer) {
    const message = { url, source };
    if (referrer !== undefined && referrer.length > 0) {
        message.referrer = referrer;
    }
    const suggested = suggestedFileName(url);
    if (suggested !== null) {
        message.suggestedFileName = suggested;
    }
    return message;
}
function suggestedFileName(url) {
    const parsed = parseDownloadUrl(url);
    if (parsed?.extension == null || parsed.fileName == null) {
        return null;
    }
    return parsed.fileName;
}
function parseDownloadUrl(url) {
    const match = /^(https|http|ftp|mms):\/\/([^/?#]*)([^?#]*)/i.exec(url.trim());
    if (match === null) {
        return null;
    }
    if (hostOf(match[2] ?? "").length === 0) {
        return null;
    }
    const path = match[3] ?? "";
    const slash = path.lastIndexOf("/");
    const fileName = decodeName(slash >= 0 ? path.slice(slash + 1) : path);
    return {
        extension: extensionOfName(fileName),
        fileName: fileName.length > 0 ? fileName : null,
    };
}
function hostOf(authority) {
    const at = authority.lastIndexOf("@");
    const hostport = at >= 0 ? authority.slice(at + 1) : authority;
    if (hostport.startsWith("[")) {
        const end = hostport.indexOf("]");
        return end > 1 ? hostport.slice(1, end) : "";
    }
    const colon = hostport.lastIndexOf(":");
    return colon >= 0 ? hostport.slice(0, colon) : hostport;
}
function decodeName(raw) {
    if (raw.length === 0) {
        return "";
    }
    try {
        return decodeURIComponent(raw);
    }
    catch {
        return raw;
    }
}
function extensionOfName(name) {
    const dot = name.lastIndexOf(".");
    if (dot <= 0 || dot === name.length - 1) {
        return null;
    }
    return name.slice(dot + 1);
}
function isSchemeContinuation(character) {
    return /[A-Za-z0-9+.\-]/.test(character);
}
function trimTrailing(match) {
    let end = match.length;
    while (end > 0 && isDangling(match, end)) {
        end -= 1;
    }
    if (end === 0) {
        return null;
    }
    const scheme = match.indexOf("://");
    if (scheme < 0 || scheme + 3 >= end) {
        return null;
    }
    return end === match.length ? match : match.slice(0, end);
}
function isDangling(value, end) {
    const character = value[end - 1];
    switch (character) {
        case ".":
        case ",":
        case ";":
        case ":":
        case "!":
        case "?":
            return true;
        case ")":
            return isUnbalancedCloser(value, end, "(", ")");
        case "]":
            return isUnbalancedCloser(value, end, "[", "]");
        case "}":
            return isUnbalancedCloser(value, end, "{", "}");
        default:
            return false;
    }
}
function isUnbalancedCloser(value, end, open, close) {
    let opens = 0;
    let closes = 0;
    for (let index = 0; index < end; index += 1) {
        const character = value[index];
        if (character === open) {
            opens += 1;
        }
        else if (character === close) {
            closes += 1;
        }
    }
    return closes > opens;
}
// Pure capture rules. The extension list, site exceptions, and keys are arguments from the host.
// This file does not call browser APIs and does not store those lists.
const GetSettingsCommand = "GetSettings";
const DefaultForceKey = "Ctrl";
const DefaultPreventKey = "Alt";
/**
 * Reads the host's GetSettings payload.
 * A failed or incomplete payload returns null so the caller does not invent an extension list.
 */
function parseCaptureSettings(value) {
    if (typeof value !== "object" || value === null) {
        return null;
    }
    const record = value;
    if (record.ok !== true || !Array.isArray(record.captureExtensions) || !Array.isArray(record.siteExceptions)) {
        return null;
    }
    return {
        captureExtensions: record.captureExtensions.filter((item) => typeof item === "string"),
        siteExceptions: record.siteExceptions.filter((item) => typeof item === "string"),
        forceKey: readKey(record.forceKey, DefaultForceKey),
        preventKey: readKey(record.preventKey, DefaultPreventKey),
    };
}
/**
 * Decides whether a click becomes a download intent.
 * The prevent key leaves the event to the browser.
 * The force key sends even when the extension is not in the watched list.
 * A site exception blocks automatic capture only. A context menu still sends.
 * `extensions` is the caller's list, not a list kept by this module.
 */
function decideCapture(request) {
    if (request.channel !== "automatic") {
        return "send";
    }
    if (modifierIsDown(request.preventKey, request.modifiers)) {
        return "leave";
    }
    if (modifierIsDown(request.forceKey, request.modifiers)) {
        return "send";
    }
    if (siteIsExcluded(request.url, request.siteExceptions)) {
        return "leave";
    }
    return isWatchedUrl(request.url, request.extensions) ? "send" : "leave";
}
function readKey(value, fallback) {
    if (typeof value !== "string") {
        return fallback;
    }
    const trimmed = value.trim();
    return trimmed.length > 0 ? trimmed : fallback;
}
function modifierIsDown(name, modifiers) {
    switch (name.trim().toLowerCase()) {
        case "alt":
            return modifiers.alt;
        case "ctrl":
        case "control":
            return modifiers.ctrl;
        case "shift":
            return modifiers.shift;
        case "meta":
        case "win":
        case "windows":
            return modifiers.meta;
        default:
            return false;
    }
}
function siteIsExcluded(url, siteExceptions) {
    const host = hostOfUrl(url);
    if (host === null) {
        return false;
    }
    for (const pattern of siteExceptions) {
        if (maskMatches(pattern, host)) {
            return true;
        }
    }
    return false;
}
function hostOfUrl(url) {
    const match = /^[a-z][a-z0-9+.-]*:\/\/([^/?#]*)/i.exec(url.trim());
    if (match === null) {
        return null;
    }
    const authority = match[1] ?? "";
    const at = authority.lastIndexOf("@");
    const hostport = at >= 0 ? authority.slice(at + 1) : authority;
    if (hostport.startsWith("[")) {
        const end = hostport.indexOf("]");
        return end > 1 ? hostport.slice(1, end) : null;
    }
    const colon = hostport.lastIndexOf(":");
    const host = colon >= 0 ? hostport.slice(0, colon) : hostport;
    return host.length > 0 ? host : null;
}
function maskMatches(mask, host) {
    const pattern = mask.trim().toLowerCase();
    const value = host.toLowerCase();
    if (pattern.length === 0 || value.length === 0) {
        return false;
    }
    let patternIndex = 0;
    let hostIndex = 0;
    let starIndex = -1;
    let hostAfterStar = 0;
    while (hostIndex < value.length) {
        if (patternIndex < pattern.length && pattern[patternIndex] === "*") {
            starIndex = patternIndex;
            hostAfterStar = hostIndex;
            patternIndex += 1;
            continue;
        }
        if (patternIndex < pattern.length && pattern[patternIndex] === value[hostIndex]) {
            patternIndex += 1;
            hostIndex += 1;
            continue;
        }
        if (starIndex < 0) {
            return false;
        }
        hostAfterStar += 1;
        patternIndex = starIndex + 1;
        hostIndex = hostAfterStar;
    }
    while (patternIndex < pattern.length && pattern[patternIndex] === "*") {
        patternIndex += 1;
    }
    return patternIndex === pattern.length;
}
// Runs in the page. Capture rules come from the host through the service worker.
// A prevented click is left to the browser. This script does not keep an extension list of its own.


let rules = null;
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
    const message = {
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
function clickedLink(target) {
    if (!(target instanceof Element)) {
        return null;
    }
    const anchor = target.closest("a");
    if (anchor instanceof HTMLAnchorElement && anchor.href.length > 0) {
        return anchor.href;
    }
    return null;
}
