export default {
    props: { icon: String },
    template: `<span class="ui-input-wrap"><material-icon class="input-icon" :name="icon" :size="20" aria-hidden="true"></material-icon><slot></slot></span>`
};
