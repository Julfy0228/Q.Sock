import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";
import SelectField from "../components/SelectField.js";
import TextField from "../components/TextField.js";
import Avatar from "../chat/components/Avatar.js";

export default {
    components: { Avatar, IconButton, SelectField, TextField },
    setup() {
        const rows = Vue.ref([]), total = Vue.ref(0), offset = Vue.ref(0), search = Vue.ref("");
        const selected = Vue.ref(null), creating = Vue.ref(false), password = Vue.ref("");
        const busy = Vue.ref(false), error = Vue.ref(""), status = Vue.ref("");
        const editor = Vue.ref(null), confirmDelete = Vue.ref(false);
        const titleId = Vue.useId();
        const limit = 30;
        const draft = Vue.reactive({ userName:"", displayName:"", role:0, isSuspended:false });
        async function run(action) {
            if (busy.value) return;
            busy.value = true; error.value = ""; status.value = "";
            try { await action(); }
            catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }
        async function reload() {
            const page = await api("admin/users?" + new URLSearchParams({search:search.value.trim(), offset:offset.value, limit}));
            rows.value = page.items; total.value = page.total;
        }
        function find() { return run(async () => { offset.value = 0; await reload(); }); }
        function page(delta) { return run(async () => { offset.value = Math.max(0, offset.value + delta * limit); await reload(); }); }
        async function open(row) {
            selected.value = row; creating.value = !row; password.value = ""; error.value = status.value = "";
            Object.assign(draft, { userName:row?.userName ?? "", displayName:row?.displayName ?? "", role:row?.role ?? 0, isSuspended:row?.isSuspended ?? false });
            await Vue.nextTick();
            if (editor.value && !editor.value.open) editor.value.showModal();
        }
        function resetEditor() {
            selected.value = null;
            creating.value = false;
            confirmDelete.value = false;
            password.value = "";
        }
        function close() {
            editor.value?.close();
            resetEditor();
        }
        function saveProfile() {
            return run(async () => {
                const data = {userName:draft.userName, displayName:draft.displayName};
                if (creating.value) {
                    try { await api("admin/users", {method:"POST", data:{...data, password:password.value}}); }
                    finally { password.value = ""; }
                    close(); offset.value = 0;
                } else {
                    await api("admin/users/" + selected.value.id + "/profile", {method:"PUT", data});
                    selected.value = {...selected.value,...data};
                }
                await reload(); status.value = "Профиль сохранён.";
            });
        }
        function saveAccess() {
            if (!selected.value || !confirm("Изменить права доступа? При изменении роли или блокировке текущие сеансы пользователя будут завершены.")) return;
            return run(async () => {
                const data = {role:draft.role, isSuspended:draft.isSuspended};
                await api("admin/users/" + selected.value.id + "/access", {method:"PUT", data});
                selected.value = {...selected.value,...data}; await reload(); status.value = "Права сохранены.";
            });
        }
        function resetPassword() {
            if (!selected.value || !confirm("Установить новый пароль и завершить все сеансы пользователя?")) return;
            return run(async () => {
                try { await api("admin/users/" + selected.value.id + "/password", {method:"POST", data:{password:password.value}}); }
                finally { password.value = ""; }
                status.value = "Пароль изменён.";
            });
        }
        function revoke() {
            if (!selected.value || !confirm("Завершить все сеансы пользователя?")) return;
            return run(async () => {
                await api("admin/users/" + selected.value.id + "/sessions/revoke", {method:"POST"});
                status.value = "Сеансы завершены.";
            });
        }
        function deleteAccount() {
            if (!selected.value || !confirmDelete.value) return;
            return run(async () => {
                await api("admin/users/" + selected.value.id, {method:"DELETE"});
                close();
                await reload();
                if (!rows.value.length && offset.value > 0) {
                    offset.value = Math.max(0, Math.floor((total.value - 1) / limit) * limit);
                    await reload();
                }
                status.value = "Аккаунт удалён.";
            });
        }
        Vue.onMounted(() => run(reload));
        Vue.onUnmounted(() => { password.value = ""; });
        return { rows,total,offset,limit,search,selected,creating,password,draft,busy,error,status,editor,titleId,
            confirmDelete,find,page,open,close,resetEditor,saveProfile,saveAccess,resetPassword,revoke,deleteAccount };
    },
    template: `<section class="admin-section" aria-label="Пользователи">
        <p v-if="error && !selected && !creating" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status && !selected && !creating" class="feedback" data-kind="success" role="status">{{status}}</p>
        <form class="admin-search" @submit.prevent="find">
            <search-box><input class="input" type="search" v-model="search" maxlength="100" placeholder="Логин или имя" aria-label="Поиск пользователей"></search-box>
            <button class="btn" :disabled="busy"><material-icon name="SearchOutlined" :size="18"></material-icon>Найти</button>
            <button class="btn btn-primary" type="button" :disabled="busy" @click="open(null)"><material-icon name="PersonAddOutlined" :size="18"></material-icon>Создать аккаунт</button>
        </form>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Пользователь</th><th>Роль</th><th>Статус</th><th>Действия</th></tr></thead>
        <tbody><tr v-for="row in rows" :key="row.id"><td><div class="admin-user-cell"><avatar :id="row.id" :name="row.displayName" :version="row.avatarVersion" :size="30" decorative></avatar><span><strong>{{row.displayName}}</strong><small class="text-muted">{{'@' + row.userName}}</small></span></div></td>
        <td>{{row.role === 1 ? 'Администратор' : 'Пользователь'}}</td><td>{{row.isSuspended ? 'Заблокирован' : 'Активен'}}</td>
        <td><icon-button icon="EditOutlined" label="Изменить" :disabled="busy" @click="open(row)"></icon-button></td></tr></tbody></table>
        <p v-if="!rows.length && !busy" class="text-muted">Нет записей</p></div>
        <div class="admin-heading"><span class="text-muted">Всего: {{total}}</span><div class="admin-actions">
            <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy || offset === 0" @click="page(-1)"></icon-button>
            <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy || offset+limit >= total" @click="page(1)"></icon-button>
        </div></div>
        <dialog ref="editor" class="card chat-modal admin-editor admin-account-dialog" :aria-labelledby="titleId"
            @cancel="busy && $event.preventDefault()" @close="resetEditor">
          <template v-if="selected || creating">
            <header><h2 :id="titleId">{{creating ? 'Новый аккаунт' : selected.displayName}}</h2>
                <icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="close"></icon-button>
            </header>
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
            <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
            <form class="form" @submit.prevent="saveProfile">
                <text-field label="Логин" icon="PersonOutlineOutlined" placeholder="Введите логин" required maxlength="32" pattern="[a-zA-Z0-9]+" v-model.trim="draft.userName"></text-field>
                <text-field label="Имя" icon="BadgeOutlined" placeholder="Отображаемое имя" required maxlength="32" v-model.trim="draft.displayName"></text-field>
                <text-field v-if="creating" label="Пароль" icon="LockOutlined" placeholder="Введите пароль" type="password" required minlength="8" maxlength="1024" autocomplete="new-password" v-model="password"></text-field>
                <button class="btn btn-primary" :disabled="busy"><material-icon :name="creating ? 'PersonAddOutlined' : 'SaveOutlined'" :size="18"></material-icon>{{creating ? 'Создать' : 'Сохранить профиль'}}</button>
            </form>
            <template v-if="selected">
                <form class="form" @submit.prevent="saveAccess">
                    <select-field label="Роль" :model-value="String(draft.role)" @update:model-value="draft.role = Number($event)">
                        <option value="0">Пользователь</option><option value="1">Администратор</option>
                    </select-field>
                    <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="draft.isSuspended">Заблокировать аккаунт</label>
                    <button class="btn" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить права</button>
                </form>
                <form class="form" @submit.prevent="resetPassword">
                    <text-field label="Новый пароль" icon="LockOutlined" placeholder="Введите новый пароль" type="password" required minlength="8" maxlength="1024" autocomplete="new-password" v-model="password"></text-field>
                    <button class="btn" :disabled="busy"><material-icon name="LockResetOutlined" :size="18"></material-icon>Сбросить пароль</button>
                </form>
                <div v-if="confirmDelete" class="admin-account-actions">
                    <span>Удалить аккаунт @{{selected.userName}}? Личные чаты этого пользователя и их история будут удалены у обоих участников.</span>
                    <button class="btn chat-danger" type="button" :disabled="busy" @click="deleteAccount"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить</button>
                    <button class="btn" type="button" :disabled="busy" @click="confirmDelete = false"><material-icon name="CloseOutlined" :size="18"></material-icon>Отмена</button>
                </div>
                <div v-else class="admin-account-actions">
                    <button class="btn" type="button" :disabled="busy" @click="revoke"><material-icon name="LogoutOutlined" :size="18"></material-icon>Завершить все сеансы</button>
                    <button class="btn chat-danger" type="button" :disabled="busy" @click="confirmDelete = true"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить аккаунт</button>
                </div>
            </template>
          </template>
        </dialog>
    </section>`
};
