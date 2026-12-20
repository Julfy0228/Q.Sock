import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";

const gb = 1e9;
const format = new Intl.NumberFormat("ru-RU", { maximumFractionDigits: 2 });
const empty = () => ({
    id: null, name: "", priority: 1, limit: "", bucket: "", endpoint: "",
    region: "us-east-1", prefix: "qsock", accessKey: "", secretKey: ""
});

export default {
    components: { IconButton },
    props: { summary: Object, busy: Boolean },
    emits: ["changed", "loaded"],
    setup(props, { emit, expose }) {
        const data = Vue.ref(null), editor = Vue.ref(), form = Vue.ref(empty());
        const pending = Vue.ref(false), error = Vue.ref(""), feedback = Vue.ref("");
        const cards = Vue.computed(() => {
            if (!data.value) return [];
            const { diskTotalBytes: total, diskFreeBytes: free } = props.summary ?? {};
            return [{ id: "local", name: "Локальный диск", priority: data.value.localPriority,
                limitBytes: total, usedBytes: total != null && free != null ? total - free : null },
                ...data.value.stores].map(row => ({
                    ...row, percent: row.usedBytes != null && row.limitBytes
                        ? Math.round(row.usedBytes / row.limitBytes * 100) : null
                }));
        });
        async function reload() {
            error.value = "";
            try {
                data.value = await api("admin/storage/stores");
                emit("loaded", data.value);
            } catch (e) { error.value = e.message; }
        }
        expose({ reload });
        function edit(row) {
            feedback.value = "";
            const model = empty();
            if (row) {
                for (const k of Object.keys(model)) if (k in row) model[k] = row[k];
                if (row.id !== "local" && row.limitBytes) model.limit = row.limitBytes / gb;
            }
            form.value = model;
            editor.value.showModal();
        }
        async function save(check) {
            if (pending.value) return;
            feedback.value = ""; pending.value = true;
            try {
                const { limit, ...payload } = form.value;
                payload.limitBytes = limit === "" ? null : Math.round(Number(limit) * gb);
                await api("admin/storage/stores?check=" + check, { method: "POST", data: payload });
                if (check) feedback.value = "Список объектов доступен.";
                else { editor.value.close(); emit("changed"); }
            } catch (e) { feedback.value = e.message; }
            finally { pending.value = false; }
        }
        async function remove(row) {
            if (!confirm("Отключить «" + row.name + "»? Файлы в бакете останутся.")) return;
            pending.value = true;
            error.value = "";
            try {
                await api("admin/storage/stores/" + row.id + "?confirm=true", { method: "DELETE" });
                emit("changed");
            } catch (e) { error.value = e.message; }
            finally { pending.value = false; }
        }
        function amount(n) { return n > 0 && n < 1e7 ? "< 0,01 ГБ" : format.format(n / gb) + " ГБ"; }
        return { cards, editor, form, edit, save, remove, pending, feedback, error, amount, empty };
    },
    template: `
    <section class="admin-section">
        <div class="admin-heading"><h3>Хранилища</h3>
            <button type="button" class="btn" :disabled="busy || pending" @click="edit()">
                <material-icon name="AddOutlined" :size="18"></material-icon>Добавить хранилище
            </button>
        </div>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
        <div class="store-grid">
            <article v-for="row in cards" :key="row.id" class="store-card">
                <header><strong>{{ row.name }}</strong>
                    <icon-button icon="EditOutlined" :label="'Изменить ' + row.name" :disabled="busy || pending" @click="edit(row)"></icon-button>
                    <icon-button v-if="row.id !== 'local'" icon="DeleteOutlineOutlined" danger :label="'Удалить ' + row.name" :disabled="busy || pending" @click="remove(row)"></icon-button>
                </header>
                <div class="store-gauge" :class="{full:row.usedBytes != null && row.limitBytes && row.usedBytes >= row.limitBytes}">
                    <svg viewBox="0 0 120 102" aria-hidden="true">
                        <path d="M 28 94 A 48 48 0 1 1 92 94" pathLength="100" />
                        <path v-if="row.percent > 0" d="M 28 94 A 48 48 0 1 1 92 94" pathLength="100"
                            :stroke-dasharray="Math.min(row.percent,100)+' 100'" />
                    </svg>
                    <strong>{{ row.percent == null ? '—' : row.percent + '%' }}</strong>
                </div>
                <span v-if="row.usedBytes == null" class="text-muted">Объём недоступен</span>
                <span v-else>{{ amount(row.usedBytes) }} / {{ row.limitBytes ? amount(row.limitBytes) : 'без лимита' }}</span>
                <small class="text-muted">{{ row.id === 'local' ? 'Диск сервера' : 'S3' }} · {{ row.priority ? 'Приоритет ' + row.priority : 'Только чтение' }}</small>
            </article>
        </div>
        <p v-if="cards.length && cards.every(row => !row.priority)" class="feedback" data-kind="error">Запись отключена во всех хранилищах.</p>
        <dialog ref="editor" class="card chat-modal admin-editor admin-account-dialog store-dialog"
            aria-labelledby="store-title" @cancel="pending && $event.preventDefault()" @close="form = empty()">
            <header><h2 id="store-title">{{ form.id ? 'Изменить хранилище' : 'Добавить хранилище S3' }}</h2>
                <icon-button icon="CloseOutlined" label="Закрыть" :disabled="pending" @click="editor.close()"></icon-button>
            </header>
            <form class="form" autocomplete="off" @submit.prevent="save(false)">
                <label v-if="form.id !== 'local'">Название<input class="input" v-model.trim="form.name" required maxlength="80" placeholder="Например, Музыка"></label>
                <label>Приоритет · {{ form.priority }}
                    <input type="range" min="0" max="5" step="1" v-model.number="form.priority">
                </label>
                <small class="text-muted">0 отключает новые записи. При весах 2 и 1 файлы распределяются в отношении 2 к 1.</small>
                <template v-if="form.id !== 'local'">
                    <label>Лимит, ГБ<input class="input" type="number" step="any" min="0.000000001" max="9007199" v-model.number="form.limit" placeholder="Без лимита"></label>
                    <small class="text-muted">Учитываются объекты в выбранном префиксе бакета.</small>
                    <label v-for="(label,k) in {bucket:'Бакет',endpoint:'HTTPS-адрес',region:'Регион',prefix:'Префикс'}" :key="k">{{label}}
                        <input class="input" :readonly="!!form.id" v-model.trim="form[k]" :required="k==='bucket'||k==='region'" :placeholder="k==='endpoint'?'Для AWS можно оставить пустым':''">
                    </label>
                    <small v-if="form.id" class="text-muted">Для смены адреса добавьте хранилище. Оставьте ключи пустыми, чтобы сохранить прежние.</small>
                    <label v-for="(label,k) in {accessKey:'Ключ доступа',secretKey:'Секретный ключ'}" :key="k">{{label}}
                        <input class="input" type="password" autocomplete="new-password" v-model.trim="form[k]" :required="!form.id">
                    </label>
                </template>
                <p v-if="feedback" role="status">{{feedback}}</p>
                <div class="admin-actions">
                    <button v-if="form.id !== 'local'" type="button" class="btn" :disabled="pending" @click="save(true)">
                        <material-icon name="CheckOutlined" :size="18"></material-icon>Проверить</button>
                    <button class="btn" :disabled="pending"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button>
                </div>
            </form>
        </dialog>
    </section>`
};
