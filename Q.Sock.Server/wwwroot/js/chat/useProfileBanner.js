import { api } from "./chat-api.js";
import { useAvatarColor } from "./useAvatarColor.js";

export function useProfileBanner(getProfile, onError = () => {}) {
    const color = useAvatarColor(() => [getProfile()?.id, getProfile()?.avatarVersion]);
    const image = Vue.ref(null);
    Vue.watch(() => [getProfile()?.id, getProfile()?.bannerImageVersion], async ([id, version], _, cleanup) => {
        image.value = null;
        if (!id || !version) return;
        const controller = new AbortController();
        let url;
        cleanup(() => {
            controller.abort();
            if (url) URL.revokeObjectURL(url);
        });
        try {
            const blob = await api("avatars/banner/" + id + "/" + version, { blob: true, signal: controller.signal });
            if (controller.signal.aborted) return;
            url = URL.createObjectURL(blob);
            image.value = url;
        } catch (failure) {
            if (!controller.signal.aborted) onError(failure);
        }
    }, { immediate: true });

    return { color, image };
}
