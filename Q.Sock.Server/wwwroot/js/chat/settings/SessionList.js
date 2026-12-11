import { api } from "../chat-api.js";
import IconButton from "../../components/IconButton.js";
export default {
    components: { IconButton },
    setup() {
        const rows = Vue.ref([]), error = Vue.ref(""), pending = Vue.ref(""), busy = Vue.ref(false);
        async function refresh() {
            try { rows.value = await api("sessions"); } catch (e) { error.value = e.message; }
        }
        async function revoke(id) {
            if (pending.value !== id) { pending.value = id; return; }
            busy.value = true;
            try { await api("sessions/" + id, {method:"DELETE"}); await refresh(); pending.value = ""; }
            catch (e) { error.value = e.message; } finally { busy.value = false; }
        }
        Vue.onMounted(refresh);
        return { rows, error, pending, busy, revoke };
    },
    template: `<section class="sessions"><div v-for="row in rows" :key="row.id" class="chat-person">
        <material-icon :name="row.deviceName === 'Веб-браузер' ? 'LanguageOutlined' : 'DevicesOutlined'" :size="22"></material-icon>
        <span><b>{{ row.deviceName }}</b><small>{{ row.isCurrent ? 'Это устройство' : new Date(row.lastActivityAtUtc).toLocaleString('ru-RU') }}</small></span>
        <icon-button v-if="!row.isCurrent" danger :disabled="busy" :icon="pending===row.id?'CheckOutlined':'LogoutOutlined'"
          :label="pending===row.id?'Подтвердить выход':'Завершить сеанс'" @click="revoke(row.id)"></icon-button></div>
        <button v-if="rows.some(row=>!row.isCurrent)" class="btn chat-danger" :disabled="busy" @click="revoke('others')">
        <material-icon name="LogoutOutlined" :size="18"></material-icon>{{ pending==='others' ? 'Подтвердить выход' : 'Выйти на остальных устройствах' }}</button>
        <p v-if="error" class="feedback" data-kind="error">{{error}}</p></section>`
};
