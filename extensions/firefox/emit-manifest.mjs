// Internet Explorer browsers are outside this version.
// متصفحات Internet Explorer خارج النسخة.
// JSON cannot keep this comment, so the sentence is also stored in internet_explorer_support.

import { writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const manifest = {
    manifest_version: 3,
    name: "Internet Download Manager",
    version: "1.0.0",
    description: "Sends download intents to Internet Download Manager.",
    internet_explorer_support: "Internet Explorer browsers are outside this version.",
    browser_specific_settings: {
        gecko: {
            id: "idm@idm.local",
            strict_min_version: "115.0",
        },
    },
    permissions: ["nativeMessaging", "contextMenus", "storage", "webRequest", "downloads"],
    host_permissions: ["http://*/*", "https://*/*"],
    background: {
        scripts: ["background.js"],
        type: "module",
    },
    content_scripts: [
        {
            matches: ["http://*/*", "https://*/*"],
            js: ["content.js"],
            run_at: "document_start",
            all_frames: true,
        },
    ],
};

const folder = dirname(fileURLToPath(import.meta.url));
writeFileSync(join(folder, "manifest.json"), `${JSON.stringify(manifest, null, 2)}\n`);
