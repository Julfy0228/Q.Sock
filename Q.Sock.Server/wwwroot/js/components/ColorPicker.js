const hexPattern = /^#[\da-f]{6}$/i;

function toHsv(color) {
    const [red, green, blue] = color.slice(1).match(/../g).map(channel => parseInt(channel, 16) / 255);
    const value = Math.max(red, green, blue);
    const delta = value - Math.min(red, green, blue);
    if (!delta) return { hue: 0, saturation: 0, value };
    let sector;
    if (value === red) sector = (green - blue) / delta;
    else if (value === green) sector = (blue - red) / delta + 2;
    else sector = (red - green) / delta + 4;
    return { hue: (60 * sector + 360) % 360, saturation: delta / value, value };
}

function toHex(hue, saturation, value) {
    const channel = offset => {
        const sector = (offset + hue / 60) % 6;
        const level = value * (1 - saturation * Math.max(0, Math.min(sector, 4 - sector, 1)));
        return Math.round(level * 255).toString(16).padStart(2, "0");
    };
    return "#" + channel(5) + channel(3) + channel(1);
}

const clamp = number => Math.max(0, Math.min(number, 1));

export default {
    props: { modelValue: String, fallback: String, label: String, previewColors: Object, colorKey: String },
    emits: ["update:modelValue"],
    setup(props, { emit }) {
        const current = Vue.computed(() => [props.modelValue, props.fallback].find(color => hexPattern.test(color ?? "")) ?? "#000000");
        const dialog = Vue.ref(null);
        const picker = Vue.reactive({ hue: 0, saturation: 0, value: 0 });
        const hex = Vue.ref(current.value);
        const valid = Vue.computed(() => hexPattern.test(hex.value));
        const titleId = Vue.useId();
        const sample = Vue.computed(() => {
            const colors = props.previewColors || { background: "var(--panel)", text: "var(--text)" };
            const selected = valid.value ? hex.value : current.value;
            const key = props.colorKey;
            const palette = key ? { ...colors, [key]: selected } : colors;
            const back = { panel: palette.panel, surface: palette.surface, avatar: selected, "logo-bg": palette["logo-bg"], "logo-mark": palette["logo-bg"] };
            const fore = { muted: palette.muted, error: palette.error, warning: palette.warning, success: palette.success,
                "status-online": palette["status-online"], "status-offline": palette["status-offline"], avatar: "#FFFFFF",
                "logo-bg": palette["logo-mark"], "logo-mark": palette["logo-mark"] };
            return {
                "--preview-bg": key ? back[key] || palette.background : selected,
                "--preview-text": key ? fore[key] || palette.text : (toHsv(selected).value > 0.6 ? "#151515" : "#FFFFFF"),
                "--preview-accent": palette.accent ?? "var(--accent)",
                "--preview-on-accent": palette["on-accent"] ?? "var(--on-accent)"
            };
        });
        const sliders = Vue.computed(() => ({
            "--saturation-low": toHex(picker.hue,0,picker.value),
            "--saturation-high": toHex(picker.hue,1,picker.value),
            "--value-high": toHex(picker.hue,picker.saturation,1)
        }));
        function show() {
            setHex(current.value);
            dialog.value.showModal();
        }
        function setHex(color) {
            hex.value = color;
            if (hexPattern.test(color)) Object.assign(picker, toHsv(color));
        }
        function setColor(saturation, value) {
            picker.saturation = clamp(saturation);
            picker.value = clamp(value);
            hex.value = toHex(picker.hue, picker.saturation, picker.value);
        }
        function setHue(event) {
            picker.hue = Number(event.target.value);
            setColor(picker.saturation, picker.value);
        }
        function drag(event) {
            const node = event.currentTarget;
            if (event.type === "pointerdown") {
                if (event.button !== 0) return;
                node.setPointerCapture(event.pointerId);
            } else if (!node.hasPointerCapture(event.pointerId)) return;
            const rect = node.getBoundingClientRect();
            setColor((event.clientX - rect.left) / rect.width, 1 - (event.clientY - rect.top) / rect.height);
        }
        function save() {
            if (!valid.value) return;
            emit("update:modelValue", hex.value.toLowerCase());
            dialog.value.close();
        }
        return { current, dialog, picker, hex, valid, titleId, sample, sliders, show, setHex, drag, setColor, setHue, save };
    },
    template: `<div class="color-picker">
        <button type="button" class="color-picker-trigger" aria-haspopup="dialog" :aria-label="label + ' ' + current" @click="show">
            <span class="color-picker-swatch" :style="{ backgroundColor: current }"></span><span>{{ label }}</span>
        </button>
        <teleport to="body"><dialog ref="dialog" class="color-picker-dialog" :aria-labelledby="titleId" @click.self="dialog.close()">
            <form class="form" @submit.stop.prevent="save">
                <header class="color-picker-head">
                    <strong :id="titleId">{{ label }}</strong>
                    <button class="color-picker-close" type="button" aria-label="Закрыть" @click="dialog.close()"><material-icon name="CloseOutlined" :size="20"></material-icon></button>
                </header>
                <div class="color-picker-plane" :style="{ '--hue': picker.hue }" aria-hidden="true" @pointerdown="drag" @pointermove="drag">
                    <span class="color-picker-point" :style="{ left: (picker.saturation * 100) + '%', top: ((1 - picker.value) * 100) + '%' }"></span>
                </div>
                <label class="color-picker-hue"><span>Оттенок</span><input type="range" min="0" max="359" :value="picker.hue" @input="setHue"></label>
                <div class="color-picker-tones" :style="sliders">
                    <label class="field">Насыщенность<input class="saturation-slider" type="range" min="0" max="1" step=".01" :value="picker.saturation" @input="setColor(Number($event.target.value), picker.value)"></label>
                    <label class="field">Яркость<input class="value-slider" type="range" min="0" max="1" step=".01" :value="picker.value" @input="setColor(picker.saturation, Number($event.target.value))"></label>
                </div>
                <label class="field"><span>HEX</span><input-shell icon="PaletteOutlined">
                    <input class="input" type="text" autocomplete="off" spellcheck="false" :value="hex" maxlength="7" placeholder="#000000" :aria-invalid="!valid"
                           @input="setHex($event.target.value)">
                </input-shell></label>
                <div class="color-picker-sample" :style="sample"><span>Пример сообщения</span><strong>Акцентный текст</strong></div>
                <button class="btn btn-primary" type="submit" :disabled="!valid"><material-icon name="CheckOutlined" :size="18"></material-icon>Применить</button>
            </form>
        </dialog></teleport>
    </div>`
};

