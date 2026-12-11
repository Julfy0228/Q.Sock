import { api } from "../chat-api.js";
import IconButton from "../../components/IconButton.js";
import VoicePlayer from "./VoicePlayer.js";

export default {
    components: { IconButton, VoicePlayer },
    props: { file: Object },
    setup(props) {
        const url = Vue.ref(null);
        const failed = Vue.ref(false);
        const voiceBlob = Vue.shallowRef(null);
        async function load() {
            if (url.value) return url.value;
            const blob = await api("files/" + props.file.id, { blob: true });
            const extensions = { webm: "audio/webm", ogg: "audio/ogg", opus: "audio/ogg", m4a: "audio/mp4", mp3: "audio/mpeg" };
            const ext = props.file.name.split(".").pop().toLowerCase();
            const declared = props.file.contentType;
            const type = declared && declared !== "application/octet-stream" ? declared : extensions[ext] || "";
            const media = blob.slice(0, blob.size, type);
            if (props.file.kind === "voice") voiceBlob.value = media;
            url.value = URL.createObjectURL(media);
            return url.value;
        }
        let disposed = false;
        Vue.onMounted(() => {
            if (props.file.kind !== "file") void load().then(value => {
                if (disposed) URL.revokeObjectURL(value);
            }).catch(() => { failed.value = true; });
        });
        Vue.onUnmounted(() => { disposed = true; if (url.value) URL.revokeObjectURL(url.value); });
        async function download() {
            try {
                const link = document.createElement("a");
                link.href = await load();
                link.download = props.file.name;
                link.click();
            } catch { failed.value = true; }
        }
        function size(bytes) {
            const format = new Intl.NumberFormat("ru", { maximumFractionDigits: 1 });
            return bytes < 1024 ? bytes + " Б" : bytes < 1048576 ? format.format(bytes / 1024) + " КБ" : format.format(bytes / 1048576) + " МБ";
        }
        return { url, failed, voiceBlob, download, size };
    },
    template: `<div v-if="file.kind === 'voice' && !failed" class="chat-media-file">
            <voice-player :src="url" :blob="voiceBlob" @failed="failed = true"></voice-player>
            <icon-button icon="DownloadOutlined" label="Скачать" @click="download"></icon-button>
        </div>
        <div v-else-if="file.kind === 'music' && !failed" class="chat-media-file chat-media-music">
            <material-icon name="MusicNoteOutlined" :size="23"></material-icon>
            <div class="chat-file-content"><span :title="file.name">{{ file.name }}</span>
                <audio :src="url || undefined" controls preload="metadata" :aria-label="file.name" @error="failed = true"></audio></div>
            <icon-button icon="DownloadOutlined" label="Скачать" @click="download"></icon-button>
        </div>
        <div v-else class="chat-media-file"><icon-button class="chat-file-download" icon="DownloadOutlined" label="Скачать" @click="download"></icon-button>
            <div class="chat-file-content">
                <span :title="file.name">{{ file.name }}</span>
                <small v-if="failed" class="chat-danger" role="status">Файл недоступен</small>
                <small v-else>{{ size(file.size) }}</small>
            </div>
        </div>`
};
