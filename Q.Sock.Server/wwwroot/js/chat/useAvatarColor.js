import { avatarIndex } from "../components/UserAvatar.js";
import { useAvatarPalette } from "../services/avatar-palette.js";
import { avatarUrl } from "./chat-api.js";

async function averageColor(url) {
    const image = new Image();
    image.src = url;
    await image.decode();
    const canvas = document.createElement("canvas");
    canvas.width = canvas.height = 12;
    const context = canvas.getContext("2d");
    context.drawImage(image, 0, 0, 12, 12);
    const pixels = context.getImageData(0, 0, 12, 12).data;
    const channels = [0, 0, 0];
    let weight = 0;
    for (let offset = 0; offset < pixels.length; offset += 4) {
        const opacity = pixels[offset + 3] / 255;
        weight += opacity;
        for (let channel = 0; channel < channels.length; channel++)
            channels[channel] += pixels[offset + channel] * opacity;
    }
    if (!weight) return null;
    return "#" + channels.map(value => Math.round(value / weight).toString(16).padStart(2, "0")).join("");
}

export function useAvatarColor(getter) {
    const palette = useAvatarPalette();
    const index = Vue.ref(0);
    const imageColor = Vue.ref(null);
    Vue.watch(getter, async ([id, version], _, onCleanup) => {
        let cancelled = false;
        onCleanup(() => { cancelled = true; });
        imageColor.value = null;
        if (!id) return;
        const hash = await avatarIndex(id);
        if (cancelled) return;
        index.value = hash;
        if (!version) return;
        try {
            const url = await avatarUrl(id, version, "user");
            const color = url ? await averageColor(url) : null;
            if (!cancelled) imageColor.value = color;
        } catch { /* The active palette provides the fallback color. */ }
    }, { immediate: true });
    return Vue.computed(() => imageColor.value || palette.value[index.value % palette.value.length]);
}

