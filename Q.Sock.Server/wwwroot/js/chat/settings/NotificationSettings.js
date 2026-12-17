import { api } from "../chat-api.js";
import SelectField from "../../components/SelectField.js";

const storagePrefix = "qsock.notification-rules.";

function rulesFor(userId) {
    try {
        const rules = JSON.parse(localStorage.getItem(storagePrefix + userId));
        return rules && typeof rules === "object" && !Array.isArray(rules) ? rules : {};
    }
    catch { return {}; }
}

export function messageNotification(userId, spaceId, chatId, mention) {
    const rules = rulesFor(userId);
    const mode = rules["chat/" + chatId] ?? rules["space/" + spaceId] ?? "all";
    return mode === "all" || mode === "mentions" && Boolean(mention) || mode === "direct" && mention === "direct";
}

export default {
    components: { SelectField },
    props: { userId: String, space: Object, chat: Object, spaceChats: Array },
    emits: ["left"],
    setup(props, { emit }) {
        const mode = Vue.ref("");
        const confirmLeave = Vue.ref(false);
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        const scope = Vue.computed(() => props.chat ? "chat/" + props.chat.id : "space/" + props.space.id);
        Vue.watch(scope, value => { mode.value = rulesFor(props.userId)[value] ?? ""; }, { immediate: true });

        function persist(value, resetSpace = false) {
            const rules = rulesFor(props.userId);
            try {
                error.value = "";
                if (value) rules[scope.value] = value;
                else delete rules[scope.value];
                if (resetSpace) for (const chat of props.spaceChats) delete rules["chat/" + chat.id];
                localStorage.setItem(storagePrefix + props.userId, JSON.stringify(rules));
                mode.value = value;
            } catch { error.value = "Браузер не сохранил настройки уведомлений."; }
        }

        async function leave() {
            if (busy.value) return;
            const spaceId = props.space.id;
            busy.value = true;
            error.value = "";
            try {
                await api(`spaces/${spaceId}/members/${props.userId}`, { method: "DELETE" });
                emit("left", spaceId);
            } catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        return { mode, persist, confirmLeave, busy, error, leave };
    },
    template: `<div class="form">
        <select-field :label="chat?.name || space.name" :model-value="mode" @update:model-value="persist($event)">
            <option value="">{{ chat && space ? 'Как в пространстве' : 'По умолчанию' }}</option>
            <option value="all">Все сообщения</option>
            <option value="mentions">Все упоминания</option>
            <option value="direct">Только прямые упоминания</option>
            <option value="none">Без звука</option>
        </select-field>
        <button v-if="!chat" type="button" class="btn" @click="persist('', true)">
            <material-icon name="RestartAltOutlined" :size="18"></material-icon>Сбросить настройки пространства и каналов
        </button>
        <template v-if="!chat && space.ownerId !== userId">
            <button v-if="!confirmLeave" type="button" class="btn chat-danger" @click="confirmLeave = true">
                <material-icon name="LogoutOutlined" :size="18"></material-icon>Покинуть пространство
            </button>
            <template v-else>
                <p>Покинуть «{{ space.name }}»?</p>
                <button type="button" class="btn chat-danger" :disabled="busy" @click="leave">
                    <material-icon name="LogoutOutlined" :size="18"></material-icon>Выйти из пространства
                </button>
                <button type="button" class="btn" :disabled="busy" @click="confirmLeave = false">
                    <material-icon name="CloseOutlined" :size="18"></material-icon>Отмена
                </button>
            </template>
        </template>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
    </div>`
};
