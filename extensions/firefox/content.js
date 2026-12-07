// One adapter over the chrome namespace and the browser namespace.
// Capture scripts call getBrowser and do not keep a second implementation.
/**
 * Returns the extension API for this process.
 * Firefox exposes browser, which returns promises. Chrome exposes chrome, which uses callbacks.
 */
function getBrowser() {
    const promiseApi = readNamespace("browser");
    if (promiseApi !== undefined) {
        return adapt(promiseApi, "promise");
    }
    const callbackApi = readNamespace("chrome");
    if (callbackApi !== undefined) {
        return adapt(callbackApi, "callback");
    }
    throw new Error("Neither browser nor chrome is available.");
}
function readNamespace(name) {
    const scope = globalThis;
    const candidate = scope[name];
    if (candidate?.runtime === undefined || candidate.contextMenus === undefined) {
        return undefined;
    }
    return candidate;
}
function adapt(raw, style) {
    return {
        runtime: {
            sendNativeMessage(hostName, message) {
                return send(style, raw.runtime, raw.runtime, raw.runtime.sendNativeMessage, [hostName, message]);
            },
            sendMessage(message) {
                return send(style, raw.runtime, raw.runtime, raw.runtime.sendMessage, [message]);
            },
            onMessage: raw.runtime.onMessage,
            onInstalled: raw.runtime.onInstalled,
        },
        tabs: {
            sendMessage(tabId, message, frameId) {
                if (raw.tabs === undefined) {
                    return Promise.resolve(undefined);
                }
                const args = frameId === undefined
                    ? [tabId, message]
                    : [tabId, message, { frameId }];
                return send(style, raw.tabs, raw.runtime, raw.tabs.sendMessage, args);
            },
        },
        contextMenus: {
            removeAll() {
                if (style === "promise") {
                    return Promise.resolve(raw.contextMenus.removeAll()).then(() => undefined);
                }
                return new Promise((resolve) => {
                    raw.contextMenus.removeAll(() => {
                        resolve();
                    });
                });
            },
            create(properties) {
                if (style === "promise") {
                    return Promise.resolve(raw.contextMenus.create(properties)).then(() => undefined);
                }
                raw.contextMenus.create(properties);
                return Promise.resolve();
            },
            onClicked: raw.contextMenus.onClicked,
        },
        webRequest: {
            onResponseStarted: {
                addListener(callback, filter) {
                    const events = raw.webRequest?.onResponseStarted;
                    if (events === undefined) {
                        return;
                    }
                    events.addListener(callback, {
                        urls: [...filter.urls],
                        types: filter.types === undefined ? undefined : [...filter.types],
                    });
                },
            },
        },
        downloads: raw.downloads === undefined ? undefined : downloadApi(raw.downloads, raw.runtime, style),
    };
}
function downloadApi(downloads, runtime, style) {
    return {
        onDeterminingFilename: {
            addListener(callback) {
                downloads.onDeterminingFilename.addListener((item, suggest) => {
                    const address = typeof item.finalUrl === "string" && item.finalUrl.length > 0
                        ? item.finalUrl
                        : item.url;
                    callback({
                        id: item.id,
                        url: address,
                        filename: item.filename,
                        referrer: item.referrer,
                    }, suggest);
                });
            },
        },
        cancel(id) {
            return send(style, downloads, runtime, downloads.cancel, [id]);
        },
        erase(id) {
            return send(style, downloads, runtime, downloads.erase, [{ id }]);
        },
    };
}
function send(style, owner, runtime, method, args) {
    if (style === "promise") {
        return Promise.resolve()
            .then(() => method.apply(owner, args))
            .then((response) => response, () => undefined);
    }
    return new Promise((resolve) => {
        method.apply(owner, [...args, (response) => {
                void runtime.lastError;
                resolve(response);
            }]);
    });
}
// One browser intent shape for Chromium and Firefox.
// The host reads these fields. The cookie jar is not part of this message.
// cookieHeader is the request header for this document host, and only for a user click.
const IntentField = {
    url: "url",
    source: "source",
    referrer: "referrer",
    userAgent: "userAgent",
    suggestedFileName: "suggestedFileName",
    cookieHeader: "cookieHeader",
};
const clickSources = new Set(["BrowserClick", "ContextMenu"]);
/** Native source name for a quality chosen in the video panel. Matches IntentSource.VideoPanel. */
const VideoPanelSource = "VideoPanel";
function isUserClickSource(source) {
    return clickSources.has(source);
}
/**
 * Builds the native-message object. Selection is not one request click, so its cookie header is left out.
 * A cookie jar property is never written.
 */
