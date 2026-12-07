import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { getBrowser } from "../../shared/dist/browserApi.js";

test("getBrowser prefers the promise API and falls back to chrome callbacks", async () => {
    const previousBrowser = globalThis.browser;
    const previousChrome = globalThis.chrome;
    try {
        globalThis.browser = promiseNamespace("browser");
        globalThis.chrome = callbackNamespace("chrome");

        const preferred = getBrowser();
        const fromBrowser = await preferred.runtime.sendNativeMessage("com.idm.manager.host", { command: "GetSettings" });
        assert.equal(fromBrowser.from, "browser");
        assert.equal(fromBrowser.hostName, "com.idm.manager.host");
        await preferred.contextMenus.removeAll();
        await preferred.contextMenus.create({
            id: "idm-context-link",
            title: "Download link with Internet Download Manager",
            contexts: ["link"],
        });

        delete globalThis.browser;
        const chromeCalls = { native: 0, removed: false };
        globalThis.chrome.runtime.sendNativeMessage = (hostName, message, callback) => {
            chromeCalls.native += 1;
            callback({ from: "chrome", hostName, message });
        };
        globalThis.chrome.contextMenus.removeAll = (callback) => {
            chromeCalls.removed = true;
            callback();
        };

        const chromeApi = getBrowser();
        const fromChrome = await chromeApi.runtime.sendNativeMessage("com.idm.manager.host", {
            url: "https://example.com/a.zip",
        });
        assert.equal(fromChrome.from, "chrome");
        assert.equal(chromeCalls.native, 1);
        await chromeApi.contextMenus.removeAll();
        assert.equal(chromeCalls.removed, true);
    } finally {
        restoreGlobal("browser", previousBrowser);
        restoreGlobal("chrome", previousChrome);
    }
});

test("capture scripts call getBrowser instead of chrome or browser", () => {
    const background = readFileSync(new URL("../../shared/src/background.ts", import.meta.url), "utf8");
    const content = readFileSync(new URL("../../shared/src/content.ts", import.meta.url), "utf8");
    const api = readFileSync(new URL("../../shared/src/browserApi.ts", import.meta.url), "utf8");

    for (const source of [background, content]) {
        assert.equal(source.includes("chrome."), false);
        assert.equal(source.includes("browser."), false);
        assert.match(source, /getBrowser\(/);
    }

    assert.match(api, /readNamespace\("browser"\)/);
    assert.match(api, /readNamespace\("chrome"\)/);
});

function promiseNamespace(name) {
    return {
        runtime: {
            sendNativeMessage(hostName, message) {
                return Promise.resolve({ from: name, hostName, message });
            },
            sendMessage(message) {
                return Promise.resolve({ from: name, message });
            },
            onMessage: { addListener() {} },
            onInstalled: { addListener() {} },
        },
        contextMenus: {
            removeAll() {
                return Promise.resolve();
            },
            create() {
                return Promise.resolve("created");
            },
            onClicked: { addListener() {} },
        },
    };
}

function callbackNamespace(name) {
    return {
        runtime: {
            lastError: undefined,
            sendNativeMessage(hostName, message, callback) {
                callback({ from: name, hostName, message });
            },
            sendMessage(message, callback) {
                callback({ from: name, message });
            },
            onMessage: { addListener() {} },
            onInstalled: { addListener() {} },
        },
        contextMenus: {
            removeAll(callback) {
                callback();
            },
            create() {
                return "created";
            },
            onClicked: { addListener() {} },
        },
    };
}

function restoreGlobal(name, value) {
    if (value === undefined) {
        delete globalThis[name];
        return;
    }

    globalThis[name] = value;
}
