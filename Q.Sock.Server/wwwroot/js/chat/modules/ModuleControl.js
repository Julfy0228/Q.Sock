import IconButton from "../../components/IconButton.js";

export default {
    components: { IconButton },
    props: { ui: Object, target: String, icon: String, label: String, active: Boolean, disabled: Boolean },
    emits: ["activate", "open"],
    computed: {
        control() { return this.ui.control(this.target, { title: this.label, icon: this.icon }); }
    },
    template: `<icon-button v-if="control.visible" :icon="control.icon" :label="control.title"
      :active="!control.replacement && active" :disabled="disabled"
      @click="control.replacement ? $emit('open', control.replacement) : $emit('activate')"></icon-button>`
};
