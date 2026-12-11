import { api } from "../chat-api.js";
import { allowed, isGuid, list, moduleApi, moduleEntries } from "./module-contract.js";

export function useModuleUi(context) {
    const entries = Vue.shallowRef([]);
    const active = Vue.shallowRef([]);
    let catalogue = null;

    async function load() {
        if (catalogue) return catalogue;
        catalogue = api("modules").then(data => {
            entries.value = moduleEntries(data);
        }).catch(() => { entries.value = []; }).finally(() => { catalogue = null; });
        return catalogue;
    }

    Vue.watch(() => [entries.value, context.value.spaceId, context.value.chatId], async (_, __, onCleanup) => {
        const scope = context.value;
        const controller = new AbortController();
        onCleanup(() => controller.abort());
        active.value = [];
        const resolved = await Promise.all(entries.value.map(async entry =>
            await allowed(entry, scope, controller.signal) ? entry : null));
        if (!controller.signal.aborted) active.value = resolved.filter(Boolean);
    }, { immediate: true });

    function at(location) {
        return active.value.filter(entry => entry.location === location);
    }

    async function callAudience(scope) {
        for (const entry of entries.value)
            if (entry.location === "call-audience" && await allowed(entry, scope)) return entry;
        return null;
    }

    return { at, load, callAudience };
}

export async function memberDecorations(entries, context, signal) {
    const responses = await Promise.all(entries.map(async entry => {
        try {
            const result = await moduleApi(entry.moduleId, entry.dataUrl, context, { signal });
            return { entry, result };
        } catch { return {}; }
    }));
    const descriptions = [];
    const people = new Map();
    for (const { entry, result } of responses) {
        if (typeof result?.description === "string" && result.description) descriptions.push(result.description);
        for (const person of list(result?.decorations)) {
            if (!isGuid(person?.userId)) continue;
            const item = people.get(person.userId) ?? { roles: [], captions: [] };
            const roles = list(person.roles).filter(role => typeof role?.name === "string").map((role, index) => ({
                id: entry.moduleId + "/" + (role.section || role.name + "/" + index),
                name: role.section || role.name,
                separateSection: typeof role.section === "string" && role.section.length > 0,
                color: typeof role.color === "string" && /^#[0-9a-f]{6}$/i.test(role.color) ? role.color : null,
                position: Number.isSafeInteger(role.position) ? role.position : 0
            }));
            item.roles.push(...roles);
            if (typeof person.roleCaption === "string" && person.roleCaption) item.captions.push(person.roleCaption);
            people.set(person.userId, item);
        }
    }
    return { descriptions, people };
}
