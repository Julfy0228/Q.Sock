import Attachment from "./Attachment.js";
import PhotoAlbum from "./PhotoAlbum.js";
import Avatar from "../components/Avatar.js";
import MessageText from "./MessageText.js";
import { timeLabel } from "../chat-api.js";
export default {
    components: { Attachment, Avatar, MessageText, PhotoAlbum },
    props: { message: Object, grouped: Boolean, presence: Object, me: Object },
    emits: ["reply-target", "photo-jump"],
    setup(props) {
        const photos = Vue.computed(() => props.message.attachments.filter(file => file.kind === "image"));
        const otherFiles = Vue.computed(() => props.message.attachments.filter(file => file.kind !== "image"));
        return { timeLabel, photos, otherFiles };
    },
    template: `<div class="chat-message-avatar"><avatar v-if="!grouped" :id="message.senderId" :name="message.senderName"
                            :version="message.avatarVersion" :presence="presence[message.senderId]" :size="34"></avatar>
                            <time v-else class="chat-hover-time" :datetime="message.sentAtUtc" :title="new Date(message.sentAtUtc).toLocaleString()">{{ timeLabel(message.sentAtUtc) }}</time></div>
                        <div class="chat-message-body">
                            <header v-if="!grouped" class="chat-byline">
                                <b :style="{ color: message.senderRoleColor || undefined }">{{ message.senderName }}</b>
                                <time :datetime="message.sentAtUtc" :title="new Date(message.sentAtUtc).toLocaleString()">{{ timeLabel(message.sentAtUtc) }}</time>
                                <material-icon v-if="message.senderId === me.id && message.readCount" name="DoneAllOutlined"
                                    :size="16" title="Прочитано" aria-label="Прочитано"></material-icon>
                            </header>
                            <small v-if="message.forwardedFrom" class="chat-forwarded">Переслано от {{ message.forwardedFrom }}</small>
                            <div v-if="message.replyTo" class="chat-reply-preview">
                                <button v-if="message.replyTo.senderName" type="button" class="chat-reply-link"
                                    @click.stop="$emit('reply-target', message.replyTo.id)">
                                    <b>{{ message.replyTo.senderName }}</b><small>{{ message.replyTo.preview }}</small>
                                </button>
                                <small v-else>Сообщение удалено</small>
                            </div>
                            <message-text v-if="message.text" :text="message.text" :enlarge-emoji="!message.attachments.length"></message-text>
                            <small v-if="message.editedAtUtc" class="message-edited" :title="new Date(message.editedAtUtc).toLocaleString()">изменено</small>
                            
                            <div v-if="message.attachments.length" class="chat-attachments">
                                <photo-album v-if="photos.length" :photos="photos" :chat-id="message.chatId" @jump="$emit('photo-jump', $event)"></photo-album>
                                <attachment v-for="file in otherFiles" :key="file.id" :file="file"></attachment></div>
                        </div>`
};
