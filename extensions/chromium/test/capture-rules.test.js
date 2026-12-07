import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { decideCapture, isCapturedDownload, parseCaptureSettings, withDefaultExtensions } from "../../shared/dist/captureRules.js";

const quiet = { alt: false, ctrl: false, shift: false, meta: false };

test("alt prevents, ctrl forces, and an excluded site blocks automatic capture only", () => {
    const extensions = ["zip"];
    const siteExceptions = ["*.blocked.test"];
    const forceKey = "Ctrl";
    const preventKey = "Alt";
    const watched = "https://example.com/a.zip";
    const unwatched = "https://example.com/a.bin";
    const excluded = "https://files.blocked.test/a.zip";

    assert.equal(decideCapture({
        url: watched,
        channel: "automatic",
        modifiers: { ...quiet, alt: true },
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "leave");

    assert.equal(decideCapture({
        url: watched,
        channel: "automatic",
        modifiers: { ...quiet, alt: true, ctrl: true },
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "leave");

    assert.equal(decideCapture({
        url: unwatched,
        channel: "automatic",
        modifiers: { ...quiet, ctrl: true },
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "send");

    assert.equal(decideCapture({
        url: watched,
        channel: "automatic",
        modifiers: quiet,
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "send");

    assert.equal(decideCapture({
        url: unwatched,
        channel: "automatic",
        modifiers: quiet,
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "leave");

    assert.equal(decideCapture({
        url: excluded,
        channel: "automatic",
        modifiers: quiet,
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "leave");

    assert.equal(decideCapture({
        url: excluded,
        channel: "contextMenu",
        modifiers: quiet,
        extensions,
        siteExceptions,
        forceKey,
        preventKey,
    }), "send");

    assert.equal(decideCapture({
        url: "https://FILES.BLOCKED.TEST/a.zip",
        channel: "automatic",
        modifiers: quiet,
        extensions,
        siteExceptions: ["*.Blocked.TEST"],
        forceKey,
        preventKey,
    }), "leave");
});

test("capture rules take the extension list as an argument and GetSettings is not stored locally", () => {
    const fromHost = parseCaptureSettings({
        ok: true,
        captureExtensions: ["mkv"],
        siteExceptions: [],
        forceKey: "Shift",
        preventKey: "Meta",
    });
    assert.ok(fromHost);
    assert.deepEqual(fromHost.captureExtensions, ["mkv"]);

    const watchedByCaller = {
        url: "https://example.com/a.zip",
        channel: "automatic",
        modifiers: quiet,
        siteExceptions: [],
        forceKey: "Ctrl",
        preventKey: "Alt",
    };
    assert.equal(decideCapture({ ...watchedByCaller, extensions: ["zip"] }), "send");
    assert.equal(decideCapture({ ...watchedByCaller, extensions: fromHost.captureExtensions }), "leave");
    assert.equal(decideCapture({ ...watchedByCaller, extensions: ["pdf"] }), "leave");

    assert.equal(decideCapture({
        url: "https://example.com/a.zip",
        channel: "automatic",
        modifiers: { ...quiet, shift: true },
        extensions: ["pdf"],
        siteExceptions: [],
        forceKey: fromHost.forceKey,
        preventKey: fromHost.preventKey,
    }), "send");

    assert.equal(decideCapture({
        url: "https://example.com/a.zip",
        channel: "automatic",
        modifiers: { ...quiet, alt: true },
        extensions: ["zip"],
        siteExceptions: [],
        forceKey: fromHost.forceKey,
        preventKey: fromHost.preventKey,
    }), "send");

    assert.equal(parseCaptureSettings({ ok: false, captureExtensions: ["zip"], siteExceptions: [] }), null);

    const background = readFileSync(new URL("../../shared/src/background.ts", import.meta.url), "utf8");
    const content = readFileSync(new URL("../../shared/src/content.ts", import.meta.url), "utf8");
    const compiledBackground = readFileSync(new URL("../background.js", import.meta.url), "utf8");
    const firefoxBackground = readFileSync(new URL("../../firefox/background.js", import.meta.url), "utf8");
    const rulesSource = readFileSync(new URL("../../shared/src/captureRules.ts", import.meta.url), "utf8");

    for (const source of [background, content, compiledBackground, firefoxBackground, rulesSource]) {
        assert.equal(source.includes("chrome.storage"), false);
        assert.equal(source.includes("browser.storage"), false);
        assert.equal(source.includes("localStorage"), false);
        assert.equal(source.includes("indexedDB"), false);
        assert.equal(source.includes("DefaultWatchedExtensions"), false);
    }

    assert.match(background, /GetSettings/);
    assert.match(compiledBackground, /GetSettings/);
    assert.match(compiledBackground, /sendNativeMessage/);
    assert.match(background, /extensions: settings\.captureExtensions/);
    assert.match(content, /extensions: rules\.captureExtensions/);
    assert.equal(rulesSource.includes("chrome.storage.local.set"), false);
    assert.match(rulesSource, /extensions: readonly string\[\]/);
});

test("a browser download is captured from the address or the file name", () => {
    const extensions = ["zip", "pdf"];
    assert.equal(isCapturedDownload("https://cdn.example/file.zip?x=1", "", extensions), true);
    assert.equal(isCapturedDownload("https://cdn.example/download", "C:\\Users\\a\\report.pdf", extensions), true);
    assert.equal(isCapturedDownload("https://cdn.example/download", "report.txt", extensions), false);
    assert.equal(isCapturedDownload("blob:https://cdn.example/uuid", "file.zip", extensions), false);
    assert.equal(isCapturedDownload("https://cdn.example/file.zip", "", []), false);

    const filled = withDefaultExtensions({
        captureExtensions: [],
        siteExceptions: [],
        forceKey: "Ctrl",
        preventKey: "Alt",
    });
    assert.equal(filled.captureExtensions.includes("pdf"), true);
    const kept = withDefaultExtensions({
        captureExtensions: ["bin"],
        siteExceptions: [],
        forceKey: "Ctrl",
        preventKey: "Alt",
    });
    assert.deepEqual(kept.captureExtensions, ["bin"]);
});
