// Pure capture rules. The extension list, site exceptions, and keys are arguments from the host.
// This file does not call browser APIs and does not store those lists.

import { isWatchedUrl } from "./intake.js";

export const GetSettingsCommand = "GetSettings";

export const LeaveToBrowserCommand = "LeaveToBrowser";

export const PageRequestHeaderCommand = "PageRequestHeader";

export const DefaultForceKey = "Ctrl";

export const DefaultPreventKey = "Alt";

/**
 * Used when the host has not stored a capture list yet.
 * Matches the categories seeded for a new library.
 */
export const DefaultCaptureExtensions = [
    "zip", "rar", "7z", "arj",
    "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "csv",
    "mp3", "wav", "flac", "aac", "ogg", "m4a", "wma",
    "exe", "msi", "msix", "apk",
    "mp4", "mkv", "avi", "mov", "wmv", "webm", "flv", "mpg", "mpeg",
] as const;

export function withDefaultExtensions(settings: CaptureSettings): CaptureSettings {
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
export function isCapturedDownload(url: string, filename: string, extensions: readonly string[]): boolean {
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

function extensionOfName(filename: string): string | null {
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

export interface CaptureModifiers {
    alt: boolean;
    ctrl: boolean;
    shift: boolean;
    meta: boolean;
}

export type CaptureChannel = "automatic" | "contextMenu";

export type CaptureAction = "send" | "leave";

export interface CaptureSettings {
    captureExtensions: readonly string[];
    siteExceptions: readonly string[];
    forceKey: string;
    preventKey: string;
}

export interface CaptureRequest {
    url: string;
    channel: CaptureChannel;
    modifiers: CaptureModifiers;
    extensions: readonly string[];
    siteExceptions: readonly string[];
    forceKey: string;
    preventKey: string;
}

/**
 * Reads the host's GetSettings payload.
 * A failed or incomplete payload returns null so the caller does not invent an extension list.
 */
export function parseCaptureSettings(value: unknown): CaptureSettings | null {
    if (typeof value !== "object" || value === null) {
        return null;
    }

    const record = value as {
        ok?: unknown;
        captureExtensions?: unknown;
        siteExceptions?: unknown;
        forceKey?: unknown;
        preventKey?: unknown;
    };
    if (record.ok !== true || !Array.isArray(record.captureExtensions) || !Array.isArray(record.siteExceptions)) {
        return null;
    }

    return {
        captureExtensions: record.captureExtensions.filter((item): item is string => typeof item === "string"),
        siteExceptions: record.siteExceptions.filter((item): item is string => typeof item === "string"),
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
export function decideCapture(request: CaptureRequest): CaptureAction {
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

function readKey(value: unknown, fallback: string): string {
    if (typeof value !== "string") {
        return fallback;
    }

    const trimmed = value.trim();
    return trimmed.length > 0 ? trimmed : fallback;
}

function modifierIsDown(name: string, modifiers: CaptureModifiers): boolean {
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

function siteIsExcluded(url: string, siteExceptions: readonly string[]): boolean {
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

function hostOfUrl(url: string): string | null {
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

function maskMatches(mask: string, host: string): boolean {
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
