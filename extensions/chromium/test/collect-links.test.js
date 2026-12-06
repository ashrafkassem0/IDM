import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { collectLinks, createIntentMessage, DefaultWatchedExtensions, IntentField, isUserClickSource, isWatchedUrl } from "../../shared/dist/intake.js";

const seededExtensions = [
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
];

test("collectLinks returns every accepted url in selected text", () => {
    const notes = [
        "ملاحظات www.example.com/plain.bin",
        "https://example.com/a.bin.",
        "ثم ftp://files.example/b.zip للاستخدام.",
        "javascript:alert(1) file:///C:/temp/c.bin data:text/plain,hi mailto:user@example.com",
    ].join("\n");

    assert.deepEqual(collectLinks(notes), [
        "https://example.com/a.bin",
        "ftp://files.example/b.zip",
    ]);
});

test("collectLinks keeps http https ftp and mms and drops other schemes", () => {
    const text =
        "http://example.com/a.bin HTTPS://example.com/b.bin ftp://files.example/c.zip " +
        "mms://media.example/d.wmv javascript:alert(1) file:///C:/e.bin " +
        "data:text/plain,hi mailto:user@example.com ftps://files.example/f.bin";

    assert.deepEqual(collectLinks(text), [
        "http://example.com/a.bin",
        "HTTPS://example.com/b.bin",
        "ftp://files.example/c.zip",
        "mms://media.example/d.wmv",
    ]);
});

test("collectLinks returns nothing when the selection has no address", () => {
    assert.deepEqual(collectLinks(""), []);
    assert.deepEqual(collectLinks("no links here"), []);
});

test("collectLinks trims an unbalanced closer and keeps a balanced one", () => {
    assert.deepEqual(
        collectLinks("see (https://example.com/a.zip) and https://example.com/q?(1)."),
        ["https://example.com/a.zip", "https://example.com/q?(1)"],
    );
});

test("isWatchedUrl matches the seeded extensions without using chrome", () => {
    assert.deepEqual([...DefaultWatchedExtensions], seededExtensions);
    assert.equal(isWatchedUrl("https://example.com/a.zip", DefaultWatchedExtensions), true);
    assert.equal(isWatchedUrl("https://example.com/a.ZIP?download=1", [".zip"]), true);
    assert.equal(isWatchedUrl("HTTPS://example.com/movie.mkv", DefaultWatchedExtensions), true);
    assert.equal(isWatchedUrl("ftp://files.example/setup.exe", DefaultWatchedExtensions), true);
    assert.equal(isWatchedUrl("https://example.com/a.bin", DefaultWatchedExtensions), false);
    assert.equal(isWatchedUrl("https://example.com/a.pdf", ["zip"]), false);
    assert.equal(isWatchedUrl("https://example.com/a.zip", []), false);
    assert.equal(isWatchedUrl("https://example.com/download?file=a.zip", ["zip"]), false);
    assert.equal(isWatchedUrl("file:///C:/temp/a.zip", ["zip"]), false);
    assert.equal(isWatchedUrl("https://example.com/a", ["zip"]), false);
});

