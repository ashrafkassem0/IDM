// One browser intent shape for Chromium and Firefox.
// The host reads these fields. The cookie jar is not part of this message.
// cookieHeader is the request header for this document host, and only for a user click.

export const IntentField = {
    url: "url",
    source: "source",
    referrer: "referrer",
    userAgent: "userAgent",
    suggestedFileName: "suggestedFileName",
    cookieHeader: "cookieHeader",
} as const;

const clickSources: ReadonlySet<string> = new Set(["BrowserClick", "ContextMenu"]);

export function isUserClickSource(source: string): boolean {
    return clickSources.has(source);
}

export interface BrowserIntentInput {
    url: string;
    source: string;
    referrer?: string;
    userAgent?: string;
    suggestedFileName?: string;
    cookieHeader?: string;
}

/**
 * Builds the native-message object. Selection is not one request click, so its cookie header is left out.
 * A cookie jar property is never written.
 */
export function createBrowserIntent(input: BrowserIntentInput): Record<string, string> {
    const message: Record<string, string> = {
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

function assign(message: Record<string, string>, key: string, value: string | undefined): void {
    if (value !== undefined && value.length > 0) {
        message[key] = value;
    }
}
