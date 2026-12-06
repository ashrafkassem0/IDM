// Groups media requests the page already made into quality rows.
// The page address only groups those rows. It is never turned into a download address.
// Height wins when it is present. Bitrate is used when height is absent.
// Extension and size are used only when both height and bitrate are absent.
// No row is selected until the user clicks one. The highest quality is not chosen for them.
export const SelectQualityCommand = "SelectQuality";
/**
 * One group per page address, in first-seen order.
 * Two requests for one page stay two items. An empty input yields no group and no item.
 */
export function assembleQualityList(requests, selectedId = "") {
    const groups = [];
    const indexByPage = new Map();
    const ordinalByRequest = new Map();
    const mutable = [];
    for (const request of requests) {
        const url = typeof request.url === "string" ? request.url.trim() : "";
        if (url.length === 0) {
            continue;
        }
        const pageAddress = typeof request.pageAddress === "string" ? request.pageAddress.trim() : "";
        let groupIndex = indexByPage.get(pageAddress);
        if (groupIndex === undefined) {
            groupIndex = mutable.length;
            indexByPage.set(pageAddress, groupIndex);
            mutable.push({ pageAddress, items: [] });
        }
        const ordinalKey = `${pageAddress}\u0000${url}`;
        const ordinal = ordinalByRequest.get(ordinalKey) ?? 0;
        ordinalByRequest.set(ordinalKey, ordinal + 1);
        const id = qualityItemId(pageAddress, url, ordinal);
        mutable[groupIndex].items.push({
            id,
            url,
            pageAddress,
            label: qualityLabel(request),
            selected: selectedId.length > 0 && selectedId === id,
        });
    }
    for (const group of mutable) {
        groups.push({ pageAddress: group.pageAddress, items: group.items });
    }
    return groups;
}
/** Flat rows in group order. An empty request list returns an empty array. */
export function listQualityItems(requests, selectedId = "") {
    return flattenQualityItems(assembleQualityList(requests, selectedId));
}
/** Marks the clicked row and clears every other row. An unknown id clears the selection. */
export function selectQualityItem(groups, itemId) {
    if (groups.length === 0) {
        return [];
    }
    const chosen = itemId.length > 0 && groups.some((group) => group.items.some((item) => item.id === itemId));
    return groups.map((group) => ({
        pageAddress: group.pageAddress,
        items: group.items.map((item) => ({
            id: item.id,
            url: item.url,
            pageAddress: item.pageAddress,
            label: item.label,
            selected: chosen && item.id === itemId,
        })),
    }));
}
/** The id of the row the user clicked, or an empty string when nothing is selected. */
export function chosenQualityId(groups) {
    for (const group of groups) {
        for (const item of group.items) {
            if (item.selected) {
                return item.id;
            }
        }
    }
    return "";
}
export function flattenQualityItems(groups) {
    const items = [];
    for (const group of groups) {
        for (const item of group.items) {
            items.push(item);
        }
    }
    return items;
}
function qualityItemId(pageAddress, url, ordinal) {
    return `${pageAddress}\u0000${url}\u0000${ordinal}`;
}
function qualityLabel(request) {
    const height = presentNumber(request.height);
    if (height !== null) {
        return `${formatQuantity(height)}p`;
    }
    const bitrate = presentNumber(request.bitrate);
    if (bitrate !== null) {
        return `${formatQuantity(bitrate)} kbps`;
    }
    const parts = [];
    const extension = requestExtension(request);
    if (extension !== null) {
        parts.push(extension);
    }
    const size = presentNumber(request.size);
    if (size !== null) {
        parts.push(formatByteSize(size));
    }
    return parts.join(" · ");
}
function requestExtension(request) {
    if (typeof request.extension === "string") {
        const stated = cleanExtension(request.extension);
        if (stated !== null) {
            return stated;
        }
    }
    return extensionFromUrl(request.url);
}
function cleanExtension(value) {
    const cleaned = value.trim().replace(/^\./, "").toLowerCase();
    if (cleaned.length === 0 || cleaned.includes("/") || cleaned.includes("\\") || /\s/.test(cleaned)) {
        return null;
    }
    return cleaned;
}
function extensionFromUrl(url) {
    const match = /^(https|http):\/\/([^/?#]*)([^?#]*)/i.exec(url.trim());
    if (match === null) {
        return null;
    }
    const path = match[3] ?? "";
    const slash = path.lastIndexOf("/");
    const name = slash >= 0 ? path.slice(slash + 1) : path;
    const dot = name.lastIndexOf(".");
    if (dot <= 0 || dot === name.length - 1) {
        return null;
    }
    return cleanExtension(name.slice(dot + 1));
}
function presentNumber(value) {
    if (typeof value !== "number" || !Number.isFinite(value) || value <= 0) {
        return null;
    }
    return value;
}
function formatQuantity(value) {
    if (Number.isInteger(value)) {
        return value.toString(10);
    }
    return String(Math.round(value * 10) / 10);
}
function formatByteSize(size) {
    const units = ["B", "KB", "MB", "GB", "TB"];
    let value = size;
    let unit = 0;
    while (value >= 1024 && unit < units.length - 1) {
        value /= 1024;
        unit += 1;
    }
    const shown = value >= 10 || Number.isInteger(value)
        ? String(Math.round(value))
        : String(Math.round(value * 10) / 10);
    return `${shown} ${units[unit]}`;
}