test("createIntentMessage uses one field set and does not carry a cookie jar", () => {
    assert.deepEqual(Object.values(IntentField), [
        "url",
        "source",
        "referrer",
        "userAgent",
        "suggestedFileName",
        "cookieHeader",
    ]);
    assert.equal(isUserClickSource("BrowserClick"), true);
    assert.equal(isUserClickSource("ContextMenu"), true);
    assert.equal(isUserClickSource("Selection"), false);

    assert.deepEqual(
        createIntentMessage(
            "https://example.com/a.zip",
            "BrowserClick",
            "https://example.com/page",
            "Mozilla/5.0",
            "session=page",
        ),
        {
            url: "https://example.com/a.zip",
            source: "BrowserClick",
            referrer: "https://example.com/page",
            userAgent: "Mozilla/5.0",
            suggestedFileName: "a.zip",
            cookieHeader: "session=page",
        },
    );
    assert.equal(
        createIntentMessage("https://example.com/a.zip", "ContextMenu", undefined, "Mozilla/5.0", "session=page").cookieHeader,
        "session=page",
    );

    const selection = createIntentMessage(
        "ftp://files.example/b.mkv",
        "Selection",
        "https://example.com/page",
        "Mozilla/5.0",
        "session=page",
    );
    assert.equal(selection.source, "Selection");
    assert.equal(selection.userAgent, "Mozilla/5.0");
    assert.equal("cookie" in selection, false);
    assert.equal("cookies" in selection, false);
    assert.equal("cookieHeader" in selection, false);

    const bare = createIntentMessage("https://example.com/a.zip", "BrowserClick");
    assert.equal("cookie" in bare, false);
    assert.equal("cookieHeader" in bare, false);
    assert.equal("userAgent" in bare, false);

    const chromiumIntent = readFileSync(new URL("../intent.js", import.meta.url), "utf8");
    const firefoxIntent = readFileSync(new URL("../../firefox/intent.js", import.meta.url), "utf8");
    assert.equal(chromiumIntent, firefoxIntent);
    for (const name of Object.values(IntentField)) {
        assert.equal(chromiumIntent.includes(name), true, name);
    }
});

test("manifest permissions are nativeMessaging, contextMenus, storage, and webRequest", () => {
    const manifest = JSON.parse(readFileSync(new URL("../manifest.json", import.meta.url), "utf8"));
    assert.equal(manifest.manifest_version, 3);
    assert.deepEqual(manifest.permissions, ["nativeMessaging", "contextMenus", "storage", "webRequest"]);
    assert.deepEqual(manifest.host_permissions, ["http://*/*", "https://*/*"]);
    assert.equal(manifest.permissions.includes("history"), false);
    assert.equal(manifest.permissions.includes("downloads"), false);
    assert.equal(manifest.background.service_worker, "background.js");
    assert.equal(manifest.background.type, "module");
    assert.deepEqual(manifest.content_scripts[0].js, ["content.js"]);
});

test("background only sends intents", () => {
    const source = readFileSync(new URL("../../shared/src/background.ts", import.meta.url), "utf8");
    const compiled = readFileSync(new URL("../background.js", import.meta.url), "utf8");
    const firefoxCompiled = readFileSync(new URL("../../firefox/background.js", import.meta.url), "utf8");
    const forbidden = /segment|split\s*\(|chunk|Content-Range|XMLHttpRequest|chrome\.downloads|fetch\s*\(|HttpClient|multipart/i;

    assert.equal(forbidden.test(source), false);
    assert.equal(forbidden.test(compiled), false);
    assert.equal(forbidden.test(firefoxCompiled), false);
    assert.match(compiled, /sendNativeMessage/);
    assert.match(compiled, /com\.idm\.host/);
    assert.match(compiled, /userAgent/);
    assert.match(compiled, /cookieHeader/);
    assert.match(firefoxCompiled, /sendNativeMessage/);
    assert.match(firefoxCompiled, /com\.idm\.host/);
    assert.match(firefoxCompiled, /userAgent/);
    assert.match(firefoxCompiled, /cookieHeader/);
    for (const name of ["BrowserClick", "ContextMenu", "Selection"]) {
        assert.equal(compiled.includes(name), true, name);
        assert.equal(firefoxCompiled.includes(name), true, name);
    }
});

test("content script prevents the click and is classic JavaScript", () => {
    for (const compiledUrl of [
        new URL("../content.js", import.meta.url),
        new URL("../../firefox/content.js", import.meta.url),
    ]) {
        const compiled = readFileSync(compiledUrl, "utf8");
        assert.match(compiled, /preventDefault/);
        assert.match(compiled, /BrowserClick/);
        assert.match(compiled, /isWatchedUrl/);
        assert.equal(/^\s*import\s/m.test(compiled), false);
        assert.equal(/^\s*export\s/m.test(compiled), false);
    }
});
