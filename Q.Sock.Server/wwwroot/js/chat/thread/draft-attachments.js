import { attach, operationId } from "../chat-api.js";

export const attachmentLimit = 10;

const imageTypes = {
    avif: "image/avif", gif: "image/gif", jpeg: "image/jpeg", jpg: "image/jpeg",
    png: "image/png", webp: "image/webp",
};
const supportedImageTypes = new Set(Object.values(imageTypes));
const maxPhotoDimension = 2048;
const jpegQuality = 0.84;

function classify(file, requested) {
    if (requested === "voice" || requested === "file") return requested;
    const extension = file.name.split(".").pop().toLowerCase();
    const generic = !file.type || file.type === "application/octet-stream";
    if (supportedImageTypes.has(file.type) || (generic && Object.hasOwn(imageTypes, extension))) return "image";
    if (["video/mp4","video/webm"].includes(file.type)) return "video";
    if (file.type === "audio/mpeg" || (generic && extension === "mp3")) return "music";
    return "file";
}

function typedFile(file, kind) {
    if (file.type && file.type !== "application/octet-stream") return file;
    const extension = file.name.split(".").pop().toLowerCase();
    const type = kind === "image" ? imageTypes[extension] : kind === "music" ? "audio/mpeg" : null;
    return type ? new File([file], file.name, { type, lastModified: file.lastModified }) : file;
}

async function jpegPhoto(file) {
    const image = await createImageBitmap(file);
    try {
        const scale = Math.min(1, maxPhotoDimension / Math.max(image.width, image.height));
        const canvas = document.createElement("canvas");
        canvas.width = Math.max(1, Math.round(image.width * scale));
        canvas.height = Math.max(1, Math.round(image.height * scale));
        const context = canvas.getContext("2d", { alpha: false });
        if (!context) throw new Error("Не удалось подготовить холст.");
        context.fillStyle = "#fff";
        context.fillRect(0, 0, canvas.width, canvas.height);
        context.drawImage(image, 0, 0, canvas.width, canvas.height);
        const encoded = await new Promise(resolve => canvas.toBlob(resolve, "image/jpeg", jpegQuality));
        if (!encoded || encoded.type !== "image/jpeg") throw new Error("Не удалось сохранить JPEG.");
        if (file.type === "image/jpeg" && scale === 1 && encoded.size >= file.size) return file;
        const name = file.name.replace(/\.[^.]+$/, "") || "photo";
        return new File([encoded], name + ".jpg", { type: encoded.type, lastModified: file.lastModified });
    } finally { image.close(); }
}

// GIF and WebP may contain animation; canvas JPEG conversion retains only one frame.
export function shouldCompressPhoto(kind, type, original) {
    return kind === "image" && !original && !["image/gif","image/webp","image/avif"].includes(type.toLowerCase());
}

export async function uploadDraftAttachment(entry, chatId, original) {
    const compress = shouldCompressPhoto(entry.kind,entry.file.type,original);
    const version = compress ? "jpeg" : "original";
    if (entry.uploaded[version]) return entry.uploaded[version];
    let file = entry.file;
    if (compress) {
        try { file = entry.jpeg ??= await jpegPhoto(file); }
        catch { throw new Error("Не удалось сжать «" + file.name + "». Можно отправить фото без сжатия."); }
    }
    return entry.uploaded[version] = await attach(file, chatId, entry.kind);
}

export function useDraftAttachments() {
    const queued = Vue.ref([]);
    const sendOriginal = Vue.ref(false);
    const draftPhotoId = Vue.ref(null);
    const draftPhotos = Vue.computed(() => queued.value.filter(entry => entry.kind === "image")
        .map(entry => ({ id: entry.id, src: entry.previewUrl, name: entry.file.name })));

    function enqueue(files, requested) {
        const entries = Array.from(files, source => {
            const kind = classify(source, requested);
            const file = typedFile(source, kind);
            return {
                id: operationId(), kind, file, uploaded: {},
                previewUrl: kind === "image" ? URL.createObjectURL(file) : null,
            };
        });
        queued.value = [...queued.value, ...entries].sort((a, b) => Number(b.kind === "image") - Number(a.kind === "image"));
    }

    function removeQueued(ids) {
        const removed = new Set(ids);
        queued.value = queued.value.filter(entry => {
            if (!removed.has(entry.id)) return true;
            if (entry.previewUrl) URL.revokeObjectURL(entry.previewUrl);
            return false;
        });
    }

    function clearQueued() {
        for (const entry of queued.value) {
            if (entry.previewUrl) URL.revokeObjectURL(entry.previewUrl);
        }
        queued.value = [];
        sendOriginal.value = false;
        draftPhotoId.value = null;
    }

    Vue.onUnmounted(clearQueued);
    return { queued, sendOriginal, draftPhotoId, draftPhotos, enqueue, removeQueued, clearQueued };
}
