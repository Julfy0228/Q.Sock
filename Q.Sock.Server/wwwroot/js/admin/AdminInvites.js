import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";
import TextField from "../components/TextField.js";

export default {
    components: { IconButton, TextField },
    setup() {
        const rows = Vue.ref([]), total = Vue.ref(0), offset = Vue.ref(0);
        const busy = Vue.ref(false), error = Vue.ref(""), status = Vue.ref("");
        const label = Vue.ref(""), maxUses = Vue.ref(1), validHours = Vue.ref(24);
        const created = Vue.ref(null), mode = Vue.ref(null);
        const editor = Vue.ref(null), editorOpen = Vue.ref(false);
        const usage = Vue.ref(null), usageDialog = Vue.ref(null), usageOffset = Vue.ref(0), usagePage = Vue.ref(null);
        const editorTitle = Vue.useId();
        const limit = 50;
        const now = Vue.ref(Date.now());
        const timer = setInterval(() => { now.value = Date.now(); }, 30000);
        Vue.onUnmounted(() => { clearInterval(timer); created.value = null; });
        function state(row) {
            if (row.revokedAtUtc) return "Отозвано";
            if (Date.parse(row.expiresAtUtc) <= now.value) return "Истекло";
            if (row.usedCount >= row.maxUses) return "Исчерпано";
            return "Действует";
        }
        async function run(action) {
            if (busy.value) return;
            busy.value = true; error.value = ""; status.value = "";
            try { await action(); } catch (e) { error.value = e.message; }
            finally { busy.value = false; }
        }
        async function loadRows(page = offset.value) {
            const data = await api("admin/invites?" + new URLSearchParams({offset:page,limit}));
            rows.value = data.items; total.value = data.total; offset.value = page;
            now.value = Date.now();
        }
        function refresh() { return run(async () => {
            await loadRows();
            mode.value = (await api("admin/policy")).registrationMode;
        }); }
        function page(delta) { return run(() => loadRows(Math.max(0,offset.value+delta*limit))); }
        function create() {
            if (busy.value || created.value) return;
            return run(async () => {
                const result = await api("admin/invites",{method:"POST",data:{
                    label:label.value.trim(),maxUses:maxUses.value,validHours:validHours.value
                }});
                created.value = { id:result.invite.id, url:location.origin + "/register#invite=" + encodeURIComponent(result.code) };
                label.value = "";
                status.value = "Приглашение создано.";
                await loadRows(0);
            });
        }
        async function copy() {
            if (!created.value) return;
            try {
                await navigator.clipboard.writeText(created.value.url);
                status.value = "Ссылка скопирована.";
            } catch {
                error.value = "Не удалось скопировать ссылку автоматически. Выделите её и скопируйте вручную.";
            }
        }
        async function openEditor() {
            label.value = "";
            maxUses.value = 1;
            validHours.value = 24;
            error.value = status.value = "";
            editorOpen.value = true;
            await Vue.nextTick();
            editor.value?.showModal();
        }
        function closeEditor() {
            if (busy.value || (created.value && !confirm("Закрыть ссылку? Повторно получить этот код будет невозможно."))) return;
            editor.value?.close();
        }
        function resetEditor() {
            editorOpen.value = false;
            created.value = null;
            error.value = "";
        }
        function revoke(row) {
            if (busy.value || row.revokedAtUtc || !confirm("Отозвать приглашение? Новые регистрации по нему станут невозможны.")) return;
            return run(async () => {
                await api("admin/invites/" + encodeURIComponent(row.id) + "/revoke",{method:"POST"});
                if (created.value?.id === row.id) created.value = null;
                status.value = "Приглашение отозвано.";
                await loadRows();
            });
        }
        function listUses(offset = 0) {
            return run(async () => {
                usagePage.value = await api("admin/invites/" + usage.value.id + "/users?" + new URLSearchParams({ offset, limit }));
                usageOffset.value = offset;
            });
        }
        async function openUses(row) {
            usage.value = row;
            usagePage.value = null;
            usageDialog.value.showModal();
            await listUses();
        }
        const dateLabel = value => new Date(value).toLocaleString("ru-RU");
        Vue.onMounted(refresh);
        return {rows,total,offset,limit,busy,error,status,label,maxUses,validHours,created,mode,state,dateLabel,refresh,page,create,copy,
            editor,editorOpen,editorTitle,openEditor,closeEditor,resetEditor,revoke,usage,usageDialog,usageOffset,usagePage,listUses,openUses};
    },
    template: `<section class="admin-section">
        <div class="admin-heading">
            <button class="btn" type="button" :disabled="busy" @click="refresh"><material-icon name="RefreshOutlined" :size="18"></material-icon>Обновить</button>
            <button class="btn btn-primary" type="button" :disabled="busy" @click="openEditor"><material-icon name="PersonAddOutlined" :size="18"></material-icon>Создать приглашение</button>
        </div>
        <p v-if="mode !== null && mode !== 2" class="text-muted">Сейчас регистрация не требует приглашений или закрыта. Включите режим «По приглашениям» в настройках сервера.</p>
        <p v-if="error && !editorOpen && !usage" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status && !editorOpen" class="feedback" data-kind="success" role="status">{{status}}</p>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Кто создал</th><th>Создано</th><th>Действует до</th><th>Использовано</th><th>Осталось</th><th>Статус</th><th>Действия</th></tr></thead>
            <tbody><tr v-for="row in rows" :key="row.id"><td>{{row.label||'Без названия'}}</td><td>{{row.creatorLogin ? '@' + row.creatorLogin : '—'}}</td><td>{{dateLabel(row.createdAtUtc)}}</td><td>{{dateLabel(row.expiresAtUtc)}}</td><td>{{row.usedCount}} / {{row.maxUses}}</td><td>{{state(row)==='Действует'?Math.max(0,row.maxUses-row.usedCount):0}}</td><td>{{state(row)}}</td><td><div class="admin-actions">
                <icon-button icon="PeopleOutlineOutlined" label="Кто использовал" :disabled="busy || !row.usedCount" @click="openUses(row)"></icon-button>
                <icon-button icon="BlockOutlined" label="Отозвать" danger :disabled="busy || !!row.revokedAtUtc" @click="revoke(row)"></icon-button>
                </div></td></tr></tbody>
        </table><p v-if="!rows.length&&!busy" class="admin-table-empty text-muted">Приглашений пока нет.</p></div>
        <div class="admin-heading"><span>Всего: {{total}}</span><div class="admin-actions">
            <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy||offset===0" @click="page(-1)"></icon-button>
            <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy||offset+limit>=total" @click="page(1)"></icon-button>
        </div></div>
        <dialog ref="usageDialog" class="card chat-modal admin-editor" aria-label="Кто использовал приглашение" @close="usage = null" @cancel="busy && $event.preventDefault()">
            <header><h2>Кто использовал приглашение</h2><icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="usageDialog.close()"></icon-button></header>
            <p v-if="error && usage" class="feedback" data-kind="error" role="alert">{{ error }}</p>
            <template v-if="usagePage">
                <ul><li v-for="user in usagePage.items" :key="user.userName">{{ user.displayName }} · @{{ user.userName }}</li></ul>
                <p v-if="usagePage.untracked" class="text-muted">Регистраций без доступных сведений: {{ usagePage.untracked }}</p>
                <div class="admin-actions" v-if="usagePage.total > limit">
                    <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy || !usageOffset" @click="listUses(usageOffset-limit)"></icon-button>
                    <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy || usageOffset+limit>=usagePage.total" @click="listUses(usageOffset+limit)"></icon-button>
                </div>
            </template>
        </dialog>
        <dialog ref="editor" class="card chat-modal admin-editor" :aria-labelledby="editorTitle" @cancel.prevent="closeEditor" @close="resetEditor">
            <header><h2 :id="editorTitle">{{created ? 'Ссылка для регистрации' : 'Создать приглашение'}}</h2>
                <icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="closeEditor"></icon-button>
            </header>
            <p v-if="error && editorOpen" class="feedback" data-kind="error" role="alert">{{error}}</p>
            <p v-if="status && editorOpen" class="feedback" data-kind="success" role="status">{{status}}</p>
            <form v-if="!created" class="form" @submit.prevent="create">
                <text-field label="Название (необязательно)" icon="BadgeOutlined" v-model="label" maxlength="100" placeholder="Например, для друзей" autofocus></text-field>
                <label class="field">Количество использований<input-shell icon="PeopleOutlineOutlined"><input class="input" type="number" min="1" max="10000" placeholder="Например, 1" required v-model.number="maxUses"></input-shell></label>
                <label class="field">Срок действия, часов<input-shell icon="ScheduleOutlined"><input class="input" type="number" min="1" max="8760" placeholder="Например, 24" required v-model.number="validHours"></input-shell></label>
                <button class="btn btn-primary" :disabled="busy"><material-icon name="PersonAddOutlined" :size="18"></material-icon>Создать</button>
            </form>
            <section v-else class="admin-section">
                <p>Скопируйте ссылку. После закрытия окна восстановить код нельзя.</p>
                <label class="field">Ссылка<input-shell icon="LinkOutlined"><input class="input" readonly :value="created.url" @focus="$event.target.select()"></input-shell></label>
                <button class="btn btn-primary" type="button" @click="copy"><material-icon name="ContentCopyOutlined" :size="18"></material-icon>Копировать ссылку</button>
            </section>
        </dialog>
    </section>`
};
