export default {
    props: { icon: String, label: String, danger: Boolean, disabled: Boolean, active: Boolean },
    template: `<button class="chat-icon-btn" :class="{ 'chat-danger': danger, 'chat-active': active }"
        :aria-label="label" :title="label" :disabled="disabled" type="button">
        <material-icon :name="icon" :size="21" aria-hidden="true"></material-icon></button>`
};
