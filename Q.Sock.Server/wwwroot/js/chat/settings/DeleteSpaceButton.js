import { api } from "../chat-api.js";
import IconButton from "../../components/IconButton.js";

export default {
    components: { IconButton },
    props: { space: Object, compact: Boolean },
    emits: ["deleted"],
    setup(props, { emit }) {
        const confirm = Vue.ref(false);
        const busy = Vue.ref(false);
        const error = Vue.ref("");

        async function remove() {
            if (busy.value) return;
            const id = props.space.id;
            busy.value = true;
            error.value = "";
            try {
                await api("spaces/" + id, { method: "DELETE" });
                emit("deleted", id);
            } catch (failure) { error.value = failure.message; }
            finally { busy.value = false; }
        }

        return { confirm, busy, error, remove };
    },
    template: `<div class="delete-space-control">
        <template v-if="confirm">
            <p>Удалить «{{ space.name }}» вместе с каналами и сообщениями?</p>
            <div class="delete-space-actions">
                <button type="button" class="btn chat-danger" :disabled="busy" @click="remove">
                    <material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить навсегда
                </button>
                <icon-button icon="CloseOutlined" label="Отмена" :disabled="busy" @click="confirm = false; error = ''"></icon-button>
            </div>
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
        </template>
        <icon-button v-else-if="compact" icon="DeleteOutlineOutlined" :label="'Удалить ' + space.name" danger @click="confirm = true"></icon-button>
        <button v-else type="button" class="btn chat-danger" @click="confirm = true">
            <material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить пространство
        </button>
    </div>`
};
