import { api } from "../chat/chat-api.js";

export default {
    setup() {
        const rows = Vue.ref([]), total = Vue.ref(0), offset = Vue.ref(0);
        const busy = Vue.ref(false), error = Vue.ref(""), status = Vue.ref("");
        const label = Vue.ref(""), maxUses = Vue.ref(1), validHours = Vue.ref(24);
        const created = Vue.ref(null), mode = Vue.ref(null);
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
        function closeSecret() {
            if (!confirm("Закрыть ссылку? Повторно получить этот код будет невозможно.")) return;
            created.value = null;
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
        const dateLabel = value => new Date(value).toLocaleString("ru-RU");
        Vue.onMounted(refresh);
        return {rows,total,offset,limit,busy,error,status,label,maxUses,validHours,created,mode,state,dateLabel,refresh,page,create,copy,closeSecret,revoke};
    },
    template: `<section class="admin-section">
        <div class="admin-heading"><button class="btn" type="button" :disabled="busy" @click="refresh"><material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить</button></div>
        <p v-if="mode !== null && mode !== 2" class="text-muted">Сейчас регистрация не требует приглашений или закрыта. Включите режим «По приглашениям» в настройках сервера.</p>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <form class="form" @submit.prevent="create">
            <h3>Создать приглашение</h3>
            <label class="field">Название (необязательно)<input class="input" v-model="label" maxlength="100" placeholder="Например, для друзей"></label>
            <label class="field">Количество использований<input class="input" type="number" min="1" max="10000" required v-model.number="maxUses"></label>
            <label class="field">Срок действия, часов<input class="input" type="number" min="1" max="8760" required v-model.number="validHours"></label>
            <button class="btn btn-primary" :disabled="busy||!!created">Создать приглашение</button>
        </form>
        <section v-if="created" class="admin-section">
            <h3>Ссылка для регистрации</h3><p>Скопируйте её сейчас: после закрытия или обновления страницы восстановить код нельзя.</p>
            <label class="field">Ссылка<input class="input" readonly :value="created.url" @focus="$event.target.select()"></label>
            <div class="admin-actions"><button class="btn btn-primary" @click="copy">Копировать ссылку</button><button class="btn" @click="closeSecret">Закрыть</button></div>
        </section>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название / ID</th><th>Создано</th><th>Действует до</th><th>Использовано</th><th>Осталось</th><th>Статус</th><th>Действия</th></tr></thead>
            <tbody><tr v-for="row in rows" :key="row.id"><td>{{row.label||'Без названия'}}<br><small>{{row.id}}</small></td><td>{{dateLabel(row.createdAtUtc)}}</td><td>{{dateLabel(row.expiresAtUtc)}}</td><td>{{row.usedCount}} / {{row.maxUses}}</td><td>{{state(row)==='Действует'?Math.max(0,row.maxUses-row.usedCount):0}}</td><td>{{state(row)}}</td><td><button class="btn" :disabled="busy||!!row.revokedAtUtc" @click="revoke(row)">Отозвать</button></td></tr></tbody>
        </table><p v-if="!rows.length&&!busy" class="text-muted">Приглашений пока нет.</p></div>
        <div class="admin-heading"><span>Всего: {{total}}</span><div class="admin-actions"><button class="btn" :disabled="busy||offset===0" @click="page(-1)">Назад</button><button class="btn" :disabled="busy||offset+limit>=total" @click="page(1)">Далее</button></div></div>
    </section>`
};
