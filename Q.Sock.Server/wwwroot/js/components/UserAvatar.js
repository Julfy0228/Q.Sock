import { useAvatarPalette } from "../services/avatar-palette.js";
import { presenceLabel } from "../services/date-labels.js";

const offsets = { user: 0, chat: 11, space: 23 };
const segmenter = new Intl.Segmenter("ru", { granularity: "grapheme" });

export async function avatarIndex(id) {
    const hex = id.replaceAll("-", "");
    if (/^[0-9a-f]{32}$/i.test(hex) && globalThis.crypto?.subtle) {
        const bytes = Uint8Array.from(hex.match(/../g), byte => parseInt(byte, 16));
        const digest = await crypto.subtle.digest("SHA-256", bytes);
        return new DataView(digest).getUint32(0);
    }

    let value = 0;
    for (const char of id) value = Math.imul(value, 31) + char.codePointAt(0);
    return value >>> 0;
}

export default {
    props: {
        id: { type: String, default: "" },
        name: { type: String, default: "" },
        src: String,
        size: { type: Number, default: 40 },
        kind: { type: String, default: "user", validator: value => Object.hasOwn(offsets, value) },
        showStatus: Boolean,
        presence: Object
    },
    setup(props) {
        const avatarColors = useAvatarPalette();
        const index = Vue.ref(0);
        const imageFailed = Vue.ref(false);
        Vue.watch(() => props.src, () => { imageFailed.value = false; });
        Vue.watch(() => props.id, async (id, _, onCleanup) => {
            let current = true;
            onCleanup(() => { current = false; });
            const value = await avatarIndex(id);
            if (current) index.value = value;
        }, { immediate: true });

        const color = Vue.computed(() => {
            const palette = avatarColors.value;
            return palette[(index.value + (offsets[props.kind] ?? 0)) % palette.length];
        });
        const initial = Vue.computed(() => segmenter.segment(props.name.trim()).containing(0)?.segment.toUpperCase() || "?");
        const status = Vue.computed(() => presenceLabel(props.presence));
        return { color, initial, imageFailed, status };
    },
    template: `
        <span class="user-avatar" :style="{ '--avatar-size': size + 'px', '--avatar-color': color }">
            <img v-if="src && !imageFailed" class="user-avatar-image" :src="src" alt="" @error="imageFailed = true">
            <span v-else class="user-avatar-initial" aria-hidden="true">{{ initial }}</span>
            <span v-if="showStatus && presence" class="user-avatar-status" :class="{ 'is-online': presence.isOnline }"
                  role="img" :aria-label="status" :title="status"></span>
        </span>
    `
};
