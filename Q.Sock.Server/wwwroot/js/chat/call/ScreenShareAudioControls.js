import IconButton from "../../components/IconButton.js";

export default {
    components: { IconButton },
    props: { media: { type: Object, required: true } },
    setup() {
        const open = Vue.ref(false);
        const root = Vue.ref(null);
        const trigger = Vue.ref(null);
        const menuId = Vue.useId();

        function outside(event) {
            if (!root.value?.contains(event.target)) open.value = false;
        }

        function focusOut(event) {
            if (event.relatedTarget && !root.value?.contains(event.relatedTarget)) open.value = false;
        }

        function close(event) {
            if (!open.value) return;
            event.stopPropagation();
            open.value = false;
            trigger.value?.focus();
        }

        Vue.onMounted(() => document.addEventListener("pointerdown", outside));
        Vue.onUnmounted(() => document.removeEventListener("pointerdown", outside));

        return { open, root, trigger, menuId, close, focusOut };
    },
    template: `<div class="call-share-audio" ref="root" @keydown.esc="close" @focusout="focusOut">
        <icon-button :icon="media.audioSettings.screenAudio ? 'VolumeUpOutlined' : 'VolumeOffOutlined'"
            label="Звук демонстрации" :active="media.audioSettings.screenAudio" :disabled="media.busy.has('screen')"
            :aria-pressed="media.audioSettings.screenAudio"
            @click="media.setScreenAudio(!media.audioSettings.screenAudio)"></icon-button>
        <button type="button" class="chat-icon-btn audio-device-arrow" ref="trigger"
            aria-label="Громкость демонстрации" :aria-expanded="open" :aria-controls="open ? menuId : undefined"
            @click="open = !open">
            <material-icon name="ExpandMoreOutlined" :size="16"></material-icon>
        </button>
        <div v-if="open" :id="menuId" class="chat-flyout call-share-volume-popover">
            <label>
                <span>Громкость звука для участников</span>
                <input type="range" min="0" max="100" :value="media.audioSettings.screenAudioVolume" :disabled="media.busy.has('screen')"
                    @input="media.setScreenAudioVolume($event.target.valueAsNumber)">
                <output>{{ media.audioSettings.screenAudioVolume }}%</output>
            </label>
        </div>
    </div>`
};
