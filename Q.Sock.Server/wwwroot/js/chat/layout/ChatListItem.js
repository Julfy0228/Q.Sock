import ChatAvatar from "../components/ChatAvatar.js";
import { shortDate } from "../chat-api.js";

export default {
    components: { ChatAvatar },
    props: { chat: Object, presence: Object, active: Boolean },
    setup() { return { shortDate }; },
    template: `<button type="button" class="chat-list-row chat-conversation-row" :aria-current="active ? 'page' : null">
        <chat-avatar :chat="chat" :size="40" :presence="presence"></chat-avatar>
        <b class="chat-conversation-name">{{ chat.icon ? chat.icon + ' ' : '' }}{{ chat.name }}</b>
        <time>{{ shortDate(chat.lastMessageAt) }}</time>
        <small class="chat-conversation-preview" :class="{ 'preview-kind': chat.isMediaPreview }">{{ chat.lastMessagePreview || chat.description }}</small>
        <small v-if="chat.unreadCount" class="chat-count" :aria-label="'Непрочитанных: ' + chat.unreadCount">{{ chat.unreadCount > 99 ? '99+' : chat.unreadCount }}</small>
    </button>`
};