function createBrowserIntent(input) {
    const message = {
        [IntentField.url]: input.url,
        [IntentField.source]: input.source,
    };
    assign(message, IntentField.referrer, input.referrer);
    assign(message, IntentField.userAgent, input.userAgent);
    assign(message, IntentField.suggestedFileName, input.suggestedFileName);
    if (isUserClickSource(input.source)) {
        assign(message, IntentField.cookieHeader, input.cookieHeader);
    }
    return message;
}
/**
 * One VideoPanel message for the host. The download URL is the media address.
 * The page address is the referrer and is never used as the download URL.
 * A server file name is the suggestion when one was sent. Otherwise the page title is the suggestion.
 * The file-info dialog edits that name. No byte range is included, so the file starts at the beginning.
 * This function does not build a video-host address from an id and does not download the file.
 */
function createVideoPanelIntent(input) {
    const serverName = input.serverFileName?.trim() ?? "";
    let suggestedFileName;
    if (serverName.length > 0) {
        suggestedFileName = serverName;
    }
    else {
        const pageTitle = input.pageTitle?.trim() ?? "";
        if (pageTitle.length > 0) {
            suggestedFileName = pageTitle;
        }
    }
    const pageAddress = input.pageAddress.trim();
    const userAgent = input.userAgent?.trim() ?? "";
    return createBrowserIntent({
        url: input.mediaUrl.trim(),
        source: VideoPanelSource,
        referrer: pageAddress.length > 0 ? pageAddress : undefined,
        userAgent: userAgent.length > 0 ? userAgent : undefined,
        suggestedFileName,
    });
}
function assign(message, key, value) {
    if (value !== undefined && value.length > 0) {
        message[key] = value;
    }
}
// Pure helpers for the extension and the node test. This file does not call browser APIs.

const NativeHostName = "com.idm.manager.host";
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
 * Native message for the host. Field names come from intent.ts and match both browsers.
 * source names match IntentSource in C#. The cookie jar is not included.
 * cookieHeader is set only for BrowserClick and ContextMenu.
 */
