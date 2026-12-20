import { api } from "../chat-api.js";
import { allowed, isGuid, list, moduleApi, moduleEntries, modulePatches, composeSlot, composeControl, allowedPatch } from "./module-contract.js";

export function useModuleUi(context) {
    const entries = Vue.shallowRef([]);
    const active = Vue.shallowRef([]);
    const patches = Vue.shallowRef([]);
    const activePatches = Vue.shallowRef([]);
    let catalogue = null;

    async function load() {
        if (catalogue) return catalogue;
        catalogue = api("modules").then(data => {
            entries.value = moduleEntries(data);
            patches.value = modulePatches(data, entries.value);
        }).catch(() => { entries.value = []; patches.value = []; }).finally(() => { catalogue = null; });
        return catalogue;
    }

    Vue.watch(() => [entries.value, patches.value, context.value.spaceId, context.value.chatId], async (_, __, onCleanup) => {
        const scope = context.value;
        const controller = new AbortController();
        onCleanup(() => controller.abort());
        active.value = [];
        activePatches.value = [];
        const resolved = await Promise.all(entries.value.map(async entry =>
            await allowed(entry, scope, controller.signal) ? entry : null));
        const visible = resolved.filter(Boolean);
        const permitted = await Promise.all(patches.value.map(async patch =>
            await allowedPatch(patch, scope, controller.signal, visible) ? patch : null));
        if (!controller.signal.aborted) {
            active.value = visible;
            activePatches.value = permitted.filter(Boolean);
        }
    }, { immediate: true });

    function at(location) {
        return composeSlot(location, active.value, activePatches.value);
    }

    async function callAudience(scope) {
        for (const entry of entries.value)
            if (entry.location === "call-audience" && await allowed(entry, scope)) return entry;
        return null;
    }

    function control(target, defaults) { return composeControl(target, defaults, activePatches.value); }

    const regions=Vue.computed(()=>{
        const map=Object.create(null);
        for(const entry of active.value){
            for(const key of Object.keys(entry.regions||{})){
                (map[key]??=[]).push(entry);
            }
        }
        return map;
    });
    return { at, load, callAudience, control, regions };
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
