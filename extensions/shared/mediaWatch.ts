// Pure filter for addresses the page already requested.
// The page title is a suggested file name. It is never turned into a download address.

export const GetObservedRequestsCommand = "GetObservedRequests";

export const MediaWatchCommand = "MediaWatch";

export const MediaRequestsChangedCommand = "MediaRequestsChanged";

export const MediaWatchField = {
    command: "command",
    urls: "urls",
    suggestedFileName: "suggestedFileName",
} as const;

const mediaExtensions = new Set([
    "mp4",
    "m4v",
    "mkv",
    "webm",
    "mov",
    "avi",
    "wmv",
    "flv",
    "mpg",
    "mpeg",
    "m2ts",
    "ts",
    "m3u8",
    "mpd",
    "m4s",
    "ogv",
    "3gp",
    "3g2",
    "f4v",
    "mp3",
    "m4a",
    "aac",
    "ogg",
    "opus",
    "wav",
    "flac",
    "wma",
    "aiff",
    "alac",
]);

const htmlExtensions = new Set(["html", "htm", "xhtml", "shtml"]);

const observedRequestLimit = 400;

/**
 * Match patterns for the MV3 request listener.
 * The strings stay here so the background script does not open its own request client.
 */
export function requestWatchFilter(): { urls: string[]; types: string[] } {
    return {
        urls: ["http://*/*", "https://*/*"],
        types: ["main_frame", "sub_frame", "media", "xmlhttprequest", "object", "other"],
    };
}

/**
 * Media-file addresses from a list of requests the page already made.
 * An html address is left out. Nothing is added that was not in the list.
 */
export function filterMediaRequests(observedUrls: readonly string[]): string[] {
    const accepted: string[] = [];
    const seen = new Set<string>();
    for (const url of observedUrls) {
        if (seen.has(url) || !isMediaFileAddress(url)) {
            continue;
        }

        seen.add(url);
        accepted.push(url);
    }

    return accepted;
}

/** True when the filtered list has at least one media address, so the panel may be shown. */
export function shouldShowVideoPanel(mediaUrls: readonly string[]): boolean {
    return mediaUrls.length > 0;
}

/**
 * Message for the background. `urls` are observed media addresses.
 * `suggestedFileName` is the page title and is not a download address.
 * An empty media list returns null so the caller does not show the panel.
 */
export function createMediaWatchMessage(
    observedUrls: readonly string[],
    pageTitle: string,
): Record<string, string> | null {
    const urls = filterMediaRequests(observedUrls);
    if (!shouldShowVideoPanel(urls)) {
        return null;
    }

    return {
        [MediaWatchField.command]: MediaWatchCommand,
        [MediaWatchField.urls]: urls.join("\n"),
        [MediaWatchField.suggestedFileName]: pageTitle.trim(),
    };
}

/** Splits the url field of a media-watch message. The field is empty when there is no list. */
export function parseObservedUrlField(value: unknown): string[] {
    if (typeof value !== "string" || value.length === 0) {
        return [];
    }

    return value.split("\n").filter((url) => url.length > 0);
}

export function isMediaFileAddress(url: string): boolean {
    const extension = fileExtension(url);
    if (extension === null || htmlExtensions.has(extension)) {
        return false;
    }

    return mediaExtensions.has(extension);
}

export function rememberObservedUrl(urls: readonly string[], url: string, type: string): string[] {
    if (url.length === 0) {
        return [...urls];
    }

    if (type === "main_frame") {
        return [url];
    }

    if (urls.includes(url)) {
        return [...urls];
    }

    const next = [...urls, url];
    if (next.length > observedRequestLimit) {
        return next.slice(next.length - observedRequestLimit);
    }

    return next;
}

function fileExtension(url: string): string | null {
    const match = /^(https|http):\/\/([^/?#]*)([^?#]*)/i.exec(url.trim());
    if (match === null || hostOf(match[2] ?? "").length === 0) {
        return null;
    }

    const path = match[3] ?? "";
    const slash = path.lastIndexOf("/");
    const name = slash >= 0 ? path.slice(slash + 1) : path;
    const dot = name.lastIndexOf(".");
    if (dot <= 0 || dot === name.length - 1) {
        return null;
    }

    return name.slice(dot + 1).toLowerCase();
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
