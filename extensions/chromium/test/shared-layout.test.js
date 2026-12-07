import assert from "node:assert/strict";
import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { join } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";

const extensionsRoot = fileURLToPath(new URL("../..", import.meta.url));
const chromiumRoot = join(extensionsRoot, "chromium");
const firefoxRoot = join(extensionsRoot, "firefox");
const sharedRoot = join(extensionsRoot, "shared");

test("both output folders load and collectLinks has one shared source", () => {
    assertLoadable(chromiumRoot);
    assertLoadable(firefoxRoot);

    const definitions = countMatches(sharedRoot, ".ts", /function collectLinks\b/g, new Set(["dist", "node_modules"]));
    assert.equal(definitions, 1);
    assert.equal(countMatches(join(chromiumRoot, "src"), "", /collectLinks/g), 0);
    assert.equal(countMatches(join(firefoxRoot, "src"), "", /function collectLinks\b/g), 0);
    assert.equal(countMatches(join(firefoxRoot, "src"), "", /collectLinks/g), 0);

    const sharedIntake = readFileSync(join(sharedRoot, "dist", "intake.js"), "utf8");
    assert.equal((sharedIntake.match(/function collectLinks\b/g) ?? []).length, 1);
    assert.equal(readFileSync(join(chromiumRoot, "intake.js"), "utf8"), sharedIntake);
    assert.equal(readFileSync(join(firefoxRoot, "intake.js"), "utf8"), sharedIntake);

    const intentDefinitions = countMatches(
        sharedRoot,
        ".ts",
        /function createBrowserIntent\b/g,
        new Set(["dist", "node_modules"]),
    );
    assert.equal(intentDefinitions, 1);
    const sharedIntent = readFileSync(join(sharedRoot, "dist", "intent.js"), "utf8");
    assert.equal((sharedIntent.match(/function createBrowserIntent\b/g) ?? []).length, 1);
    assert.equal(readFileSync(join(chromiumRoot, "intent.js"), "utf8"), sharedIntent);
    assert.equal(readFileSync(join(firefoxRoot, "intent.js"), "utf8"), sharedIntent);

    for (const folder of [chromiumRoot, firefoxRoot]) {
        const background = readFileSync(join(folder, "background.js"), "utf8");
        assert.match(background, /collectLinks/);
        assert.match(background, /from\s+"\.\/intake\.js"/);
        assert.match(background, /from\s+"\.\/captureRules\.js"/);
        assert.match(background, /from\s+"\.\/browserApi\.js"/);
    }

    const firefoxManifest = JSON.parse(readFileSync(join(firefoxRoot, "manifest.json"), "utf8"));
    assert.deepEqual(firefoxManifest.permissions, ["nativeMessaging", "contextMenus", "storage", "webRequest", "downloads"]);
    assert.equal(firefoxManifest.permissions.includes("history"), false);
    assert.deepEqual(firefoxManifest.host_permissions, ["http://*/*", "https://*/*"]);
    assert.equal(
        firefoxManifest.internet_explorer_support,
        "Internet Explorer browsers are outside this version.",
    );
    assert.deepEqual(firefoxManifest.background.scripts, ["background.js"]);
    assert.equal(firefoxManifest.background.type, "module");
    const emitter = readFileSync(join(firefoxRoot, "emit-manifest.mjs"), "utf8");
    assert.match(emitter, /Internet Explorer browsers are outside this version/);
});

function assertLoadable(folder) {
    const manifestPath = join(folder, "manifest.json");
    assert.equal(existsSync(manifestPath), true, manifestPath);
    const manifest = JSON.parse(readFileSync(manifestPath, "utf8"));
    const pending = referencedScripts(manifest);
    assert.ok(pending.length >= 2, folder);
    const seen = new Set();

    while (pending.length > 0) {
        const relative = pending.pop();
        assert.equal(relative.endsWith(".ts"), false, relative);
        const fullPath = join(folder, relative);
        assert.equal(existsSync(fullPath), true, fullPath);
        if (seen.has(fullPath)) {
            continue;
        }

        seen.add(fullPath);
        const source = readFileSync(fullPath, "utf8");
        for (const match of source.matchAll(/from\s+"(\.\/[^"]+)"/g)) {
            pending.push(match[1].slice(2));
        }
    }
}

function referencedScripts(manifest) {
    const files = [];
    const background = manifest.background ?? {};
    if (typeof background.service_worker === "string") {
        files.push(background.service_worker);
    }

    if (Array.isArray(background.scripts)) {
        for (const script of background.scripts) {
            files.push(script);
        }
    }

    for (const entry of manifest.content_scripts ?? []) {
        for (const script of entry.js ?? []) {
            files.push(script);
        }
    }

    return files;
}

function countMatches(root, extension, pattern, skipped = new Set(["node_modules"])) {
    if (!existsSync(root)) {
        return 0;
    }

    let count = 0;
    const visit = (directory) => {
        for (const name of readdirSync(directory)) {
            const path = join(directory, name);
            if (statSync(path).isDirectory()) {
                if (!skipped.has(name)) {
                    visit(path);
                }
                continue;
            }

            if (extension.length > 0 && !name.endsWith(extension)) {
                continue;
            }

            count += readFileSync(path, "utf8").match(pattern)?.length ?? 0;
        }
    };

    visit(root);
    return count;
}
