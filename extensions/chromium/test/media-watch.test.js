import assert from "node:assert/strict";
import { readFileSync, readdirSync, statSync } from "node:fs";
import { join } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import {
    createMediaWatchMessage,
    filterMediaRequests,
    parseObservedUrlField,
    shouldShowVideoPanel,
} from "../../shared/dist/mediaWatch.js";

const extensionsRoot = fileURLToPath(new URL("../..", import.meta.url));
const sharedRoot = join(extensionsRoot, "shared");

test("an html address is excluded and an observed media file is accepted", () => {
    const observed = [
        "https://example.com/watch.html",
        "https://example.com/watch.HTML?v=abc123",
        "https://example.com/watch",
        "https://cdn.example/files/clip.mp4?token=1",
    ];
    const accepted = filterMediaRequests(observed);

    assert.deepEqual(accepted, ["https://cdn.example/files/clip.mp4?token=1"]);
    assert.equal(accepted.every((url) => observed.includes(url)), true);
    assert.equal(shouldShowVideoPanel(accepted), true);
    assert.equal(shouldShowVideoPanel(filterMediaRequests(["https://example.com/watch.html"])), false);
    assert.equal(createMediaWatchMessage(["https://example.com/watch.html"], "Page Title"), null);

    const message = createMediaWatchMessage(observed, "https://example.com/watch.html");
    assert.ok(message !== null);
    assert.equal(message.suggestedFileName, "https://example.com/watch.html");
    assert.equal(message.urls, "https://cdn.example/files/clip.mp4?token=1");
    assert.equal("url" in message, false);
    assert.deepEqual(parseObservedUrlField(message.urls), accepted);
    assert.equal(message.urls.includes(message.suggestedFileName), false);
});

test("media watch source does not build a host URL from a video id", () => {
    const source = readFileSync(join(sharedRoot, "mediaWatch.ts"), "utf8");
    const banned = /youtu\.?be|vimeo|dailymotion|googlevideo|videoId|watch\?v=/i;
    assert.equal(banned.test(source), false);
    assert.equal(/`[^`]*https?:/.test(source), false);
    assert.equal(/function\s+\w+\([^)]*\bid\b/.test(source), false);
    assert.match(source, /function filterMediaRequests\(observedUrls: readonly string\[\]\)/);

    for (const relative of ["src/background.ts", "src/content.ts", "src/browserApi.ts"]) {
        assert.equal(banned.test(readFileSync(join(sharedRoot, relative), "utf8")), false, relative);
    }

    assert.equal(countFilterDefinitions(sharedRoot), 1);
    const compiled = readFileSync(join(sharedRoot, "dist", "mediaWatch.js"), "utf8");
    assert.equal((compiled.match(/function filterMediaRequests\b/g) ?? []).length, 1);
    for (const folder of ["chromium", "firefox"]) {
        const delivered = readFileSync(join(extensionsRoot, folder, "mediaWatch.js"), "utf8");
        assert.equal(delivered, compiled);
        for (const name of ["background.js", "content.js"]) {
            const text = readFileSync(join(extensionsRoot, folder, name), "utf8");
            assert.equal((text.match(/function filterMediaRequests\b/g) ?? []).length, 0, `${folder}/${name}`);
        }
        assert.match(readFileSync(join(extensionsRoot, folder, "background.js"), "utf8"), /from\s+"\.\/mediaWatch\.js"/);
    }
});

function countFilterDefinitions(root) {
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

            count += readFileSync(path, "utf8").match(/function filterMediaRequests\b/g)?.length ?? 0;
        }
    };

    visit(root);
    return count;
}
