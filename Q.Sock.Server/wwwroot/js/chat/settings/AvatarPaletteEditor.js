
import ColorPicker from "../../components/ColorPicker.js";

export default {
    components: { ColorPicker },
    props: { modelValue: Array, previewColors: Object },
    emits: ["update:modelValue"],
    setup(props, {emit}) {
        const dialog = Vue.ref(null);
        function update(index, color) {
            const colors = [...props.modelValue];
            colors[index] = color;
            emit("update:modelValue", colors);
        }
        return { dialog, update };
    },
    template: `<button class="btn" type="button" @click="dialog.showModal()">
        <material-icon name="AccountCircleOutlined" :size="18"></material-icon>Цвета аватаров
    </button>
    <teleport to="body"><dialog class="card avatar-palette-editor" ref="dialog" aria-label="Цвета аватаров" @click.self="dialog.close()">
        <div class="color-picker-head">
            <strong>Цвета аватаров</strong>
            <button type="button" class="color-picker-close" aria-label="Закрыть" @click="dialog.close()">
                <material-icon name="CloseOutlined" :size="20"></material-icon>
            </button>
        </div>
        <div class="avatar-palette-grid">
            <color-picker v-for="(color, index) in modelValue" :key="index" :model-value="color" :label="'Цвет ' + (index + 1)"
                :preview-colors="previewColors" color-key="avatar" @update:model-value="update(index, $event)"></color-picker>
        </div>
    </dialog></teleport>`
};

