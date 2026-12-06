import assert from "node:assert/strict";
import { readFileSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import {
    createVideoPanelIntent,
    VideoPanelSource,
} from "../../shared/dist/intent.js";
import {
    assembleQualityList,
    listQualityItems,
    selectQualityItem,
} from "../../shared/dist/qualityList.js";

const extensionsRoot = fileURLToPath(new URL("../..", import.meta.url));
const sharedRoot = join(extensionsRoot, "shared");
const page = "https://example.com/watch";

test("two requests for the same page produce two items", () => {
    const requests = [
        { url: "https://cdn.example/low.mp4", pageAddress: page, height: 360 },
        { url: "https://cdn.example/high.mp4", pageAddress: page, height: 1080 },
    ];
    const groups = assembleQualityList(requests);
    const items = listQualityItems(requests);

    assert.equal(groups.length, 1);
    assert.equal(groups[0].pageAddress, page);
    assert.equal(groups[0].items.length, 2);
    assert.equal(items.length, 2);
    assert.deepEqual(items.map((item) => item.url), [
        "https://cdn.example/low.mp4",
        "https://cdn.example/high.mp4",
    ]);
    assert.deepEqual(items.map((item) => item.pageAddress), [page, page]);
    assert.deepEqual(items.map((item) => item.selected), [false, false]);
    assert.equal(items[0].label, "360p");
    assert.equal(items[1].label, "1080p");
    assert.notEqual(items[0].id, items[1].id);
    assert.equal(items.some((item) => item.url === page), false);
});

test("an empty list creates no placeholder item", () => {
    assert.deepEqual(assembleQualityList([]), []);
    assert.deepEqual(listQualityItems([]), []);
    assert.deepEqual(selectQualityItem([], "missing"), []);
    assert.deepEqual(listQualityItems([
        { url: " ", pageAddress: page },
        { url: "", pageAddress: page },
    ]), []);

    const content = readFileSync(join(sharedRoot, "src", "content.ts"), "utf8");
    const render = content.slice(
        content.indexOf("function renderQualityChoices"),
        content.indexOf("function createQualityChoice"),
    );
    assert.match(render, /qualities\.length === 0/);
    assert.match(render, /existing\?\.remove\(\)/);
    assert.equal(/createElement\("button"\)/.test(render), false);
    assert.equal(/Unknown quality|placeholder|Best quality/i.test(content), false);
});

test("height or bitrate is shown when present, otherwise extension and size", () => {
    assert.equal(listQualityItems([{
        url: "https://cdn.example/a.mp4",
        pageAddress: page,
        height: 720,
        bitrate: 1600,
        extension: "mp4",
        size: 100,
    }])[0].label, "720p");
    assert.equal(listQualityItems([{
        url: "https://cdn.example/a.mp4",
        pageAddress: page,
        bitrate: 1600,
    }])[0].label, "1600 kbps");
    assert.equal(listQualityItems([{
        url: "https://cdn.example/a.mp4",
        pageAddress: page,
        extension: "mp4",
        size: 1048576,
    }])[0].label, "mp4 · 1 MB");
    assert.equal(listQualityItems([{
        url: "https://cdn.example/files/clip.webm?token=1",
        pageAddress: page,
    }])[0].label, "webm");
    assert.equal(listQualityItems([{
        url: "https://cdn.example/stream",
        pageAddress: page,
        size: 512,
    }])[0].label, "512 B");
    assert.equal(listQualityItems([{
        url: "https://cdn.example/clip.mp4",
        pageAddress: page,
        extension: "mkv",
    }])[0].label, "mkv");
});

test("a click records the chosen quality and leaves the higher one unselected", () => {
    const requests = [
        { url: "https://cdn.example/low.mp4", pageAddress: page, height: 360 },
        { url: "https://cdn.example/high.mp4", pageAddress: page, height: 1080 },
    ];
    const groups = assembleQualityList(requests);
    const chosen = selectQualityItem(groups, groups[0].items[0].id);

    assert.equal(chosen[0].items[0].selected, true);
    assert.equal(chosen[0].items[1].selected, false);
    assert.equal(chosen[0].items[1].label, "1080p");

    const kept = assembleQualityList(requests, chosen[0].items[0].id);
    assert.deepEqual(kept[0].items.map((item) => item.selected), [true, false]);

    const missing = selectQualityItem(groups, "not-a-real-choice");
    assert.deepEqual(missing[0].items.map((item) => item.selected), [false, false]);

    const content = readFileSync(join(sharedRoot, "src", "content.ts"), "utf8");
    const choice = content.slice(
        content.indexOf("function recordQualityChoice"),
        content.indexOf("function markChosenQuality"),
    );
    assert.match(choice, /SelectQualityCommand/);
    assert.match(choice, /createVideoPanelIntent\(/);
    assert.match(choice, /mediaUrl:\s*quality\.url/);
    assert.match(choice, /pageAddress:\s*quality\.pageAddress/);
    assert.match(choice, /pageTitle:\s*panelSuggestedName\(\)/);
    assert.equal(choice.includes("sendNativeMessage"), false);
    assert.equal(choice.includes("createBrowserIntent"), false);
    assert.equal(/youtu\.?be|watch\?v=|videoId/i.test(choice), false);

    const background = readFileSync(join(sharedRoot, "src", "background.ts"), "utf8");
    const selection = background.slice(
        background.indexOf("function recordQualitySelection"),
        background.indexOf("function hiddenPanel"),
    );
    assert.match(selection, /selectQualityItem/);
    assert.equal(selection.includes("sendIntent"), false);
    assert.equal(selection.includes("sendNativeMessage"), false);
});

test("a quality click emits a VideoPanel intent for the media address", () => {
    const media = "https://cdn.example/high.mp4";
    const titled = createVideoPanelIntent({
        mediaUrl: media,
        pageAddress: page,
        pageTitle: "Lecture 3",
    });
    assert.equal(VideoPanelSource, "VideoPanel");
    assert.equal(titled.source, "VideoPanel");
    assert.equal(titled.url, media);
    assert.equal(titled.referrer, page);
    assert.equal(titled.suggestedFileName, "Lecture 3");
    assert.equal(Object.hasOwn(titled, "cookieHeader"), false);
    assert.equal(titled.url === titled.referrer, false);

    const named = createVideoPanelIntent({
        mediaUrl: media,
        pageAddress: page,
        serverFileName: " clip.mp4 ",
        pageTitle: "Lecture 3",
    });
    assert.equal(named.source, "VideoPanel");
    assert.equal(named.url, media);
    assert.equal(named.referrer, page);
    assert.equal(named.suggestedFileName, "clip.mp4");

    const blankServer = createVideoPanelIntent({
        mediaUrl: "  " + media + "  ",
        pageAddress: "  " + page + "  ",
        serverFileName: "   ",
        pageTitle: "  Lecture 3  ",
    });
    assert.equal(blankServer.url, media);
    assert.equal(blankServer.referrer, page);
    assert.equal(blankServer.suggestedFileName, "Lecture 3");

    assert.equal(countFunction(sharedRoot, /function createVideoPanelIntent\b/g), 1);
    const compiled = readFileSync(join(sharedRoot, "dist", "intent.js"), "utf8");
    assert.equal((compiled.match(/function createVideoPanelIntent\b/g) ?? []).length, 1);

    const background = readFileSync(join(sharedRoot, "src", "background.ts"), "utf8");
    const forward = background.slice(
        background.indexOf("function forwardVideoPanelIntent"),
        background.indexOf("function commandIs"),
    );
    assert.match(forward, /url: message\.url/);
    assert.match(forward, /intent\.referrer = message\.referrer/);
    assert.match(forward, /sendNativeMessage/);
    assert.equal(forward.includes("sendIntent"), false);
    assert.equal(/https?:\/\//.test(forward), false);
    assert.equal(/youtu\.?be|watch\?v=|videoId/i.test(forward), false);

    for (const folder of ["chromium", "firefox"]) {
        const deliveredIntent = readFileSync(join(extensionsRoot, folder, "intent.js"), "utf8");
        assert.equal(deliveredIntent, compiled);
        const deliveredBackground = readFileSync(join(extensionsRoot, folder, "background.js"), "utf8");
        const deliveredContent = readFileSync(join(extensionsRoot, folder, "content.js"), "utf8");
        assert.match(deliveredBackground, /function forwardVideoPanelIntent/);
        assert.equal((deliveredBackground.match(/function createVideoPanelIntent\b/g) ?? []).length, 0);
        assert.match(deliveredContent, /createVideoPanelIntent\(\{/);
        assert.match(deliveredContent, /mediaUrl: quality\.url/);
        assert.match(deliveredContent, /pageAddress: quality\.pageAddress/);
        assert.equal((deliveredContent.match(/function createVideoPanelIntent\b/g) ?? []).length, 1);
    }
});

test("closing the tab after the send does not send a cancel command", () => {
    const background = readFileSync(join(sharedRoot, "src", "background.ts"), "utf8");
    const content = readFileSync(join(sharedRoot, "src", "content.ts"), "utf8");
    const cancel = /["']Cancel["']|CancelDownload|command:\s*["'][Cc]ancel["']/;
    assert.equal(/tabs\.onRemoved/.test(background), false);
    assert.equal(/pagehide|beforeunload/.test(content), false);
    assert.equal(cancel.test(background), false);
    assert.equal(cancel.test(content), false);
    assert.equal(background.includes("function forwardVideoPanelIntent"), true);

    for (const folder of ["chromium", "firefox"]) {
        const deliveredBackground = readFileSync(join(extensionsRoot, folder, "background.js"), "utf8");
        const deliveredContent = readFileSync(join(extensionsRoot, folder, "content.js"), "utf8");
        assert.equal(/tabs\.onRemoved/.test(deliveredBackground), false);
        assert.equal(/pagehide|beforeunload/.test(deliveredContent), false);
        assert.equal(cancel.test(deliveredBackground), false);
        assert.equal(cancel.test(deliveredContent), false);
    }
});

test("quality list is one shared source and the panel lists each choice", () => {
    const source = readFileSync(join(sharedRoot, "qualityList.ts"), "utf8");
    const banned = /youtu\.?be|vimeo|dailymotion|googlevideo|videoId|watch\?v=/i;
    assert.equal(banned.test(source), false);
    assert.equal(/`[^`]*https?:/.test(source), false);
    assert.equal(/function\s+\w+\([^)]*\bid\b/.test(source), false);
    assert.equal(/Math\.max|\.sort\(/.test(source), false);
    assert.equal(countFunction(sharedRoot, /function assembleQualityList\b/g), 1);

    const content = readFileSync(join(sharedRoot, "src", "content.ts"), "utf8");
    assert.match(content, /textContent = quality\.label/);
    assert.match(content, /data-idm-quality-item/);
    assert.match(content, /urls\.length === 0\) \{[^}]*hideVideoPanel\(\)/);
    assert.match(content, /pageAddress: currentPageAddress\(\)/);

    const compiled = readFileSync(join(sharedRoot, "dist", "qualityList.js"), "utf8");
    assert.equal((compiled.match(/function assembleQualityList\b/g) ?? []).length, 1);
    for (const folder of ["chromium", "firefox"]) {
        const delivered = readFileSync(join(extensionsRoot, folder, "qualityList.js"), "utf8");
        assert.equal(delivered, compiled);
        const background = readFileSync(join(extensionsRoot, folder, "background.js"), "utf8");
        const deliveredContent = readFileSync(join(extensionsRoot, folder, "content.js"), "utf8");
        assert.match(background, /from\s+"\.\/qualityList\.js"/);
        assert.equal((background.match(/function assembleQualityList\b/g) ?? []).length, 0);
        assert.equal((deliveredContent.match(/function assembleQualityList\b/g) ?? []).length, 0);
        assert.match(deliveredContent, /data-idm-quality-item/);
        assert.match(deliveredContent, /hideVideoPanel\(\)/);
    }
});

function countFunction(root, pattern) {
    let count = 0;
    const visit = (directory) => {
        for (const name of readdirSync(directory)) {
            const path = join(directory, name);
            if (statSync(path).isDirectory()) {
                if (name !== "dist" && name !== "node_modules") {
                    visit(path);
                }
                continue;
            }

            if (!name.endsWith(".ts")) {
                continue;
            }

            count += readFileSync(path, "utf8").match(pattern)?.length ?? 0;
        }
    };

    visit(root);
    return count;
}
