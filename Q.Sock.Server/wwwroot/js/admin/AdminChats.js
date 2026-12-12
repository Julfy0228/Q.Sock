import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";

export default {
    components: { IconButton },
    setup() {
        const rows = Vue.ref([]), total = Vue.ref(0), offset = Vue.ref(0), search = Vue.ref("");
        const busy = Vue.ref(false), error = Vue.ref(""), dialog = Vue.ref(null), target = Vue.ref(null);
        const titleId = Vue.useId();
        const limit = 30;

        async function run(action) {
            if (busy.value) return;
            busy.value = true;
            error.value = "";
            try { await action(); }
            catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        async function reload() {
            const page = await api("admin/chats?" + new URLSearchParams({ search: search.value.trim(), offset: offset.value, limit }));
            rows.value = page.items;
            total.value = page.total;
        }

        function page(delta) { return run(async () => { offset.value = Math.max(0, offset.value + delta * limit); await reload(); }); }
        function find() { return run(async () => { offset.value = 0; await reload(); }); }
        function confirmDelete(chat) {
            target.value = chat;
            error.value = "";
            dialog.value.showModal();
        }
        function remove() {
            return run(async () => {
                await api("admin/chats/" + target.value.id, { method: "DELETE" });
                dialog.value.close();
                if (rows.value.length === 1 && offset.value) offset.value -= limit;
                await reload();
            });
        }
        Vue.onMounted(() => run(reload));
        return { rows, total, offset, search, busy, error, dialog, target, titleId, limit, page, find, confirmDelete, remove };
    },
    template: `<section class="admin-section" aria-label="Чаты">
        <form class="admin-search" @submit.prevent="find">
            <input-shell icon="SearchOutlined"><input class="input" v-model="search" maxlength="100"
                placeholder="Название или @логин" aria-label="Поиск чатов"></input-shell>
            <button class="btn" :disabled="busy"><material-icon name="SearchOutlined" :size="18"></material-icon>Найти</button>
        </form>
        <p v-if="error && !target" class="feedback" data-kind="error" role="alert">{{ error }}</p>
        <div class="admin-table-scroll"><table class="admin-table">
            <thead><tr><th>Название</th><th>Тип</th><th>Участники</th><th></th></tr></thead>
            <tbody><tr v-for="chat in rows" :key="chat.id">
                <td>{{ chat.name }}</td><td>{{ chat.type === 'direct' ? 'Личный' : 'Групповой' }}</td><td>{{ chat.members }}</td>
                <td><icon-button icon="DeleteOutlineOutlined" label="Удалить чат" danger :disabled="busy" @click="confirmDelete(chat)"></icon-button></td>
            </tr></tbody>
        </table><p v-if="!rows.length && !busy" class="text-muted">Чатов нет</p></div>
        <div class="admin-heading"><span class="text-muted">Всего: {{ total }}</span><div class="admin-actions">
            <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy || !offset" @click="page(-1)"></icon-button>
            <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy || offset + limit >= total" @click="page(1)"></icon-button>
        </div></div>
        <dialog ref="dialog" class="card chat-modal admin-editor admin-account-dialog" :aria-labelledby="titleId"
            @close="target = null" @cancel="busy && $event.preventDefault()">
            <header><h2 :id="titleId">Удалить чат</h2><icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="dialog.close()"></icon-button></header>
            <p>Чат «{{ target?.name }}» и его история будут удалены у всех участников.</p>
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
            <button type="button" class="btn chat-danger" :disabled="busy" @click="remove"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить чат</button>
        </dialog>
    </section>`
};