function createIntentMessage(url, source, referrer, userAgent, cookieHeader) {
    const suggested = suggestedFileName(url);
    const input = {
        url,
        source,
        referrer,
        userAgent,
        suggestedFileName: suggested ?? undefined,
        cookieHeader,
    };
    return createBrowserIntent(input);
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
const LeaveToBrowserCommand = "LeaveToBrowser";
const PageRequestHeaderCommand = "PageRequestHeader";
const DefaultForceKey = "Ctrl";
const DefaultPreventKey = "Alt";
/**
 * Used when the host has not stored a capture list yet.
 * Matches the categories seeded for a new library.
 */
const DefaultCaptureExtensions = [
    "zip", "rar", "7z", "arj",
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "csv",
    "mp3", "wav", "flac", "aac", "ogg", "m4a", "wma",
    "exe", "msi", "msix", "apk",
    "mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "mpg", "mpeg",
];
function withDefaultExtensions(settings) {
    if (settings.captureExtensions.length > 0) {
        return settings;
    }
    return {
        ...settings,
        captureExtensions: DefaultCaptureExtensions,
    };
}
/**
 * True when Chrome's own download should be handed to the app.
 * A blob or data address cannot be fetched again, so it stays in the browser.
 */
function isCapturedDownload(url, filename, extensions) {
    if (extensions.length === 0) {
        return false;
    }
    const address = url.trim().toLowerCase();
    if (address.startsWith("blob:") || address.startsWith("data:")) {
        return false;
    }
    if (isWatchedUrl(url, extensions)) {
        return true;
    }
    const fromName = extensionOfName(filename);
    if (fromName === null) {
        return false;
    }
    for (const listed of extensions) {
        const core = listed.trim().replace(/^\.+/, "").toLowerCase();
        if (core.length > 0 && core === fromName) {
            return true;
        }
    }
    return false;
}
function extensionOfName(filename) {
    const trimmed = filename.trim();
    if (trimmed.length === 0) {
        return null;
    }
    const slash = Math.max(trimmed.lastIndexOf("/"), trimmed.lastIndexOf("\\"));
    const base = slash >= 0 ? trimmed.slice(slash + 1) : trimmed;
    const dot = base.lastIndexOf(".");
    if (dot <= 0 || dot === base.length - 1) {
        return null;
    }
    return base.slice(dot + 1).toLowerCase();
}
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
// Runs in the page. Capture rules come from the host through the background script.
// A prevented click is left to the page. This script does not keep an extension list of its own.



const GetObservedRequestsCommand = "GetObservedRequests";
const MediaWatchCommand = "MediaWatch";
const MediaRequestsChangedCommand = "MediaRequestsChanged";
const videoPanelId = "idm-video-panel";
const SelectQualityCommand = "SelectQuality";
let rules = null;
let mediaPlaying = false;
let publishGeneration = 0;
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
        if (isCapturedDownload(url, "", rules.captureExtensions)) {
            void getBrowser().runtime.sendMessage({ command: LeaveToBrowserCommand, url });
        }
        return;
    }
    const referrer = location.href;
    void getBrowser().runtime.sendMessage(createBrowserIntent({
        url,
        source: IntentSource.BrowserClick,
        referrer: referrer.length > 0 ? referrer : undefined,
        cookieHeader: pageCookieHeader(),
    }));
}, true);
document.addEventListener("play", (event) => {
    if (!(event.target instanceof HTMLMediaElement)) {
        return;
    }
    mediaPlaying = true;
    void publishMediaWatch();
}, true);
document.addEventListener("DOMContentLoaded", () => {
    markIfAlreadyPlaying();
}, { once: true });
getBrowser().runtime.onMessage.addListener((message, sender, sendResponse) => {
    void sender;
    if (isPageRequestHeader(message)) {
        const reply = { command: PageRequestHeaderCommand };
        const header = pageCookieHeader();
        if (header !== undefined) {
            reply.cookieHeader = header;
        }
        sendResponse(reply);
        return;
    }
    if (isMediaRequestsChanged(message)) {
        if (mediaPlaying) {
            void publishMediaWatch();
        }
        sendResponse({ ok: true });
    }
});
function pageCookieHeader() {
    try {
        const header = document.cookie;
        if (header.length === 0) {
            return undefined;
        }
        return header;
    }
    catch {
        return undefined;
    }
}
function markIfAlreadyPlaying() {
    const elements = document.querySelectorAll("video, audio");
    for (let index = 0; index < elements.length; index += 1) {
        const element = elements[index];
        if (element instanceof HTMLMediaElement && !element.paused) {
            mediaPlaying = true;
            void publishMediaWatch();
            return;
        }
    }
}
async function publishMediaWatch() {
    const generation = publishGeneration + 1;
    publishGeneration = generation;
    const listed = await getBrowser().runtime.sendMessage({ command: GetObservedRequestsCommand });
    if (generation !== publishGeneration) {
        return;
    }
    const urls = urlsFieldOf(listed);
    if (urls.length === 0) {
        hideVideoPanel();
        return;
    }
    const decision = await getBrowser().runtime.sendMessage({
        command: MediaWatchCommand,
        urls,
        suggestedFileName: pageTitle(),
        pageAddress: currentPageAddress(),
    });
    if (generation !== publishGeneration) {
        return;
    }
    if (!responseShowsPanel(decision)) {
        hideVideoPanel();
        return;
    }
    showVideoPanel(suggestedNameOf(decision), readQualities(decision));
}
function currentPageAddress() {
    try {
        const topWindow = window.top;
        if (topWindow !== null && topWindow.location.href.length > 0) {
            return topWindow.location.href;
        }
    }
    catch {
        // A cross-origin frame cannot read the top document.
    }
    return location.href;
}
function pageTitle() {
    try {
        const topWindow = window.top;
        if (topWindow !== null) {
            const title = topWindow.document.title.trim();
            if (title.length > 0) {
                return title;
            }
        }
    }
    catch {
        // A cross-origin frame cannot read the top document.
    }
    return document.title.trim();
}
function urlsFieldOf(response) {
    if (typeof response !== "object" || response === null) {
        return "";
    }
    const urls = response.urls;
    return typeof urls === "string" ? urls : "";
}
function responseShowsPanel(response) {
    return typeof response === "object" && response !== null && response.show === true;
}
function suggestedNameOf(response) {
    if (typeof response !== "object" || response === null) {
        return "";
    }
    const value = response.suggestedFileName;
    return typeof value === "string" ? value : "";
}
function showVideoPanel(suggestedFileName, qualities) {
    let panel = document.getElementById(videoPanelId);
    if (panel === null) {
        panel = document.createElement("div");
        panel.id = videoPanelId;
        panel.setAttribute("data-idm-video-panel", "open");
        panel.style.position = "fixed";
        panel.style.top = "12px";
        panel.style.right = "12px";
        panel.style.zIndex = "2147483646";
        panel.style.minWidth = "160px";
        panel.style.padding = "8px 12px";
        panel.style.background = "#102030";
        panel.style.color = "#ffffff";
        panel.style.font = "13px sans-serif";
        const label = document.createElement("div");
        label.textContent = "Download This Video";
        const name = document.createElement("div");
        name.setAttribute("data-idm-suggested-name", "");
        panel.append(label, name);
        (document.body ?? document.documentElement).append(panel);
    }
    const name = panel.querySelector("[data-idm-suggested-name]");
    if (name !== null) {
        name.textContent = suggestedFileName;
    }
    renderQualityChoices(panel, qualities);
}
function renderQualityChoices(panel, qualities) {
    const existing = panel.querySelector("[data-idm-quality-list]");
    if (qualities.length === 0) {
        existing?.remove();
        return;
    }
    const list = existing instanceof HTMLElement ? existing : document.createElement("div");
    list.setAttribute("data-idm-quality-list", "");
    list.setAttribute("role", "group");
    list.setAttribute("aria-label", "Available formats");
    list.replaceChildren();
    for (const quality of qualities) {
        list.append(createQualityChoice(quality));
    }
    if (list.parentElement !== panel) {
        panel.append(list);
    }
}
function createQualityChoice(quality) {
    const button = document.createElement("button");
    button.type = "button";
    button.textContent = quality.label;
    button.setAttribute("data-idm-quality-item", quality.id);
    button.setAttribute("data-idm-quality-url", quality.url);
    button.setAttribute("data-idm-page-address", quality.pageAddress);
    button.style.display = "block";
    button.style.marginTop = "6px";
    button.style.width = "100%";
    button.style.boxSizing = "border-box";
    button.style.padding = "4px 8px";
    button.style.border = "1px solid #3d5a73";
    button.style.color = "#ffffff";
    button.style.cursor = "pointer";
    button.style.font = "13px sans-serif";
    button.style.textAlign = "left";
    paintQualityChoice(button, quality.selected);
    button.addEventListener("click", (event) => {
        event.preventDefault();
        event.stopPropagation();
        recordQualityChoice(quality);
    });
    return button;
}
function paintQualityChoice(button, chosen) {
    if (chosen) {
        button.setAttribute("data-idm-quality-selected", "true");
        button.setAttribute("aria-pressed", "true");
        button.style.background = "#1d4e89";
        return;
    }
    button.removeAttribute("data-idm-quality-selected");
    button.setAttribute("aria-pressed", "false");
    button.style.background = "#0b1a28";
}
function panelSuggestedName() {
    const name = document.getElementById(videoPanelId)?.querySelector("[data-idm-suggested-name]");
    return name?.textContent?.trim() ?? "";
}
function recordQualityChoice(quality) {
    if (quality.id.length === 0 || quality.url.length === 0) {
        return;
    }
    markChosenQuality(quality.id);
    void getBrowser().runtime.sendMessage({
        command: SelectQualityCommand,
        id: quality.id,
    });
    // The media address is the download. The page title is only a suggested name.
    // Closing the tab does not send a cancel; the host owns the task after this message.
    void getBrowser().runtime.sendMessage(createVideoPanelIntent({
        mediaUrl: quality.url,
        pageAddress: quality.pageAddress,
        pageTitle: panelSuggestedName(),
    }));
}
function markChosenQuality(itemId) {
    const panel = document.getElementById(videoPanelId);
    if (panel === null) {
        return;
    }
    const buttons = panel.querySelectorAll("[data-idm-quality-item]");
    for (let index = 0; index < buttons.length; index += 1) {
        const button = buttons[index];
        if (!(button instanceof HTMLButtonElement)) {
            continue;
        }
        paintQualityChoice(button, button.getAttribute("data-idm-quality-item") === itemId);
    }
}
function readQualities(response) {
    if (typeof response !== "object" || response === null) {
        return [];
    }
    const value = response.qualities;
    if (!Array.isArray(value)) {
        return [];
    }
    const items = [];
    for (const entry of value) {
        const parsed = readQuality(entry);
        if (parsed !== null) {
            items.push(parsed);
        }
    }
    return items;
}
function readQuality(value) {
    if (typeof value !== "object" || value === null) {
        return null;
    }
    const record = value;
    if (typeof record.id !== "string" || record.id.length === 0) {
        return null;
    }
    if (typeof record.url !== "string" || record.url.length === 0) {
        return null;
    }
    if (typeof record.pageAddress !== "string") {
        return null;
    }
    if (typeof record.label !== "string") {
        return null;
    }
    return {
        id: record.id,
        url: record.url,
        pageAddress: record.pageAddress,
        label: record.label,
        selected: record.selected === true,
    };
}
function hideVideoPanel() {
    document.getElementById(videoPanelId)?.remove();
}
function isMediaRequestsChanged(message) {
    if (typeof message !== "object" || message === null) {
        return false;
    }
    return message.command === MediaRequestsChangedCommand;
}
function isPageRequestHeader(message) {
    if (typeof message !== "object" || message === null) {
        return false;
    }
    return message.command === PageRequestHeaderCommand;
}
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
