import { api } from "../chat-api.js";
import Avatar from "../components/Avatar.js";

export default {
    components: { Avatar },
    props: { chat: Object, userId: String, camera: Boolean },
    emits: ["start"],
    setup(props, { emit }) {
        const members = Vue.ref([]);
        const chosen = Vue.ref([]);
        const loading = Vue.ref(false);
        const error = Vue.ref("");
        const all = Vue.computed(() => members.value.length > 0 && chosen.value.length === members.value.length);

        async function load() {
            if (loading.value) return;
            loading.value = true;
            error.value = "";
            try {
                members.value = (await api("chats/" + props.chat.id + "/members"))
                    .filter(member => member.userId !== props.userId && member.canConnect)
                    .sort((a, b) => (a.displayName || a.userName).localeCompare(b.displayName || b.userName, "ru"));
                toggleAll(true);
            } catch (failure) { error.value = failure.message; }
            finally { loading.value = false; }
        }

        function toggleAll(value) {
            chosen.value = value ? members.value.map(member => member.userId) : [];
        }

        function start() {
            if (!loading.value && !error.value) emit("start", { ringAll: false, ringUserIds: [...chosen.value] });
        }

        Vue.onMounted(load);
        return { members, chosen, loading, error, all, toggleAll, start, load };
    },
    template: `<form class="form" @submit.prevent="start">
        <p v-if="loading" class="text-muted" role="status">Загружаем участников…</p>
        <template v-else-if="error">
            <p class="feedback" data-kind="error" role="alert">{{ error }}</p>
            <button type="button" class="btn" @click="load"><material-icon name="RefreshOutlined" :size="18"></material-icon>Повторить</button>
        </template>
        <template v-else>
            <label v-if="members.length" class="checkbox-row">
                <input type="checkbox" class="checkbox" :checked="all" :indeterminate.prop="!all && chosen.length > 0"
                    @change="toggleAll($event.target.checked)">Все участники
            </label>
            <div v-if="members.length" class="call-recipient-list">
                <label v-for="person in members" :key="person.userId" class="checkbox-row">
                    <avatar decorative :id="person.userId" :name="person.displayName || person.userName"
                        :version="person.avatarVersion" :size="30"></avatar>
                    <span class="call-recipient-name"><b>{{ person.displayName || person.userName }}</b>
                        <small class="text-muted">@{{ person.userName }}</small></span>
                    <input type="checkbox" class="checkbox" :value="person.userId" v-model="chosen">
                </label>
            </div>
            <p v-else class="text-muted">Других доступных участников нет.</p>
            <button type="submit" class="btn btn-primary">
                <material-icon :name="camera ? 'VideocamOutlined' : 'CallOutlined'" :size="18"></material-icon>
                {{ chosen.length ? 'Позвонить' : 'Войти без вызова' }}
            </button>
        </template>
    </form>`
};
