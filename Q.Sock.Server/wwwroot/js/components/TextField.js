export default {
    inheritAttrs: false,
    props: { modelValue: String, icon: String, label: String },
    emits: ["update:modelValue"],
    template: `<label class="field"><span>{{ label }}</span><input-shell :icon="icon">
        <input class="input" v-bind="$attrs" :value="modelValue" @input="$emit('update:modelValue', $event.target.value)">
    </input-shell></label>`
};
