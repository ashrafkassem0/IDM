// Pure helpers for the extension and the node test. This file does not call browser APIs.

import {
    createBrowserIntent,
    createVideoPanelIntent,
    IntentField,
    isUserClickSource,
    VideoPanelSource,
    type BrowserIntentInput,
} from "../intent.js";

export { createBrowserIntent, createVideoPanelIntent, IntentField, isUserClickSource, VideoPanelSource };

export const NativeHostName = "com.idm.manager.host";

export const WatchedExtensionsKey = "watchedExtensions";

export const IntentSource = {
    BrowserClick: "BrowserClick",
    ContextMenu: "ContextMenu",
    Selection: "Selection",
} as const;

export type IntentSourceName = (typeof IntentSource)[keyof typeof IntentSource];

/**
 * Extensions seeded by the app's download categories, including zip.
 * General has an empty list there, so it adds nothing here.
 */
export const DefaultWatchedExtensions = [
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
] as const;

/**
 * Returns every http, https, ftp, and mms address in selected text, in order.
 * A scheme outside that set is left out. Trailing punctuation that is not part of the address is removed.
 */
export function collectLinks(text: string): string[] {
    if (text.length === 0) {
        return [];
    }

    const pattern = /(?:https|http|ftp|mms):\/\/[^\s<>"']+/gi;
    const urls: string[] = [];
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
export function isWatchedUrl(url: string, extensions: readonly string[]): boolean {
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
export function createIntentMessage(
    url: string,
    source: IntentSourceName,
    referrer?: string,
    userAgent?: string,
    cookieHeader?: string,
): Record<string, string> {
    const suggested = suggestedFileName(url);
    const input: BrowserIntentInput = {
        url,
        source,
        referrer,
        userAgent,
        suggestedFileName: suggested ?? undefined,
        cookieHeader,
    };
    return createBrowserIntent(input);
}

function suggestedFileName(url: string): string | null {
    const parsed = parseDownloadUrl(url);
    if (parsed?.extension == null || parsed.fileName == null) {
        return null;
    }

    return parsed.fileName;
}

interface DownloadUrlParts {
    extension: string | null;
    fileName: string | null;
}

function parseDownloadUrl(url: string): DownloadUrlParts | null {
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

function hostOf(authority: string): string {
    const at = authority.lastIndexOf("@");
    const hostport = at >= 0 ? authority.slice(at + 1) : authority;
    if (hostport.startsWith("[")) {
        const end = hostport.indexOf("]");
        return end > 1 ? hostport.slice(1, end) : "";
    }

    const colon = hostport.lastIndexOf(":");
    return colon >= 0 ? hostport.slice(0, colon) : hostport;
}

function decodeName(raw: string): string {
    if (raw.length === 0) {
        return "";
    }

    try {
        return decodeURIComponent(raw);
    } catch {
        return raw;
    }
}

function extensionOfName(name: string): string | null {
    const dot = name.lastIndexOf(".");
    if (dot <= 0 || dot === name.length - 1) {
        return null;
    }

    return name.slice(dot + 1);
}

function isSchemeContinuation(character: string): boolean {
    return /[A-Za-z0-9+.\-]/.test(character);
}

function trimTrailing(match: string): string | null {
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

function isDangling(value: string, end: number): boolean {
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

function isUnbalancedCloser(value: string, end: number, open: string, close: string): boolean {
    let opens = 0;
    let closes = 0;
    for (let index = 0; index < end; index += 1) {
        const character = value[index];
        if (character === open) {
            opens += 1;
        } else if (character === close) {
            closes += 1;
        }
    }

    return closes > opens;
}
