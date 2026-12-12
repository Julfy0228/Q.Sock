export default {
    template: `<div class="chat-attachment-frame">
        <slot></slot>
        <div v-if="$slots.actions" class="chat-attachment-actions"><slot name="actions"></slot></div>
    </div>`
};
