import { avatarUrl } from "../chat-api.js";

export default {
    props: { id: String, name: String, version: String, kind: { type: String, default: "user" }, size: Number, presence: Object, decorative: Boolean },
    setup(props) {
        const src = Vue.ref(null);
        Vue.watch(() => [props.id, props.version, props.kind], async ([id, version, kind], _, cleanup) => {
            let current = true;
            cleanup(() => { current = false; });
            src.value = null;
            const url = await avatarUrl(id, version, kind);
            if (current) src.value = url;
        }, { immediate: true });
        const open = Vue.inject("openProfile", null);
        function activate(event) { if (!props.decorative && props.kind === "user" && open) { event.stopPropagation(); open(props.id); } }
        return { src, activate };
    },
    template: `<user-avatar :id="id" :name="name" :src="src" :kind="kind" :size="size"
        :role="kind === 'user' && !decorative ? 'button' : undefined" :tabindex="kind === 'user' && !decorative ? 0 : undefined"
        :aria-label="kind === 'user' && !decorative ? 'Профиль ' + name : undefined"
        @click="activate" @keydown.enter.self.prevent="activate" @keydown.space.self.prevent="activate" :show-status="!!presence" :presence="presence"></user-avatar>`
};
