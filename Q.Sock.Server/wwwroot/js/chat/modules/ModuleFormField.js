import DateField from "../../components/DateField.js";
import IconButton from "../../components/IconButton.js";
import SelectField from "../../components/SelectField.js";
import TextField from "../../components/TextField.js";
import { list, moduleLink } from "./module-contract.js";

const icons = {
    text: "EditOutlined", time: "ScheduleOutlined", "datetime-local": "EventOutlined",
    email: "AlternateEmailOutlined", number: "NumbersOutlined", links: "LinkOutlined"
};

export default {
    components: { DateField, IconButton, SelectField, TextField },
    props: { field: Object, modelValue: [String, Boolean, Number, Array] },
    emits: ["update:modelValue"],
    setup(props, { emit }) {
        const draftLink = Vue.ref("");
        const options = Vue.computed(() => list(props.field.options).filter(
            option => typeof option?.value === "string" && typeof option?.label === "string"));

        function set(value) {
            emit("update:modelValue", props.field.kind === "number" && value !== "" ? Number(value) : value);
        }

        function toggle(value, selected) {
            set(selected ? [...list(props.modelValue), value] : list(props.modelValue).filter(item => item !== value));
        }

        const canAdd = Vue.computed(() => !!moduleLink(draftLink.value.trim()) && list(props.modelValue).length < 20);
        function addLink() {
            if (!canAdd.value) return;
            const value = moduleLink(draftLink.value.trim());
            if (!list(props.modelValue).includes(value)) set([...list(props.modelValue), value]);
            draftLink.value = "";
        }

        return { icons, options, draftLink, canAdd, set, toggle, addLink, list, moduleLink };
    },
    template: `
      <label v-if="field.kind === 'checkbox'" class="checkbox-row">
        <input type="checkbox" class="checkbox" :checked="!!modelValue" @change="set($event.target.checked)">
        {{ field.label }}
      </label>
      <date-field v-else-if="field.kind === 'date'" :label="field.label"
        :model-value="typeof modelValue === 'string' ? modelValue : ''" @update:model-value="set"></date-field>
      <select-field v-else-if="field.kind === 'select'" :label="field.label" :model-value="String(modelValue ?? '')"
        :required="field.required" @update:model-value="set">
        <option v-if="!options.some(option => !option.value)" value="">{{ field.placeholder || 'Выберите вариант' }}</option>
        <option v-for="option in options" :key="option.value" :value="option.value">{{ option.label }}</option>
      </select-field>
      <fieldset v-else-if="field.kind === 'multiselect'" class="module-options">
        <legend>{{ field.label }}</legend>
        <div class="call-recipient-list">
          <label v-for="option in options" :key="option.value" class="checkbox-row">
            <input type="checkbox" class="checkbox" :checked="list(modelValue).includes(option.value)"
              @change="toggle(option.value, $event.target.checked)">
            {{ option.label }}
          </label>
        </div>
      </fieldset>
      <div v-else-if="field.kind === 'links'" class="module-link-field">
        <div class="module-link-input">
          <text-field v-model="draftLink" :label="field.label" :icon="icons.links" inputmode="url"
            :placeholder="field.placeholder || 'https://…'" @keydown.enter.prevent="addLink"></text-field>
          <icon-button icon="AddOutlined" label="Добавить ссылку" :disabled="!canAdd" @click="addLink"></icon-button>
        </div>
        <div v-for="(value, index) in list(modelValue)" :key="index" class="module-link-item">
          <a v-if="moduleLink(value)" :href="moduleLink(value)" target="_blank" rel="noopener noreferrer">{{ value }}</a>
          <span v-else>{{ value }}</span>
          <icon-button icon="CloseOutlined" label="Убрать ссылку" @click="set(modelValue.filter((_, position) => position !== index))"></icon-button>
        </div>
      </div>
      <text-field v-else-if="field.kind !== 'timezone' && field.kind !== 'hidden'" :label="field.label" :type="field.kind"
        :model-value="String(modelValue ?? '')" :required="field.required" :icon="icons[field.kind]"
        :placeholder="field.placeholder || field.label" @update:model-value="set"></text-field>`
};
