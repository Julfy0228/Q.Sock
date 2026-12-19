import { api } from "../chat/chat-api.js";
import { auditLabels } from "./audit-labels.js";
import IconButton from "../components/IconButton.js";
import SelectField from "../components/SelectField.js";
import AdminCalls from "./AdminCalls.js";
import AdminChats from "./AdminChats.js";
import AdminInvites from "./AdminInvites.js";
import AdminPlugins from "./AdminPlugins.js";
import AdminSpaces from "./AdminSpaces.js";
import AdminStorage from "./AdminStorage.js";
import AdminUsers from "./AdminUsers.js";

export default {
    components: { AdminCalls, AdminChats, AdminInvites, AdminPlugins, AdminSpaces, AdminStorage, AdminUsers, IconButton, SelectField },
    props: { section: { type: String, required: true } },
    setup(props) {
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        const status = Vue.ref("");
        const counts = Vue.ref(null);
        const onlineUsers = Vue.ref([]);
        const onlineOffset = Vue.ref(0);
        const onlineTotal = Vue.ref(0);
        const onlineLimit = 30;
        const audit = Vue.ref([]);
        const policy = Vue.ref(null);

        async function run(action) {
            if (busy.value) return;
            busy.value = true;
            error.value = "";
            status.value = "";
            try { await action(); }
            catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        function load() {
            const section = props.section;
            return run(async () => {
                if (section === "overview") {
                    const [users, spaces] = await Promise.all([api("admin/users?limit=1"), api("admin/spaces"), loadOnline(0)]);
                    counts.value = { users: users.total, spaces: spaces.length };
                } else if (section === "audit") {
                    audit.value = await api("admin/audit");
                } else if (section === "settings") {
                    policy.value = await api("admin/policy");
                }
            });
        }

        async function loadOnline(offset) {
            const page = await api("admin/users/online?" + new URLSearchParams({ offset, limit: onlineLimit }));
            onlineUsers.value = page.items;
            onlineTotal.value = page.total;
            onlineOffset.value = offset;
        }

        const pageOnline = delta => run(() => loadOnline(onlineOffset.value + delta * onlineLimit));

        function restart() {
            if (!confirm("Перезапустить Q.Sock? Соединения временно прервутся. Несохранённые изменения могут потеряться.")) return;
            return run(async () => {
                const {instance, supported} = await api("admin/restart");
                if (!supported) throw new Error("Перезапуск доступен для службы qsock.service с автоперезапуском.");
                await api("admin/restart", {method:"POST", data:{instance}});
                status.value="Перезапуск сервера…";
                for (let attempt=0;attempt<30;attempt++) {
                    await new Promise(resolve=>setTimeout(resolve,1500));
                    try {
                        const current=await api("admin/restart",{signal:AbortSignal.timeout(2500)});
                        if (current.instance && current.instance!==instance) {
                            location.reload();
                            return;
                        }
                    } catch { /* The service is offline during restart. */ }
                }
                throw new Error("Сервер не подтвердил перезапуск. Проверьте состояние qsock.service.");
            });
        }

        function save() {
            const { registrationMode, maxUploadMb } = policy.value;
            return run(async () => {
                await api("admin/policy", { method: "PUT", data: { registrationMode, maxUploadMb } });
                status.value = "Настройки сохранены.";
            });
        }

        function backup(archive = false) {
            if (!confirm("Резервная копия содержит конфиденциальные данные. Скачать?")) return;
            return run(async () => {
                const blob = await api(archive ? "admin/backup/archive" : "admin/backup", { method: "POST", blob: true });
                const url = URL.createObjectURL(blob);
                const link = document.createElement("a");
                link.href = url;
                link.download = "qsock-" + new Date().toISOString().slice(0, 10) + (archive ? ".zip" : ".db");
                link.click();
                setTimeout(() => URL.revokeObjectURL(url), 1000);
            });
        }

        Vue.onMounted(() => {
            if (["overview", "audit", "settings"].includes(props.section)) void load();
        });
        return { restart, busy, error, status, counts, audit, auditLabels, policy, load, save, backup, onlineUsers, onlineOffset, onlineTotal, onlineLimit, pageOnline,
            dateLabel: value => new Date(value).toLocaleString("ru-RU") };
    },
    template: `
        <div class="admin-content">
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
            <p v-if="status" class="feedback" data-kind="success" role="status">{{ status }}</p>
            <section v-if="section === 'overview'" class="admin-section">
                <div class="admin-heading">
                    <button class="btn" type="button" :disabled="busy" @click="load">
                        <material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить
                    </button>
                </div>
                <dl v-if="counts" class="admin-stats">
                    <div><dt>Пользователи</dt><dd>{{ counts.users }}</dd></div>
                    <div><dt>В сети</dt><dd>{{ onlineTotal }}</dd></div>
                    <div><dt>Пространства</dt><dd>{{ counts.spaces }}</dd></div>
                </dl>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
                <div v-if="onlineUsers.length" class="admin-table-scroll">
                    <table class="admin-table" aria-label="Пользователи в сети">
                        <thead><tr><th scope="col">Имя</th><th scope="col">Логин</th></tr></thead>
                        <tbody><tr v-for="user in onlineUsers" :key="user.id">
                            <td>{{ user.displayName }}</td><td>{{ user.userName ? '@' + user.userName : '—' }}</td>
                        </tr></tbody>
                    </table>
                </div>
                <div v-if="onlineOffset || onlineTotal > onlineLimit" class="admin-actions">
                    <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy || onlineOffset === 0" @click="pageOnline(-1)"></icon-button>
                    <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy || onlineOffset + onlineLimit >= onlineTotal" @click="pageOnline(1)"></icon-button>
                </div>
            </section>
            <admin-users v-else-if="section === 'users'"></admin-users>
            <admin-chats v-else-if="section === 'chats'"></admin-chats>
            <admin-invites v-else-if="section === 'invites'"></admin-invites>
            <admin-spaces v-else-if="section === 'spaces'"></admin-spaces>
            <admin-calls v-else-if="section === 'calls'"></admin-calls>
            <admin-storage v-else-if="section === 'storage'"></admin-storage>
            <admin-plugins v-else-if="section === 'plugins'"></admin-plugins>
            <section v-else-if="section === 'audit'" class="admin-section">
                <div v-if="audit.length" class="admin-table-scroll">
                    <table class="admin-table">
                        <thead><tr><th>Действие</th><th>Время</th></tr></thead>
                        <tbody><tr v-for="row in audit" :key="row.id">
                            <td>{{ auditLabels[row.action] || 'Неизвестное действие' }}</td><td>{{ dateLabel(row.atUtc) }}</td>
                        </tr></tbody>
                    </table>
                </div>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
                <p v-else-if="!error" class="chat-empty">Записей пока нет</p>
            </section>
            <section v-else-if="section === 'settings'" class="admin-section">
                <form v-if="policy" class="form admin-policy-form" @submit.prevent="save">
                    <div class="admin-setting-row">
                        <span>Режим регистрации</span>
                        <select-field compact label="Режим регистрации" :model-value="String(policy.registrationMode)"
                            @update:model-value="policy.registrationMode = Number($event)">
                            <option value="0">Закрытая</option>
                            <option value="1">Открытая</option>
                            <option value="2">По приглашениям</option>
                        </select-field>
                    </div>
                    <label class="admin-setting-row"><span>Лимит файла, МБ</span>
                        <input-shell icon="AttachFileOutlined">
                            <input class="input" type="number" min="1" max="100" placeholder="Например, 25" required v-model.number="policy.maxUploadMb">
                        </input-shell>
                    </label>
                    <button class="btn btn-primary" :disabled="busy">
                        <material-icon name="SaveOutlined" :size="18" aria-hidden="true"></material-icon>Сохранить
                    </button>
                </form>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
                <div class="admin-actions">
                    <button class="btn" type="button" :disabled="busy" @click="restart">
                        <material-icon name="RefreshOutlined" :size="18"></material-icon>Перезапустить сервер
                    </button>
                </div>
            </section>
            <section v-else-if="section === 'backup'" class="admin-section">
                <p>Снимок базы SQLite. Вложения и конфигурация не входят в этот файл.</p>
                <div><button class="btn" type="button" :disabled="busy" @click="backup()">
                    <material-icon name="DownloadOutlined" :size="18" aria-hidden="true"></material-icon>Скачать базу
                </button>
                <button class="btn" type="button" :disabled="busy" @click="backup(true)">
                    <material-icon name="ArchiveOutlined" :size="18" aria-hidden="true"></material-icon>Скачать базу и вложения (ZIP)
                </button></div>
            </section>
        </div>
    `
};
