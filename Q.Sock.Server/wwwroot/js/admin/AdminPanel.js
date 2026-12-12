import { api } from "../chat/chat-api.js";
import SelectField from "../components/SelectField.js";
import AdminCalls from "./AdminCalls.js";
import AdminInvites from "./AdminInvites.js";
import AdminPlugins from "./AdminPlugins.js";
import AdminSpaces from "./AdminSpaces.js";
import AdminStorage from "./AdminStorage.js";
import AdminUsers from "./AdminUsers.js";

export default {
    components: { AdminCalls, AdminInvites, AdminPlugins, AdminSpaces, AdminStorage, AdminUsers, SelectField },
    props: { section: { type: String, required: true } },
    setup(props) {
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        const status = Vue.ref("");
        const counts = Vue.ref(null);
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
                    const [users, spaces] = await Promise.all([api("admin/users?limit=1"), api("admin/spaces")]);
                    counts.value = { users: users.total, spaces: spaces.length };
                } else if (section === "audit") {
                    audit.value = await api("admin/audit");
                } else if (section === "settings") {
                    policy.value = await api("admin/policy");
                }
            });
        }

        function save() {
            const { registrationMode, maxUploadMb } = policy.value;
            return run(async () => {
                await api("admin/policy", { method: "PUT", data: { registrationMode, maxUploadMb } });
                status.value = "Настройки сохранены.";
            });
        }

        function backup() {
            if (!confirm("Резервная копия содержит конфиденциальные данные. Скачать базу?")) return;
            return run(async () => {
                const blob = await api("admin/backup", { method: "POST", blob: true });
                const url = URL.createObjectURL(blob);
                const link = document.createElement("a");
                link.href = url;
                link.download = "qsock-" + new Date().toISOString().slice(0, 10) + ".db";
                link.click();
                setTimeout(() => URL.revokeObjectURL(url), 1000);
            });
        }

        Vue.onMounted(() => {
            if (["overview", "audit", "settings"].includes(props.section)) void load();
        });
        return { busy, error, status, counts, audit, policy, load, save, backup,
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
                    <div><dt>Пространства</dt><dd>{{ counts.spaces }}</dd></div>
                </dl>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
            </section>
            <admin-users v-else-if="section === 'users'"></admin-users>
            <admin-invites v-else-if="section === 'invites'"></admin-invites>
            <admin-spaces v-else-if="section === 'spaces'"></admin-spaces>
            <admin-calls v-else-if="section === 'calls'"></admin-calls>
            <admin-storage v-else-if="section === 'storage'"></admin-storage>
            <admin-plugins v-else-if="section === 'plugins'"></admin-plugins>
            <section v-else-if="section === 'audit'" class="admin-section">
                <div v-if="audit.length" class="admin-table-scroll">
                    <table class="admin-table">
                        <thead><tr><th>Действие</th><th>Объект</th><th>Время</th></tr></thead>
                        <tbody><tr v-for="row in audit" :key="row.id">
                            <td>{{ row.action }}</td><td>{{ row.target }}</td><td>{{ dateLabel(row.atUtc) }}</td>
                        </tr></tbody>
                    </table>
                </div>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
                <p v-else-if="!error" class="chat-empty">Записей пока нет</p>
            </section>
            <section v-else-if="section === 'settings'" class="admin-section">
                <form v-if="policy" class="form admin-policy-form" @submit.prevent="save">
                    <select-field label="Режим регистрации" :model-value="String(policy.registrationMode)"
                        @update:model-value="policy.registrationMode = Number($event)">
                        <option value="0">Закрытая</option>
                        <option value="1">Открытая</option>
                        <option value="2">По приглашениям</option>
                    </select-field>
                    <label class="field">Лимит файла, МБ
                        <input class="input" type="number" min="1" max="100" required v-model.number="policy.maxUploadMb">
                    </label>
                    <button class="btn btn-primary" :disabled="busy">
                        <material-icon name="SaveOutlined" :size="18" aria-hidden="true"></material-icon>Сохранить
                    </button>
                </form>
                <p v-else-if="busy" class="chat-empty" role="status">Загрузка…</p>
            </section>
            <section v-else-if="section === 'backup'" class="admin-section">
                <p>Снимок базы SQLite. Вложения и конфигурация не входят в этот файл.</p>
                <div><button class="btn" type="button" :disabled="busy" @click="backup">
                    <material-icon name="DownloadOutlined" :size="18" aria-hidden="true"></material-icon>Скачать базу
                </button></div>
            </section>
        </div>
    `
};
