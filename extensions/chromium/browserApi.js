// One adapter over the chrome namespace and the browser namespace.
// Capture scripts call getBrowser and do not keep a second implementation.
/**
 * Returns the extension API for this process.
 * Firefox exposes browser, which returns promises. Chrome exposes chrome, which uses callbacks.
 */
export function getBrowser() {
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
