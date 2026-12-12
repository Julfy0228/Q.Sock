import Avatar from "../components/Avatar.js";
import IconButton from "../../components/IconButton.js";
import { api } from "../chat-api.js";
import { useProfileBanner } from "../useProfileBanner.js";

export default {
    components: { Avatar, IconButton },
    props: { call: Object, chat: Object, media: Object },
    emits: ["accept", "decline"],
    setup(props) {
        const dialog = Vue.ref(null);
        const organizer = Vue.shallowRef(null);
        const camera = Vue.ref(false);
        const caller = Vue.computed(() => organizer.value || {
            id: props.call.organizerId,
            displayName: props.call.organizerName || props.chat?.name || props.call.title,
            avatarVersion: props.call.organizerAvatarVersion || (props.chat?.type === "direct" ? props.chat.avatarVersion : null),
        });
        const { color, image } = useProfileBanner(() => caller.value);
        const banner = Vue.computed(() => ({
            "--banner": caller.value.bannerColor || color.value,
            "--banner-image": image.value ? "url(" + image.value + ")" : "none",
        }));

        Vue.onMounted(() => dialog.value.showModal());
        Vue.watch(() => props.call.organizerId, async (id, _, cleanup) => {
            organizer.value = null;
            if (!id) return;
            const controller = new AbortController();
            cleanup(() => controller.abort());
            try {
                const profile = await api("users/" + id + "/profile", { signal: controller.signal });
                if (!controller.signal.aborted) organizer.value = profile;
            } catch {
                // The call remains answerable while the caller profile is unavailable.
            }
        }, { immediate: true });

        return { dialog, caller, banner, camera };
    },
    template: `<dialog ref="dialog" class="chat-modal card chat-incoming incoming-call-dialog" aria-label="Входящий звонок"
        @cancel.prevent="$emit('decline')">
        <div class="incoming-call-cover" :style="banner">
            <icon-button icon="CloseOutlined" label="Закрыть" class="incoming-call-close" @click="$emit('decline')"></icon-button>
        </div>
        <div class="incoming-call-body">
            <avatar :id="caller.id" :name="caller.displayName" :version="caller.avatarVersion" :size="72" decorative></avatar>
            <h2>{{ caller.displayName }}</h2>
            <p>{{ chat && chat.type !== 'direct' ? 'Звонок в «' + chat.name + '»' : 'Входящий звонок' }}</p>
        </div>
        <div class="incoming-call-actions">
            <icon-button :icon="camera ? 'VideocamOutlined' : 'VideocamOffOutlined'" label="Камера"
                :aria-pressed="camera" :active="camera" @click="camera = !camera"></icon-button>
            <icon-button icon="CallEndOutlined" label="Отклонить звонок" class="incoming-decline"
                @click="$emit('decline')"></icon-button>
            <icon-button icon="CallOutlined" label="Принять звонок" class="incoming-accept" :disabled="!chat || media.connecting"
                @click="$emit('accept', camera)"></icon-button>
            <icon-button :icon="media.mic ? 'MicOutlined' : 'MicOffOutlined'" label="Микрофон"
                :aria-pressed="media.mic" :active="media.mic" @click="media.toggle('mic')"></icon-button>
        </div>
    </dialog>`
};
