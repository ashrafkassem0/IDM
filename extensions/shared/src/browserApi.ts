// One adapter over the chrome namespace and the browser namespace.
// Capture scripts call getBrowser and do not keep a second implementation.

interface LastError {
    message?: string;
}

interface MenuInfo {
    menuItemId: string | number;
    linkUrl?: string;
    selectionText?: string;
    pageUrl?: string;
    frameId?: number;
}

interface MenuCreate {
    id: string;
    title: string;
    contexts: string[];
}

interface MessageListener {
    (
        message: unknown,
        sender: unknown,
        sendResponse: (response: unknown) => void,
    ): boolean | void;
}

interface RawRuntime {
    lastError?: LastError;
    sendNativeMessage(
        hostName: string,
        message: Record<string, string>,
        responseCallback?: (response: unknown) => void,
    ): unknown;
    sendMessage(
        message: Record<string, string>,
        responseCallback?: (response: unknown) => void,
    ): unknown;
    onMessage: {
        addListener(callback: MessageListener): void;
    };
    onInstalled: {
        addListener(callback: () => void): void;
    };
}

interface RawTabs {
    sendMessage(
        tabId: number,
        message: Record<string, string>,
        optionsOrCallback?: unknown,
        responseCallback?: (response: unknown) => void,
    ): unknown;
}

interface RawMenus {
    removeAll(callback?: () => void): unknown;
    create(properties: MenuCreate): unknown;
    onClicked: {
        addListener(callback: (info: MenuInfo, tab?: { id?: number }) => void): void;
    };
}

interface ObservedRequest {
    url: string;
    tabId: number;
    type: string;
}

interface RequestWatchFilter {
    urls: string[];
    types?: string[];
}

interface RawWebRequest {
    onResponseStarted: {
        addListener(callback: (details: ObservedRequest) => void, filter: RequestWatchFilter): void;
    };
}

interface DownloadItem {
    id: number;
    url: string;
    finalUrl?: string;
    filename: string;
    referrer?: string;
}

interface RawDownloads {
    onDeterminingFilename: {
        addListener(
            callback: (item: DownloadItem, suggest: () => void) => void,
        ): void;
    };
    cancel(id: number, callback?: () => void): unknown;
    erase(query: { id: number }, callback?: () => void): unknown;
}

interface RawNamespace {
    runtime: RawRuntime;
    contextMenus: RawMenus;
    tabs?: RawTabs;
    webRequest?: RawWebRequest;
    downloads?: RawDownloads;
}

export interface ExtensionApi {
    runtime: {
        sendNativeMessage(hostName: string, message: Record<string, string>): Promise<unknown>;
        sendMessage(message: Record<string, string>): Promise<unknown>;
        onMessage: RawRuntime["onMessage"];
        onInstalled: RawRuntime["onInstalled"];
    };
    tabs: {
        sendMessage(tabId: number, message: Record<string, string>, frameId?: number): Promise<unknown>;
    };
    contextMenus: {
        removeAll(): Promise<void>;
        create(properties: MenuCreate): Promise<void>;
        onClicked: RawMenus["onClicked"];
    };
    webRequest: {
        onResponseStarted: {
            addListener(
                callback: (details: ObservedRequest) => void,
                filter: { urls: readonly string[]; types?: readonly string[] },
            ): void;
        };
    };
    downloads?: {
        onDeterminingFilename: {
            addListener(callback: (item: { id: number; url: string; filename: string; referrer?: string }, suggest: () => void) => void): void;
        };
        cancel(id: number): Promise<unknown>;
        erase(id: number): Promise<unknown>;
    };
}

type ApiStyle = "promise" | "callback";

/**
 * Returns the extension API for this process.
 * Firefox exposes browser, which returns promises. Chrome exposes chrome, which uses callbacks.
 */
export function getBrowser(): ExtensionApi {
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

function readNamespace(name: "browser" | "chrome"): RawNamespace | undefined {
    const scope = globalThis as unknown as { browser?: RawNamespace; chrome?: RawNamespace };
    const candidate = scope[name];
    if (candidate?.runtime === undefined || candidate.contextMenus === undefined) {
        return undefined;
    }

    return candidate;
}

function adapt(raw: RawNamespace, style: ApiStyle): ExtensionApi {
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

function downloadApi(downloads: RawDownloads, runtime: RawRuntime, style: ApiStyle) {
    return {
        onDeterminingFilename: {
            addListener(callback: (item: { id: number; url: string; filename: string; referrer?: string }, suggest: () => void) => void) {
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
        cancel(id: number) {
            return send(style, downloads, runtime, downloads.cancel, [id]);
        },
        erase(id: number) {
            return send(style, downloads, runtime, downloads.erase, [{ id }]);
        },
    };
}

function send(
    style: ApiStyle,
    owner: object,
    runtime: RawRuntime,
    method: (...args: never[]) => unknown,
    args: readonly unknown[],
): Promise<unknown> {
    if (style === "promise") {
        return Promise.resolve()
            .then(() => method.apply(owner, args as never[]))
            .then(
                (response) => response,
                () => undefined,
            );
    }

    return new Promise((resolve) => {
        method.apply(owner, [...args, (response: unknown) => {
            void runtime.lastError;
            resolve(response);
        }] as never[]);
    });
}
