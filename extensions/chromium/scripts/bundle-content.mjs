import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const extensionRoot = dirname(dirname(fileURLToPath(import.meta.url)));
const intake = readFileSync(join(extensionRoot, "intake.js"), "utf8");
const rules = readFileSync(join(extensionRoot, "captureRules.js"), "utf8");
const content = readFileSync(join(extensionRoot, "content.js"), "utf8");

if (!/^\s*import\s/m.test(content)) {
    throw new Error("content.js has no import. Run tsc before bundling the content script.");
}

const bundled = `${toClassic(intake)}\n${toClassic(rules)}\n${stripImports(content).trim()}\n`;

if (/^\s*(import|export)\s/m.test(bundled)) {
    throw new Error("Bundled content.js still has an import or export.");
}

writeFileSync(join(extensionRoot, "content.js"), bundled);

function toClassic(source) {
    return stripImports(source)
        .replace(/^\s*export\s+(?=function|const|class|async)/gm, "")
        .replace(/^\s*export\s*\{[^}]*\};?\s*$/gm, "")
        .trim();
}

function stripImports(source) {
    return source.replace(/^\s*import\s+[^;]+;\s*$/gm, "");
}
