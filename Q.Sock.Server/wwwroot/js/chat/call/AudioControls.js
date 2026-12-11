import IconButton from "../../components/IconButton.js";

const kinds = [
    { type: "audioinput", name: "Микрофон", label: "Устройство ввода", control: "mic" },
    { type: "audiooutput", name: "Звук", label: "Устройство вывода", control: "deaf" }
];

export default {
    components: { IconButton },
    props: { media: { type: Object, required: true } },
    setup(props) {
        const open = Vue.ref(null);
        const waiting = Vue.ref(false);
        const controlGroup = Vue.ref(null);

        function setOpen(kind) {
            open.value = open.value === kind ? null : kind;
            if (open.value) void props.media.discoverDevices();
        }

        function blur(event) {
            if (open.value && !controlGroup.value.contains(event.relatedTarget)) open.value = null;
        }

        function close() {
            if (!open.value) return;
            controlGroup.value.querySelector(".audio-device-arrow[aria-expanded=true]")?.focus();
            open.value = null;
        }

        async function select(kind, id) {
            if (waiting.value) return;
            waiting.value = true;
            try {
                if (await props.media.chooseDevice(kind, id)) close();
            } finally { waiting.value = false; }
        }

        return { kinds, open, waiting, setOpen, blur, close, select, controlGroup };
    },
    template: `<div class="audio-controls" ref="controlGroup" @focusout="blur" @keydown.esc.stop="close">
        <div v-for="kind in kinds" :key="kind.type" class="audio-control">
            <icon-button :icon="kind.control === 'mic' ? (media.mic ? 'MicOutlined' : 'MicOffOutlined') : (media.deaf ? 'HeadsetOffOutlined' : 'HeadsetOutlined')"
                :label="kind.control === 'mic' && media.microphoneLocked ? 'Микрофон отключён модератором' :
                    kind.control === 'deaf' && media.soundLocked ? 'Звук отключён модератором' : kind.name"
                :danger="kind.control === 'mic' ? media.microphoneLocked : media.soundLocked"
                :disabled="media.busy.has('audio') || (kind.control === 'mic' ? media.microphoneLocked : media.soundLocked)"
                :aria-pressed="kind.control === 'mic' ? media.mic : media.deaf"
                @click="media.toggle(kind.control)"></icon-button>
            <button type="button" class="chat-icon-btn audio-device-arrow" :aria-label="kind.label" :title="kind.label"
                aria-haspopup="true" :aria-expanded="open === kind.type" @click="setOpen(kind.type)">
                <material-icon :name="open === kind.type ? 'ExpandLessOutlined' : 'ExpandMoreOutlined'" :size="16"></material-icon>
            </button>
            <div v-if="open === kind.type" class="chat-flyout audio-device-list" role="group" :aria-label="kind.label">
                <template v-if="kind.type !== 'audiooutput' || media.canChooseOutput">
                    <button class="chat-list-row" type="button" :aria-pressed="media.audioSettings[kind.type] === 'default'"
                        :disabled="waiting" @click="select(kind.type, 'default')">По умолчанию</button>
                    <button v-for="(device,index) in media.devices[kind.type]" :key="device.deviceId" class="chat-list-row" type="button"
                        :aria-pressed="media.audioSettings[kind.type] === device.deviceId" :disabled="waiting" @click="select(kind.type, device.deviceId)">
                        {{ device.label || kind.label + ' ' + (index + 1) }}
                    </button>
                    <button v-if="kind.type === 'audioinput' && !media.devices.audioinput.some(device => device.label)"
                        type="button" class="chat-list-row" @click="media.discoverDevices(true)">Показать микрофоны</button>
                    <div v-if="kind.type === 'audioinput' && media.processingOptions.length" class="microphone-processing">
                        <label v-for="[key, title] in media.processingOptions" :key="key" class="checkbox-row">
                            <input class="checkbox" type="checkbox" :checked="media.audioSettings[key]" :disabled="media.busy.has('audio')"
                                @change="$event.target.checked = media.audioSettings[key]; media.setMicrophoneProcessing(key, !media.audioSettings[key])">
                            {{ title }}
                        </label>
                    </div>
                </template>
                <span v-else class="text-muted">Браузер использует системное устройство вывода.</span>
            </div>
        </div>
    </div>`
};
