import { app } from "../js/app.js";
import AdminUsers from "../js/admin/AdminUsers.js";
import AdminSpaces from "../js/admin/AdminSpaces.js";
import AdminStorage from "../js/admin/AdminStorage.js";
import AdminInvites from "../js/admin/AdminInvites.js";
import AdminCalls from "../js/admin/AdminCalls.js";
import AdminPlugins from "../js/admin/AdminPlugins.js";
import { api } from "../js/chat/chat-api.js";

app.component("admin-workspace", {
    components: { AdminUsers, AdminSpaces, AdminStorage, AdminInvites, AdminCalls, AdminPlugins },
    setup() {
        const ready = Vue.ref(false), allowed = Vue.ref(false), error = Vue.ref("");
        const tab = Vue.ref("overview"), policy = Vue.ref(null), audit = Vue.ref([]), spaces = Vue.ref([]);
        const busy = Vue.ref(false), status = Vue.ref(""), total = Vue.ref(0);
        const tabs = [{id:"overview",title:"Обзор",icon:"DashboardOutlined"},{id:"users",title:"Пользователи",icon:"PeopleOutlineOutlined"},
            {id:"invites",title:"Приглашения",icon:"PersonAddOutlined"},{id:"spaces",title:"Пространства",icon:"GroupsOutlined"},{id:"calls",title:"Звонки",icon:"CallOutlined"},{id:"storage",title:"Хранилище",icon:"StorageOutlined"},{id:"plugins",title:"Плагины",icon:"ExtensionOutlined"},{id:"audit",title:"Журнал действий",icon:"HistoryOutlined"},
            {id:"settings",title:"Настройки",icon:"SettingsOutlined"},{id:"backup",title:"Резервные копии",icon:"BackupOutlined"}];
        async function run(action) {
            if (busy.value) return;
            busy.value = true; error.value = ""; status.value = "";
            try { await action(); } catch(failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }
        async function load() {
            await run(async () => {
                const me = await api("me");
                if (me.role !== 1) { error.value = "Доступ разрешён только администратору."; return; }
                allowed.value = true;
                [policy.value, spaces.value, audit.value] = await Promise.all([api("admin/policy"),api("admin/spaces"),api("admin/audit")]);
                total.value = (await api("admin/users?limit=1")).total;
            });
            ready.value = true;
        }
        function select(id) {
            tab.value = id;
            if (id === "overview" || id === "spaces" || id === "audit") void load();
        }
        function save() { return run(async () => { await api("admin/policy",{method:"PUT",data:{registrationMode:policy.value.registrationMode,maxUploadMb:policy.value.maxUploadMb}}); status.value = "Настройки сохранены."; }); }
        function backup() { return run(async () => {
            if (!confirm("Резервная копия содержит конфиденциальные данные. Скачать базу?")) return;
            const blob = await api("admin/backup",{method:"POST",blob:true});
            const url = URL.createObjectURL(blob), a = document.createElement("a");
            a.href = url; a.download = "qsock-" + new Date().toISOString().slice(0,10) + ".db";
            a.click(); setTimeout(() => URL.revokeObjectURL(url),1000);
        }); }
        Vue.onMounted(load);
        return {ready,allowed,error,tab,policy,audit,spaces,busy,status,total,tabs,load,select,save,backup,dateLabel:value=>new Date(value).toLocaleString("ru-RU")};
    },
    template: `<div class="admin-workspace">
        <header class="admin-top"><div class="admin-brand"><qsock-logo :size="30"></qsock-logo><strong>Администрирование</strong></div><div class="admin-actions"><theme-field palette></theme-field><a class="btn" href="/chats">К чатам</a></div></header>
        <p v-if="!ready" class="admin-notice" role="status">Загрузка…</p>
        <p v-else-if="!allowed" class="admin-notice" role="alert">{{error}}</p>
        <div v-else class="admin-layout">
            <nav class="admin-nav" aria-label="Разделы администрирования"><button v-for="item in tabs" :key="item.id" class="btn" :aria-current="tab === item.id ? 'page' : null" @click="select(item.id)"><material-icon :name="item.icon" :size="20"></material-icon>{{item.title}}</button></nav>
            <main class="admin-content">
                <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p><p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
                <section v-if="tab === 'overview'" class="admin-section"><h2>Обзор сервера</h2><div class="admin-stats"><div><small>Пользователи</small><strong>{{total}}</strong></div><div><small>Пространства</small><strong>{{spaces.length}}</strong></div></div><button class="btn" :disabled="busy" @click="load">Обновить</button></section>
                <admin-users v-else-if="tab === 'users'"></admin-users>
                <admin-invites v-else-if="tab === 'invites'"></admin-invites>
                <admin-spaces v-else-if="tab === 'spaces'"></admin-spaces>
                <admin-calls v-else-if="tab === 'calls'"></admin-calls>
                <admin-storage v-else-if="tab === 'storage'"></admin-storage>
                <admin-plugins v-else-if="tab === 'plugins'"></admin-plugins>
                <section v-else-if="tab === 'audit'" class="admin-section"><h2>Журнал действий</h2><div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Действие</th><th>Объект</th><th>Время</th></tr></thead><tbody><tr v-for="row in audit" :key="row.id"><td>{{row.action}}</td><td>{{row.target}}</td><td>{{dateLabel(row.atUtc)}}</td></tr></tbody></table></div></section>
                <section v-else-if="tab === 'settings'" class="admin-section"><h2>Настройки</h2><form v-if="policy" class="form" @submit.prevent="save"><label class="field">Режим регистрации<select class="input" v-model.number="policy.registrationMode"><option :value="0">Закрытая</option><option :value="1">Открытая</option><option :value="2">По приглашениям</option></select></label><label class="field">Лимит файла, МБ<input class="input" type="number" min="1" max="100" required v-model.number="policy.maxUploadMb"></label><button class="btn btn-primary" :disabled="busy">Сохранить</button></form></section>
                <section v-else-if="tab === 'backup'" class="admin-section"><h2>Резервные копии</h2><p>Снимок базы SQLite. Вложения и конфигурация не входят в этот файл.</p><button class="btn" :disabled="busy" @click="backup">Скачать базу</button></section>
            </main>
        </div>
    </div>`
});
