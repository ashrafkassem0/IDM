import { spawnSync } from "node:child_process";
import { copyFileSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { bundleContent } from "./bundle-content.mjs";

const sharedRoot = dirname(dirname(fileURLToPath(import.meta.url)));
const extensionsRoot = dirname(sharedRoot);
const chromiumRoot = join(extensionsRoot, "chromium");
const firefoxRoot = join(extensionsRoot, "firefox");
const distRoot = join(sharedRoot, "dist");
const tsc = join(chromiumRoot, "node_modules", "typescript", "lib", "tsc.js");

const compiled = spawnSync(process.execPath, [tsc, "-p", join(sharedRoot, "tsconfig.json")], {
    stdio: "inherit",
});
if (compiled.status !== 0) {
    process.exit(compiled.status ?? 1);
}

flattenCompiledModules(distRoot);

const modules = ["browserApi.js", "intake.js", "captureRules.js", "background.js", "intent.js", "mediaWatch.js", "qualityList.js"];
for (const folder of [chromiumRoot, firefoxRoot]) {
    for (const fileName of modules) {
        copyFileSync(join(distRoot, fileName), join(folder, fileName));
    }

    bundleContent(distRoot, folder);
}

const emitted = spawnSync(process.execPath, [join(firefoxRoot, "emit-manifest.mjs")], {
    stdio: "inherit",
});
if (emitted.status !== 0) {
    process.exit(emitted.status ?? 1);
}

function flattenCompiledModules(outputRoot) {
    const nested = join(outputRoot, "src");
    for (const name of readdirSync(nested)) {
        if (!name.endsWith(".js")) {
            continue;
        }

        const source = readFileSync(join(nested, name), "utf8");
        const rewritten = source
            .replaceAll('from "../intent.js"', 'from "./intent.js"')
            .replaceAll('from "../mediaWatch.js"', 'from "./mediaWatch.js"')
            .replaceAll('from "../qualityList.js"', 'from "./qualityList.js"');
        writeFileSync(join(outputRoot, name), rewritten);
    }

    rmSync(nested, { recursive: true, force: true });
}
