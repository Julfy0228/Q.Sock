import { api } from "../chat-api.js";

const moduleIdPattern = /^[a-z][a-z0-9-]{0,62}$/;
const guidPattern = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const locations = new Set(["sidebar", "settings", "admin", "space", "chat", "participants", "call-audience", "none"]);
const kinds = new Set(["media-gallery", "ui", "list", "form", "member-decorations", "call-audience"]);
const methods = new Set(["GET", "POST", "PUT", "PATCH", "DELETE"]);
const textField = /^[a-zA-Z][a-zA-Z0-9_]{0,63}$/;
const fieldKinds = new Set(["text", "email", "date", "time", "datetime-local", "number", "select", "checkbox",
    "multiselect", "links", "timezone", "hidden"]);

export const isGuid = value => typeof value === "string" && guidPattern.test(value);
export const list = value => Array.isArray(value) ? value : [];

export function moduleEndpoint(moduleId, template, context) {
    if (!moduleIdPattern.test(moduleId) || typeof template !== "string") return null;
    const url = template.replace(/\{(spaceId|chatId|userId|messageId)\}/g, (_, key) => isGuid(context?.[key]) ? context[key] : "{}");
    const pathname = url.split("?")[0];
    if (!pathname.startsWith("/api/modules/" + moduleId + "/") || /[\\{}#\s]/.test(url)
        || /%(2e|2f|5c|25)/i.test(pathname) || !/^\/[A-Za-z0-9._~/%-]+$/.test(pathname)) return null;
    const normalized = new URL(url, location.origin);
    if (normalized.origin !== location.origin || normalized.pathname !== pathname) return null;
    return normalized.pathname.slice("/api/".length) + normalized.search;
}

export function moduleApi(moduleId, url, context, options) {
    const path = moduleEndpoint(moduleId, url, context);
    if (!path) throw new Error("Ссылка модуля недоступна.");
    return api(path, { ...options, redirect: "error" });
}

export function moduleLink(url) {
    try {
        const link = new URL(url);
        if (["https:", "http:"].includes(link.protocol) && !link.username && !link.password) return link.href;
    } catch { }
    return null;
}

export function moduleEntries(manifests) {
    return list(manifests).flatMap(manifest => {
        if (manifest?.schemaVersion !== 1 || typeof manifest.id !== "string" || !moduleIdPattern.test(manifest.id))
            return [];
        return list(manifest.screens).filter(screen => typeof screen?.id === "string" && /^[a-zA-Z0-9_-]{1,64}$/.test(screen.id) && typeof screen.title === "string"
            && typeof screen.dataUrl === "string" && kinds.has(screen.kind) && locations.has(screen.location || "sidebar"))
            .map(screen => ({ ...screen, key: manifest.id + "/" + screen.id, moduleId: manifest.id,
                location: screen.location || "sidebar", icon: screen.icon || "ExtensionOutlined" }));
    });
}

export async function allowed(entry, context, signal) {
    if (!moduleEndpoint(entry.moduleId, entry.dataUrl, context)) return false;
    if (!entry.availabilityUrl) return true;
    try {
        const result = await moduleApi(entry.moduleId, entry.availabilityUrl, context, { signal });
        return result === true || result?.allowed === true;
    } catch { return false; }
}

export function moduleActions(actions, moduleId, context) {
    return list(actions).filter(action => {
        if (!action || typeof action.id !== "string" || typeof action.label !== "string" || !methods.has(action.method))
            return false;
        if (action.navigation === "url") return action.method === "GET" && moduleLink(action.url);
        if (action.navigation === "chat" || action.navigation === "call")
            return action.method === "GET" && isGuid(action.url);
        if (action.navigation === "screen" && action.method !== "GET") return false;
        return (!action.navigation || action.navigation === "screen") && moduleEndpoint(moduleId, action.url, context);
    });
}

export function moduleFields(fields) {
    return list(fields).filter(field => typeof field?.id === "string" && textField.test(field.id) && field.id !== "constructor"
        && fieldKinds.has(field.kind) && typeof field.label === "string");
}

export function moduleScreenData(payload, initial) {
    if (Array.isArray(payload)) return { ...initial, items: payload };
    if (payload && typeof payload === "object") {
        const kind = payload.kind || initial.kind;
        if (kinds.has(kind)) return { ...initial, ...payload, kind, title: payload.title || initial.title };
    }
    throw new Error("Клиент не поддерживает этот экран.");
}

export function fieldVisible(field, values) {
    if (!field.visibleWhenField) return true;
    const accepted = field.visibleWhenValues ?? [field.visibleWhenValue];
    return accepted.includes(String(values[field.visibleWhenField]));
}

const slots = new Map([
    ["workspace.sidebar", "sidebar"], ["space.toolbar", "space"],
    ["chat.toolbar", "chat"], ["settings.sections", "settings"], ["admin.sections", "admin"]
]);
const controls = new Set(["workspace.active-calls", "chat.new-group", "chat.details"]);
const label = value => typeof value === "string" && value.trim().length > 0 && value.length <= 160;
const icon = value => typeof value === "string" && /^[A-Za-z0-9_]{1,80}$/.test(value);

export function modulePatches(manifests, entries) {
    const byKey = new Map(entries.map(entry => [entry.key, entry]));
    const result = [];
    for (const manifest of list(manifests)) {
        if (manifest?.schemaVersion !== 1 || typeof manifest.id !== "string" || !moduleIdPattern.test(manifest.id)) continue;
        for (const patch of list(manifest.patches).slice(0, 100)) {
            if (!patch || typeof patch.target !== "string") continue;
            const location = slots.get(patch.target);
            const isControl = controls.has(patch.target);
            if (!(location && ["append", "prepend"].includes(patch.operation) ||
                isControl && ["hide", "update", "replace"].includes(patch.operation))) continue;
            const needsScreen = ["append", "prepend", "replace"].includes(patch.operation);
            const screen = needsScreen ? byKey.get(manifest.id + "/" + patch.screenId) : null;
            if (needsScreen && (!screen || !["list", "form"].includes(screen.kind))) continue;
            if (patch.availabilityUrl != null && typeof patch.availabilityUrl !== "string") continue;
            result.push({
                moduleId: manifest.id, target: patch.target, location,
                operation: patch.operation, screen,
                title: label(patch.title) ? patch.title : undefined,
                icon: icon(patch.icon) ? patch.icon : undefined,
                availabilityUrl: patch.availabilityUrl
            });
        }
    }
    return result;
}

export function composeSlot(location, entries, patches) {
    const original = entries.filter(entry => entry.location === location);
    const before = [], after = [];
    const seen = new Set(original.map(entry => entry.key));
    for (const patch of patches) {
        if (patch.location !== location || !patch.screen || seen.has(patch.screen.key)) continue;
        seen.add(patch.screen.key);
        const entry = { ...patch.screen, title: patch.title ?? patch.screen.title,
            icon: patch.icon ?? patch.screen.icon };
        (patch.operation === "prepend" ? before : after).push(entry);
    }
    return [...before, ...original, ...after];
}

export function composeControl(target, defaults, patches) {
    const result = { ...defaults, visible: true, replacement: null };
    // First applicable plugin wins for this built-in control, in catalogue order.
    const patch = patches.find(item => item.target === target);
    if (!patch) return result;
    if (patch.operation === "hide") result.visible = false;
    if (patch.operation === "replace") {
        result.replacement = patch.screen;
        result.title = patch.screen.title;
        result.icon = patch.screen.icon;
    }
    if (patch.title !== undefined) result.title = patch.title;
    if (patch.icon !== undefined) result.icon = patch.icon;
    return result;
}

export async function allowedPatch(patch, context, signal, activeEntries) {
    if (patch.screen && !activeEntries.some(entry => entry.key === patch.screen.key)) return false;
    if (!patch.availabilityUrl) return patch.availabilityUrl !== "";
    try {
        const result = await moduleApi(patch.moduleId, patch.availabilityUrl, context, { signal });
        return result === true || result?.allowed === true;
    } catch { return false; }
}
