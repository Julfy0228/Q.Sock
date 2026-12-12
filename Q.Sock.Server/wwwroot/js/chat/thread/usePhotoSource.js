import { api } from "../chat-api.js";

export function usePhotoSource(photo) {
    const source = Vue.ref("");
    const failed = Vue.ref(false);
    const sources = [() => photo.value?.id, () => photo.value?.src, () => photo.value?.contentType];
    Vue.watch(sources, async ([id, src, contentType], _, onCleanup) => {
        source.value = src || "";
        failed.value = false;
        if (!id || src) return;

        const controller = new AbortController();
        let url;
        onCleanup(() => {
            controller.abort();
            if (url) URL.revokeObjectURL(url);
        });
        try {
            const blob = await api("files/" + id, { blob: true, signal: controller.signal });
            if (controller.signal.aborted) return;
            url = URL.createObjectURL(blob.slice(0, blob.size, contentType || ""));
            source.value = url;
        } catch {
            if (!controller.signal.aborted) failed.value = true;
        }
    }, { immediate: true });
    return { source, failed };
}
