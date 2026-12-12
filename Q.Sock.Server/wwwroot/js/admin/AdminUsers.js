import { api } from "../chat/chat-api.js";

export default {
    setup() {
        const rows = Vue.ref([]), total = Vue.ref(0), offset = Vue.ref(0), search = Vue.ref("");
        const selected = Vue.ref(null), creating = Vue.ref(false), password = Vue.ref("");
        const busy = Vue.ref(false), error = Vue.ref(""), status = Vue.ref("");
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
        function open(row) {
            selected.value = row; creating.value = !row; password.value = ""; error.value = status.value = "";
            Object.assign(draft, { userName:row?.userName ?? "", displayName:row?.displayName ?? "", role:row?.role ?? 0, isSuspended:row?.isSuspended ?? false });
        }
        function close() { selected.value = null; creating.value = false; password.value = ""; }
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
        Vue.onMounted(() => run(reload));
        Vue.onUnmounted(() => { password.value = ""; });
        return { rows,total,offset,limit,search,selected,creating,password,draft,busy,error,status,find,page,open,close,saveProfile,saveAccess,resetPassword,revoke };
    },
    template: `<section class="admin-section" aria-label="Пользователи">
        <div class="admin-heading"><h2>Пользователи</h2><button class="btn btn-primary" :disabled="busy" @click="open(null)">Создать аккаунт</button></div>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <form class="admin-search" @submit.prevent="find"><input class="input" v-model="search" maxlength="100" placeholder="Логин или имя" aria-label="Поиск пользователей"><button class="btn" :disabled="busy">Найти</button></form>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Пользователь</th><th>Роль</th><th>Статус</th><th></th></tr></thead>
        <tbody><tr v-for="row in rows" :key="row.id"><td><strong>{{row.displayName}}</strong><small class="text-muted">{{'@' + row.userName}}</small></td>
        <td>{{row.role === 1 ? 'Администратор' : 'Пользователь'}}</td><td>{{row.isSuspended ? 'Заблокирован' : 'Активен'}}</td>
        <td><button class="btn" :disabled="busy" @click="open(row)">Изменить</button></td></tr></tbody></table>
        <p v-if="!rows.length && !busy" class="text-muted">Нет записей</p></div>
        <div class="admin-heading"><span class="text-muted">Всего: {{total}}</span><div class="admin-actions"><button class="btn" :disabled="busy || offset === 0" @click="page(-1)">Назад</button><button class="btn" :disabled="busy || offset+limit >= total" @click="page(1)">Далее</button></div></div>
        <div v-if="selected || creating" class="admin-editor">
            <div class="admin-heading"><h3>{{creating ? 'Новый аккаунт' : selected.displayName}}</h3><button class="btn" :disabled="busy" @click="close">Закрыть</button></div>
            <form class="form" @submit.prevent="saveProfile">
                <label class="field">Логин<input class="input" required maxlength="256" pattern="[a-zA-Z0-9]+" v-model.trim="draft.userName"></label>
                <label class="field">Имя<input class="input" required maxlength="32" v-model.trim="draft.displayName"></label>
                <label v-if="creating" class="field">Пароль<input class="input" type="password" required minlength="8" maxlength="1024" autocomplete="new-password" v-model="password"></label>
                <button class="btn btn-primary" :disabled="busy">{{creating ? 'Создать' : 'Сохранить профиль'}}</button>
            </form>
            <template v-if="selected">
                <form class="form" @submit.prevent="saveAccess"><label class="field">Роль<select class="select" v-model.number="draft.role"><option :value="0">Пользователь</option><option :value="1">Администратор</option></select></label>
                    <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="draft.isSuspended">Заблокировать аккаунт</label>
                    <button class="btn" :disabled="busy">Сохранить права</button></form>
                <form class="form" @submit.prevent="resetPassword"><label class="field">Новый пароль<input class="input" type="password" required minlength="8" maxlength="1024" autocomplete="new-password" v-model="password"></label><button class="btn" :disabled="busy">Сбросить пароль</button></form>
                <button class="btn" :disabled="busy" @click="revoke">Завершить все сеансы</button>
            </template>
        </div>
    </section>`
};
