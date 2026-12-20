import UiTree from "./UiTree.js";
import ModuleMedia from "./ModuleMedia.js";
import IconButton from "../../components/IconButton.js";
import ModuleActionButtons from "./ModuleActionButtons.js";
import ModuleAudience from "./ModuleAudience.js";
import ModuleFormField from "./ModuleFormField.js";
import { fieldVisible, isGuid, list, moduleActions, moduleApi, moduleFields, moduleLink, moduleScreenData }
    from "./module-contract.js";

const dateTime = new Intl.DateTimeFormat("ru", { dateStyle: "medium", timeStyle: "short" });

export default {
    components: { UiTree, ModuleMedia, IconButton, ModuleActionButtons, ModuleAudience, ModuleFormField },
    props: { entry: Object, context: Object },
    emits: ["navigate", "updated", "busy", "title"],
    setup(props, { emit }) {
        const page = Vue.shallowRef(null);
        const history = [];
        const canGoBack = Vue.ref(false);
        const form = Vue.ref(null);
        const values = Vue.reactive(Object.create(null));
        const audience = Vue.ref(null);
        const loading = Vue.ref(true);
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        const status = Vue.ref("");
        const controller = new AbortController();
        const fields = Vue.computed(() => moduleFields(page.value?.fields).filter(field => fieldVisible(field, values)));
        const actions = Vue.computed(() => availableActions(page.value?.actions));
        const canSubmit = Vue.computed(() => page.value?.kind !== "call-audience" || audience.value?.valid !== false);
        const primary = Vue.computed(() => actions.value.find(action => action.method !== "GET"));
        Vue.watch(busy, value => emit("busy", value));

        function availableActions(items) {
            return moduleActions(items, props.entry.moduleId, props.context);
        }

        function select(section) {
            page.value = section;
            emit("title", section.title);
            for (const key of Object.keys(values)) delete values[key];
            for (const field of moduleFields(section.fields)) {
                values[field.id] = section.values?.[field.id] ?? (
                    field.kind === "timezone" ? Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC"
                        : ["multiselect", "links"].includes(field.kind) ? []
                            : field.kind === "checkbox" ? false : "");
            }
            audience.value = null;
        }

        async function load(url, initial) {
            const payload = await moduleApi(props.entry.moduleId, url, props.context, { signal: controller.signal });
            const screen=moduleScreenData(payload, initial);
            const content=({list:"Items",form:"Fields","media-gallery":"Gallery","call-audience":"Audience"})[screen.kind];
            screen.ui ??= props.entry.regions?.["page."+screen.kind] || {type:"Column",children:[
                {type:"Text",visible:"{data.description}",text:"{data.description}",style:"muted"},
                {type:content},{type:"Actions"}
            ]};
            return screen;
        }

        async function init() {
            loading.value = true;
            error.value = "";
            try { select(await load(props.entry.dataUrl, props.entry)); }
            catch (failure) { if (!controller.signal.aborted) error.value = failure.message; }
            finally { loading.value = false; }
        }

        function back() {
            select(history.pop());
            canGoBack.value = history.length > 0;
            error.value = status.value = "";
        }

        function formValues() {
            const result = {};
            for (const field of fields.value) {
                const value = values[field.id];
                if (field.required && (value === "" || value == null || value === false || Array.isArray(value) && !value.length))
                    throw new Error("Заполните поле «" + field.label + "».");
                result[field.id] = value;
            }
            return result;
        }

        function resultTarget(result) {
            if (isGuid(result?.callId)) return { type: "call", id: result.callId };
            if (isGuid(result?.chatId)) return { type: "chat", id: result.chatId };
            return null;
        }

        async function run(action) {
            if (!action || busy.value || action.method !== "GET" && (!canSubmit.value || form.value?.reportValidity() === false))
                return;
            error.value = status.value = "";
            if (action.navigation === "url") {
                const url = moduleLink(action.url);
                if (url) window.open(url, "_blank", "noopener,noreferrer");
                return;
            }
            if (action.navigation === "chat" || action.navigation === "call") {
                emit("navigate", { type: action.navigation, id: action.url });
                return;
            }
            busy.value = true;
            try {
                if (action.navigation === "screen") {
                    const section = await load(action.url, { title: action.label, kind: "list" });
                    history.push(page.value);
                    canGoBack.value = true;
                    select(section);
                    return;
                }
                const data = action.method === "GET" ? undefined : page.value.kind === "call-audience"
                    ? { ...page.value.values, groups: audience.value?.groups ?? [], excludedUserIds: audience.value?.excludedUserIds ?? [] }
                    : formValues();
                const result = await moduleApi(props.entry.moduleId, action.url, props.context,
                    { method: action.method, data, signal: controller.signal });
                if (typeof result?.message === "string") status.value = result.message;
                if (action.method !== "GET") emit("updated");
                const target = resultTarget(result);
                if (target) emit("navigate", target);
            } catch (failure) {
                if (!controller.signal.aborted) error.value = failure.message;
            } finally { busy.value = false; }
        }

        function dispatch(id){
            const action=actions.value.find(a=>"action."+a.id===id);
            if(action)void run(action);
        }
        function change(key,value){
            if(fields.value.some(f=>f.id===key))values[key]=value;
        }
        Vue.onMounted(init);
        Vue.onBeforeUnmount(() => controller.abort());
        function itemTime(item) {
            const timestamp = Date.parse(item.startsAtUtc);
            if (!Number.isFinite(timestamp)) return "";
            return dateTime.format(timestamp) + (item.durationMinutes > 0 ? ` · ${item.durationMinutes} мин` : "");
        }

        return { dispatch, change, list, itemTime, availableActions, canGoBack, values, fields, page, actions, audience, loading, busy,
            error, status, form, primary, canSubmit, init, back, run };
    },
    template: `<div class="module-screen" :aria-busy="loading || busy">
        <icon-button v-if="canGoBack" icon="ArrowBackOutlined" label="Назад" :disabled="busy" @click="back"></icon-button>
        <p v-if="loading" class="text-muted" role="status">Загрузка…</p>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{ status }}</p>
        <button v-if="!page && error" type="button" class="btn" @click="init">Повторить</button>
        <template v-if="page">
            <ui-tree :node="page.ui" :scope="{data:page,values}" @dispatch="dispatch" @change="change">
            <template #Gallery><div class="module-gallery">
                <module-media v-for="item in list(page.items)" :key="item.url" :entry="entry" :context="context" :item="item"></module-media>
            </div></template>
            <template #Items>
                <ul v-if="list(page.items).length" class="module-list">
                    <li v-for="(item, position) in list(page.items)" :key="position" class="module-list-item">
                        <strong>{{ item.title }}</strong>
                        <time v-if="itemTime(item)" :datetime="item.startsAtUtc" class="text-muted">{{ itemTime(item) }}</time>
                        <small v-if="item.description" class="text-muted">{{ item.description }}</small>
                        <module-action-buttons :actions="availableActions(item.actions)" :busy="busy" @run="run"></module-action-buttons>
                    </li>
                </ul>
                <p v-else class="text-muted">Список пуст.</p>
            </template>
            <template #Fields><form ref="form" class="form" @submit.prevent="run(primary)">
                <module-form-field v-for="field in fields" :key="field.id" :field="field"
                    v-model="values[field.id]"></module-form-field>
            </form></template>
            <template #Audience><module-audience :groups="page.groups"
                @update="audience = $event"></module-audience></template>
            <template #Actions><module-action-buttons :actions="actions" :busy="busy || !canSubmit" @run="run"></module-action-buttons></template>
            </ui-tree>
        </template>
    </div>`
};
