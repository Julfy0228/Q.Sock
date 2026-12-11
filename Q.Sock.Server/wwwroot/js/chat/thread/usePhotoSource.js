import { api } from "../chat-api.js";

export function usePhotoSource(photo) {
    const source = Vue.ref("");
    const failed = Vue.ref(false);
    Vue.watch(photo, async (item, _, onCleanup) => {
        source.value = item?.src || "";
        failed.value = false;
        if (!item || item.src) return;

        const controller = new AbortController();
        let url;
        onCleanup(() => {
            controller.abort();
            if (url) URL.revokeObjectURL(url);
        });
        try {
            const blob = await api("files/" + item.id, { blob: true, signal: controller.signal });
            if (controller.signal.aborted) return;
            url = URL.createObjectURL(blob.slice(0, blob.size, item.contentType || ""));
            source.value = url;
        } catch {
            if (!controller.signal.aborted) failed.value = true;
        }
    }, { immediate: true });
    return { source, failed };
}
