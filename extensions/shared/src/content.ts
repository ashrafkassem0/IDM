// Runs in the page. Capture rules come from the host through the background script.
// A prevented click is left to the page. This script does not keep an extension list of its own.

import { getBrowser } from "./browserApi.js";
import { createBrowserIntent, createVideoPanelIntent, IntentSource } from "./intake.js";
import { decideCapture, isCapturedDownload, LeaveToBrowserCommand, PageRequestHeaderCommand, parseCaptureSettings, type CaptureSettings } from "./captureRules.js";

const GetObservedRequestsCommand = "GetObservedRequests";
const MediaWatchCommand = "MediaWatch";
const MediaRequestsChangedCommand = "MediaRequestsChanged";
const videoPanelId = "idm-video-panel";
const SelectQualityCommand = "SelectQuality";

interface ShownQuality {
    id: string;
    url: string;
    pageAddress: string;
    label: string;
    selected: boolean;
}

let rules: CaptureSettings | null = null;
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
        const reply: Record<string, string> = { command: PageRequestHeaderCommand };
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

function markIfAlreadyPlaying(): void {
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

async function publishMediaWatch(): Promise<void> {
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

function currentPageAddress(): string {
    try {
        const topWindow = window.top;
        if (topWindow !== null && topWindow.location.href.length > 0) {
            return topWindow.location.href;
        }
    } catch {
        // A cross-origin frame cannot read the top document.
    }

    return location.href;
}

function pageTitle(): string {
    try {
        const topWindow = window.top;
        if (topWindow !== null) {
            const title = topWindow.document.title.trim();
            if (title.length > 0) {
                return title;
            }
        }
    } catch {
        // A cross-origin frame cannot read the top document.
    }

    return document.title.trim();
}

function urlsFieldOf(response: unknown): string {
    if (typeof response !== "object" || response === null) {
        return "";
    }

    const urls = (response as { urls?: unknown }).urls;
    return typeof urls === "string" ? urls : "";
}

function responseShowsPanel(response: unknown): boolean {
    return typeof response === "object" && response !== null && (response as { show?: unknown }).show === true;
}

function suggestedNameOf(response: unknown): string {
    if (typeof response !== "object" || response === null) {
        return "";
    }

    const value = (response as { suggestedFileName?: unknown }).suggestedFileName;
    return typeof value === "string" ? value : "";
}

function showVideoPanel(suggestedFileName: string, qualities: readonly ShownQuality[]): void {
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

function renderQualityChoices(panel: HTMLElement, qualities: readonly ShownQuality[]): void {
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

function createQualityChoice(quality: ShownQuality): HTMLButtonElement {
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

function paintQualityChoice(button: HTMLButtonElement, chosen: boolean): void {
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

function panelSuggestedName(): string {
    const name = document.getElementById(videoPanelId)?.querySelector("[data-idm-suggested-name]");
    return name?.textContent?.trim() ?? "";
}

function recordQualityChoice(quality: ShownQuality): void {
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

function markChosenQuality(itemId: string): void {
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

function readQualities(response: unknown): ShownQuality[] {
    if (typeof response !== "object" || response === null) {
        return [];
    }

    const value = (response as { qualities?: unknown }).qualities;
    if (!Array.isArray(value)) {
        return [];
    }

    const items: ShownQuality[] = [];
    for (const entry of value) {
        const parsed = readQuality(entry);
        if (parsed !== null) {
            items.push(parsed);
        }
    }

    return items;
}

function readQuality(value: unknown): ShownQuality | null {
    if (typeof value !== "object" || value === null) {
        return null;
    }

    const record = value as {
        id?: unknown;
        url?: unknown;
        pageAddress?: unknown;
        label?: unknown;
        selected?: unknown;
    };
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

function hideVideoPanel(): void {
    document.getElementById(videoPanelId)?.remove();
}

function isMediaRequestsChanged(message: unknown): boolean {
    if (typeof message !== "object" || message === null) {
        return false;
    }

    return (message as { command?: unknown }).command === MediaRequestsChangedCommand;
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
