
import { downloadTheme, makeQr, qrReader } from "../../services/theme-transfer.js";

export default {
    props: { name: String, colors: Object, avatars: Array, ready: Boolean },
    emits: ["imported"],
    setup(props, {emit}) {
        const dialog = Vue.ref(null), fileInput = Vue.ref(null), video = Vue.ref(null);
        const mode = Vue.ref(""), qr = Vue.ref(""), error = Vue.ref(""), busy = Vue.ref(false);
        const scanning = Vue.ref(false);
        let stream, timer, revision = 0;

        const json = (spacing = 0) => JSON.stringify({
            version: 1, name: props.name.trim() || "Q.Sock", colors:{...props.colors}, avatarColors:[...props.avatars]
        },null,spacing);
        async function open(nextMode) {
            mode.value = nextMode;
            error.value = ""; qr.value = "";
            dialog.value.showModal();
            if (nextMode !== "share") return;
            const request = ++revision;
            try {
                const image = await makeQr(json());
                if (request === revision) qr.value = image;
            } catch (failure) {
                if (request === revision) error.value = failure.message;
            }
        }
        function stop() {
            revision++;
            clearInterval(timer);
            stream?.getTracks().forEach(track => track.stop());
            stream = null;
            scanning.value = busy.value = false;
        }
        function importText(text) {
            if (text.length > 64*1024) throw new Error("Слишком большой файл темы.");
            let data;
            try { data = JSON.parse(text); }
            catch { throw new Error("В файле нет корректной темы Q.Sock."); }
            const theme = window.qsockThemes.validateTheme(data);
            if (!theme) throw new Error("В теме есть некорректные цвета или отсутствует название.");
            const id = window.qsockThemes.storePalette(theme.name,theme.palette,"");
            emit("imported",id);
            stop();
            dialog.value.close();
        }
        async function importFile(event) {
            const file = event.target.files[0];
            event.target.value = "";
            if (!file) return;
            stop();
            const request = revision;
            busy.value = true; error.value = "";
            try {
                if (file.type === "application/json" || file.name.toLowerCase().endsWith(".json")) {
                    if (file.size > 64*1024) throw new Error("Слишком большой файл темы.");
                    const contents = await file.text();
                    if (request === revision) importText(contents);
                    return;
                }
                if (file.size > 16*1024*1024) throw new Error("Слишком большое изображение.");
                const decode = await qrReader(2400);
                const image = await createImageBitmap(file);
                try {
                    const value = decode(image,image.width,image.height);
                    if (!value) throw new Error("QR-код на изображении не найден.");
                    if (request === revision) importText(value);
                } finally { image.close(); }
            } catch (failure) {
                if (request === revision) error.value = failure.message;
            } finally { if (request === revision) busy.value = false; }
        }
        async function startCamera() {
            const request = ++revision;
            busy.value = true; error.value = "";
            try {
                if (!navigator.mediaDevices?.getUserMedia) throw new Error("Камера доступна только при защищённом подключении.");
                const decode = await qrReader();
                const media = await navigator.mediaDevices.getUserMedia({video:{facingMode:{ideal:"environment"}},audio:false});
                if (request !== revision) { media.getTracks().forEach(track => track.stop()); return; }
                stream = media; scanning.value = true;
                await Vue.nextTick();
                if (request !== revision) return;
                video.value.srcObject = stream;
                await video.value.play();
                if (request !== revision) return;
                timer = setInterval(() => {
                    const node = video.value;
                    if (!node || node.readyState < 2) return;
                    try {
                        const value = decode(node,node.videoWidth,node.videoHeight);
                        if (value) importText(value);
                    } catch (failure) { stop(); error.value = failure.message; }
                },250);
            } catch (failure) {
                if (request === revision) {
                    stop();
                    error.value = failure.name === "NotAllowedError" ? "Разрешите доступ к камере в браузере." : failure.message;
                }
            } finally { if (request === revision) busy.value = false; }
        }
        function downloadJson() {
            const url = URL.createObjectURL(new Blob([json(2)],{type:"application/json"}));
            downloadTheme(url,props.name,".json");
            setTimeout(() => URL.revokeObjectURL(url),2000);
        }
        Vue.onUnmounted(stop);
        return { dialog, fileInput, video, mode, qr, error, busy, scanning, open, stop, importFile, startCamera, downloadJson, downloadTheme };
    },
    template: `<div class="theme-transfer-actions">
        <button class="btn" type="button" :disabled="!ready" @click="open('share')">
            <material-icon name="ShareOutlined" :size="18"></material-icon>Поделиться
        </button>
        <button class="btn" type="button" @click="open('import')">
            <material-icon name="DownloadOutlined" :size="18"></material-icon>Импортировать
        </button>
        <teleport to="body"><dialog class="card theme-transfer-dialog" ref="dialog" :aria-label="mode === 'share' ? 'Поделиться темой' : 'Импорт темы'"
            @click.self="dialog.close()" @close="stop">
            <div class="color-picker-head">
                <strong>{{mode === 'share' ? 'Поделиться темой' : 'Импорт темы'}}</strong>
                <button type="button" class="color-picker-close" aria-label="Закрыть" @click="dialog.close()">
                    <material-icon name="CloseOutlined" :size="20"></material-icon>
                </button>
            </div>
            <template v-if="mode === 'share'">
                <img v-if="qr" class="theme-qr" :src="qr" alt="QR-код темы">
                <div class="theme-transfer-actions">
                    <button class="btn" type="button" @click="downloadJson"><material-icon name="DownloadOutlined" :size="18"></material-icon>Скачать JSON</button>
                    <button class="btn" type="button" :disabled="!qr" @click="downloadTheme(qr, name, '.png')"><material-icon name="QrCodeOutlined" :size="18"></material-icon>Скачать QR</button>
                </div>
            </template>
            <template v-else>
                <video v-if="scanning" ref="video" class="theme-camera" autoplay muted playsinline></video>
                <input ref="fileInput" type="file" accept=".json,application/json,image/png,image/jpeg,image/webp,image/bmp,image/gif" hidden @change="importFile">
                <div class="theme-transfer-actions">
                    <button class="btn" type="button" :disabled="busy" @click="fileInput.click()"><material-icon name="AttachFileOutlined" :size="18"></material-icon>Открыть JSON или QR</button>
                    <button v-if="!scanning" class="btn" type="button" :disabled="busy" @click="startCamera"><material-icon name="QrCodeScannerOutlined" :size="18"></material-icon>Сканировать камерой</button>
                    <button v-else class="btn" type="button" @click="stop"><material-icon name="VideocamOffOutlined" :size="18"></material-icon>Выключить камеру</button>
                </div>
            </template>
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        </dialog></teleport>
    </div>`
};

