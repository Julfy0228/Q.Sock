import ChatAvatar from "../components/ChatAvatar.js";
import { shortDate } from "../chat-api.js";

export default {
    components: { ChatAvatar },
    props: { chat: Object, presence: Object, active: Boolean },
    emits: ["click", "delete"],
    setup(props, { emit }) {
        const anchor = Vue.ref(null), menu = Vue.ref(null), position = Vue.ref(null);
        const canDelete = Vue.computed(() => props.chat.type === "direct" || props.chat.type === "group" && props.chat.canManage);
        function close(restore = false) {
            position.value = null;
            if (restore) anchor.value?.focus({ preventScroll: true });
        }
        function outside(event) { if (!menu.value?.contains(event.target)) close(); }
        async function open(event) {
            if (!canDelete.value) return;
            event.preventDefault();
            const rect = anchor.value.getBoundingClientRect();
            position.value = { x: event.clientX || rect.left + 12, y: event.clientY || rect.bottom };
            await Vue.nextTick();
            if (!menu.value) return;
            position.value = {
                x: Math.max(4, Math.min(position.value.x, innerWidth - menu.value.offsetWidth - 4)),
                y: Math.max(4, Math.min(position.value.y, innerHeight - menu.value.offsetHeight - 4))
            };
            menu.value.querySelector("button")?.focus({ preventScroll: true });
        }
        Vue.watch(() => !!position.value, (opened, _, cleanup) => {
            if (!opened) return;
            document.addEventListener("pointerdown", outside);
            window.addEventListener("resize", onResize);
            cleanup(() => {
                document.removeEventListener("pointerdown", outside);
                window.removeEventListener("resize", onResize);
            });
        });
        function onResize() { close(); }
        function remove() { close(true); emit("delete", props.chat); }
        return { shortDate, anchor, menu, position, open, close, remove };
    },
    template: `<button ref="anchor" type="button" class="chat-list-row chat-conversation-row" :aria-current="active ? 'page' : null"
        @click="$emit('click')" @contextmenu="open">
        <chat-avatar :chat="chat" :size="40" :presence="presence" decorative></chat-avatar>
        <b class="chat-conversation-name">{{ chat.icon ? chat.icon + ' ' : '' }}{{ chat.name }}</b>
        <time>{{ shortDate(chat.lastMessageAt) }}</time>
        <small class="chat-conversation-preview" :class="{ 'preview-kind': chat.isMediaPreview }">{{ chat.lastMessagePreview || chat.description }}</small>
        <small v-if="chat.unreadCount" class="chat-count" :aria-label="'Непрочитанных: ' + chat.unreadCount">{{ Math.min(999, chat.unreadCount) }}</small>
    </button>
    <teleport to="body"><div v-if="position" ref="menu" class="chat-row-menu" role="menu" aria-label="Действия чата"
        :style="{ left: position.x + 'px', top: position.y + 'px' }" @keydown.esc.stop.prevent="close(true)">
        <button type="button" role="menuitem" class="btn" @click="remove"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить чат</button>
    </div></teleport>`
};
