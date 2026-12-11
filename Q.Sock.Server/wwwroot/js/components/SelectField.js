export default {
    props: { modelValue: String, label: String, icon:String, required: Boolean, compact: Boolean },
    setup() { return { fieldId: Vue.useId() }; },
    emits: ["update:modelValue"],
    template: `<div class="field"><span v-if="!compact" :id="fieldId"><material-icon v-if="icon" :name="icon" :size="21" :aria-label="label"></material-icon><template v-else>{{label}}</template></span><span class="select-wrap"><select class="select"
        :aria-label="label" :aria-describedby="$slots.description ? fieldId + '-description' : undefined"
        :value="modelValue" :required="required" @change="$emit('update:modelValue', $event.target.value)"><slot></slot></select></span>
        <small v-if="$slots.description" :id="fieldId + '-description'" class="text-muted"><slot name="description"></slot></small></div>`
};
