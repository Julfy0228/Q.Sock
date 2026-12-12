
import { loadTheme } from "../../services/resources.js";

const themeIds = ["light", "dark", "midnight"];

export default {
    props: { modelValue: Array },
    emits: ["update:modelValue"],
    setup(props, {emit}) {
        const dialog = Vue.ref(null);
        const presets = Vue.ref([]);
        const error = Vue.ref("");
        const selected = Vue.computed(() => presets.value.find(preset =>
            preset.avatarColors.every((color, index) => color.toLowerCase() === props.modelValue[index]?.toLowerCase()))?.name);

        async function open() {
            dialog.value.showModal();
            if (presets.value.length === themeIds.length) return;
            const choices = await Promise.all(themeIds.map(loadTheme));
            presets.value = choices.filter(Boolean);
            error.value = choices.every(Boolean) ? "" : "Не удалось загрузить все палитры.";
        }

        function pick(preset) {
            emit("update:modelValue", [...preset.avatarColors]);
            dialog.value.close();
        }

        return { dialog, error, open, pick, presets, selected };
    },
    template: `<button class="btn" type="button" @click="open">
        <material-icon name="AccountCircleOutlined" :size="18"></material-icon>Палитра аватаров
    </button>
    <teleport to="body"><dialog class="card avatar-palette-editor" ref="dialog" aria-label="Палитра аватаров" @click.self="dialog.close()">
        <div class="color-picker-head">
            <strong>Палитра аватаров</strong>
            <button type="button" class="color-picker-close" aria-label="Закрыть" @click="dialog.close()">
                <material-icon name="CloseOutlined" :size="20"></material-icon>
            </button>
        </div>
        <button v-for="preset in presets" :key="preset.name" class="btn avatar-palette-preset" type="button"
            :aria-pressed="selected === preset.name" @click="pick(preset)">
            {{ preset.name }}
            <span class="avatar-palette-grid" aria-hidden="true">
                <i v-for="(color, index) in preset.avatarColors" :key="index" :style="{ backgroundColor: color }"></i>
            </span>
        </button>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
    </dialog></teleport>`
};

