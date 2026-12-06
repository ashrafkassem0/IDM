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
};
const clickSources = new Set(["BrowserClick", "ContextMenu"]);
/** Native source name for a quality chosen in the video panel. Matches IntentSource.VideoPanel. */
export const VideoPanelSource = "VideoPanel";
export function isUserClickSource(source) {
    return clickSources.has(source);
}
/**
 * Builds the native-message object. Selection is not one request click, so its cookie header is left out.
 * A cookie jar property is never written.
 */
export function createBrowserIntent(input) {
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
export function createVideoPanelIntent(input) {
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
