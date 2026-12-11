import { api } from "../chat-api.js";
import DeleteSpaceButton from "./DeleteSpaceButton.js";

export default {
    components: { DeleteSpaceButton },
    emits: ["space-deleted"],
    setup(_, { emit }) {
        const policy = Vue.ref(null);
        const audit = Vue.ref([]);
        const spaces = Vue.ref([]);
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        const status = Vue.ref("");
        const dateLabel = value => new Date(value).toLocaleString("ru-RU");
        const timestamp = new Date().toISOString().slice(0, 10);

        async function reload() {
            try {
                [policy.value, audit.value, spaces.value] = await Promise.all([api("admin/policy"), api("admin/audit"), api("admin/spaces")]);
            } catch (failure) { error.value = failure.message; }
        }

        async function run(action) {
            if (busy.value) return;
            busy.value = true;
            error.value = status.value = "";
            try { await action(); }
            catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        function save() {
            return run(async () => {
                await api("admin/policy", { method:"PUT", data:policy.value });
                status.value = "Настройки сохранены.";
                audit.value = await api("admin/audit");
            });
        }

        function backup() {
            return run(async () => {
                const blob = await api("admin/backup", { method:"POST", blob:true });
                const source = URL.createObjectURL(blob);
                const link = document.createElement("a");
                link.href = source;
                link.download = "qsock-" + timestamp + ".db";
                link.click();
                setTimeout(() => URL.revokeObjectURL(source), 1000);
            });
        }

        function spaceDeleted(id) {
            spaces.value = spaces.value.filter(space => space.id !== id);
            emit("space-deleted", id);
            void api("admin/audit").then(rows => { audit.value = rows; }).catch(failure => { error.value = failure.message; });
        }

        Vue.onMounted(reload);
        return { policy, audit, spaces, busy, error, status, dateLabel, save, backup, spaceDeleted };
    },
    template: `<div class="admin-panel">
        <form v-if="policy" class="form" @submit.prevent="save">
            <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="policy.allowRegistration">Разрешить регистрацию</label>
            <label class="field"><span>Максимальный размер файла, МБ</span>
                <input-shell icon="AttachFileOutlined"><input class="input" type="number" min="1" max="100" step="1" required
                    placeholder="25" v-model.number="policy.maxUploadMb"></input-shell>
            </label>
            <button type="submit" class="btn btn-primary" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button>
        </form>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <button type="button" class="btn" :disabled="busy || !policy" @click="backup"><material-icon name="DownloadOutlined" :size="18"></material-icon>Скачать базу SQLite</button>
        <slot name="extensions"></slot>
        <details v-if="spaces.length">
            <summary>Пространства</summary>
            <ul class="admin-spaces">
                <li v-for="space in spaces" :key="space.id"><b>{{ space.name }}</b>
                    <delete-space-button :space="space" compact @deleted="spaceDeleted"></delete-space-button></li>
            </ul>
        </details>
        <section>
            <h3>Журнал действий</h3>
            <ol v-if="audit.length" class="admin-audit">
                <li v-for="row in audit" :key="row.id"><b>{{row.action}}</b><time :datetime="row.atUtc">{{dateLabel(row.atUtc)}}</time>
                    <small v-if="row.target">{{row.target}}</small></li>
            </ol>
            <p v-else class="text-muted">Записей пока нет</p>
        </section>
    </div>`
};
