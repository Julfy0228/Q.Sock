import { api } from "../chat-api.js";
import IconButton from "../../components/IconButton.js";
import MediaViewer from "../media/MediaViewer.js";
import VoicePlayer from "./VoicePlayer.js";
import AttachmentFrame from "./AttachmentFrame.js";

export default {
    components: { IconButton, MediaViewer, VoicePlayer, AttachmentFrame },
    props: { file: Object },
    setup(props) {
        const url = Vue.ref(null);
        const failed = Vue.ref(false);
        const playbackFailed = Vue.ref(false);
        const voiceBlob = Vue.shallowRef(null);
        let pendingLoad;
        let disposed = false;
        function report(stage, details) {
            console.warn("[Q.Sock] Attachment failure", {
                stage, attachmentId: props.file.id, kind: props.file.kind,
                declaredType: props.file.contentType, expectedBytes: props.file.size,
                ...details
            });
        }
        async function fetchAttachment() {
            const blob = await api("files/" + props.file.id, { blob: true });
            if (!blob.size || (props.file.size > 0 && props.file.size !== blob.size)) {
                const error = new Error("Unexpected attachment size");
                error.receivedBytes = blob.size;
                error.receivedType = blob.type;
                throw error;
            }
            const extensions = { webm: "audio/webm", ogg: "audio/ogg", opus: "audio/ogg", m4a: "audio/mp4", mp3: "audio/mpeg" };
            const ext = props.file.name.split(".").pop().toLowerCase();
            const declared = props.file.contentType?.split(";", 1)[0].trim().toLowerCase();
            const type = props.file.kind === "voice" || props.file.kind === "music"
                ? (declared?.startsWith("audio/") ? declared : extensions[ext] || declared || "")
                : declared || "";
            const media = blob.slice(0, blob.size, type);
            if (disposed) return null;
            url.value = URL.createObjectURL(media);
            if (props.file.kind === "voice") voiceBlob.value = media;
            failed.value = false;
            return url.value;
        }
        function load() {
            if (url.value) return Promise.resolve(url.value);
            pendingLoad ??= fetchAttachment().catch(error => {
                if (!disposed) {
                    failed.value = true;
                    report("fetch", {
                        status: error.status, errorName: error.name,
                        receivedBytes: error.receivedBytes, receivedType: error.receivedType
                    });
                }
                return null;
            }).finally(() => { pendingLoad = null; });
            return pendingLoad;
        }
        function mediaFailure(details) {
            report("media", { blobType: voiceBlob.value?.type, blobBytes: voiceBlob.value?.size, ...details });
            if (details.terminal) playbackFailed.value = true;
        }
        Vue.onMounted(() => { if (props.file.kind !== "file") void load(); });
        Vue.onUnmounted(() => { disposed = true; if (url.value) URL.revokeObjectURL(url.value); });
        async function download() {
            const source = await load();
            if (disposed || !source) return;
            const link = document.createElement("a");
            link.href = source;
            link.download = props.file.name;
            link.click();
        }
        function size(bytes) {
            const format = new Intl.NumberFormat("ru", { maximumFractionDigits: 1 });
            return bytes < 1024 ? bytes + " Б" : bytes < 1048576 ? format.format(bytes / 1024) + " КБ" : format.format(bytes / 1048576) + " МБ";
        }
        const injected=Vue.inject("mediaLibrary",null);
        const music=Vue.computed(()=>injected?.mediaEntries.value.find(e=>e.regions?.["attachment.audio"]?.action==="collection.add"));
        function addMusic(){
            const lib=injected.library;
            if (!lib.state.entry) lib.state.entry=music.value;
            lib.edit("upload",{title:props.file.name.replace(/\.(mp3|m4a|webm|ogg|opus|aac|wav|flac)$/i,""),artist:"Неизвестный исполнитель",url:url.value});
        }
        return { music, addMusic, url, failed, playbackFailed, voiceBlob, download, mediaFailure, size };
    },
    template: `<attachment-frame class="chat-media-file" :class="{ 'media-video': file.kind==='video' && !failed, 'chat-media-music': file.kind === 'music' && !failed }">
        <voice-player v-if="file.kind === 'voice' && !failed && !playbackFailed" :src="url" :blob="voiceBlob" @failed="mediaFailure"></voice-player>
        <media-viewer v-else-if="file.kind==='video' && !failed" kind="video" :src="url || undefined" :title="file.name"></media-viewer>
        <template v-else>
            <material-icon class="chat-file-glyph" :name="file.kind === 'music' && !failed ? 'MusicNoteOutlined' : 'InsertDriveFileOutlined'" :size="23"></material-icon>
            <div class="chat-file-content">
                <span :title="file.name">{{ file.name }}</span>
                <media-viewer kind="audio" v-if="file.kind === 'music' && !failed && !playbackFailed" :src="url || undefined" controls preload="metadata"
                    :aria-label="file.name" @error="mediaFailure({ source: 'music', code: $event.target.error?.code, terminal: true })"></media-viewer>
                <small v-else-if="failed" class="chat-danger" role="status">Файл недоступен</small>
                <small v-else-if="playbackFailed" class="chat-danger" role="status">Не удалось воспроизвести аудио</small>
                <small v-else>{{ size(file.size) }}</small>
            </div>
        </template>
        <template #actions><icon-button v-if="file.kind==='music' && music && url" :icon="music.regions['attachment.audio'].icon" :label="music.regions['attachment.audio'].label" @click="addMusic"></icon-button><icon-button icon="DownloadOutlined" label="Скачать" @click="download"></icon-button></template>
    </attachment-frame>`
};
