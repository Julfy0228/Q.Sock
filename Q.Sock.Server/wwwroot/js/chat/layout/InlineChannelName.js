import EmojiPicker from "../emoji/EmojiPicker.js";
import { emojiSuggestions, loadEmojis, openEmojiPrefix } from "../emoji/emojis.js";
import { completeEmoji, emojiHints, handleEmojiPaste } from "../emoji/emoji-input.js";
import IconButton from "../../components/IconButton.js";

export default {
    components: { EmojiPicker, IconButton },
    props: { name: String, label: String, limit: Number, busy: Boolean, error: String },
    emits: ["save", "cancel"],
    setup(props, { emit }) {
        const root = Vue.ref(null);
        const input = Vue.ref(null);
        const picker = Vue.ref(null);
        const name = Vue.ref(props.name);
        const pickerOpen = Vue.ref(false);
        const cursor = Vue.ref(0);
        const selectedOption = Vue.ref(0);
        const prefix = Vue.computed(() => openEmojiPrefix(name.value, cursor.value));
        const choices = Vue.computed(() => emojiHints.value && !pickerOpen.value ? emojiSuggestions(prefix.value) : []);

        function syncCursor(event) {
            cursor.value = event.target.selectionStart;
            selectedOption.value = 0;
        }

        function suggestionKeys(event) {
            if (event.isComposing || !choices.value.length) return;
            if (event.key === "Escape") cursor.value = 0;
            else if (event.key === "Tab" && !event.shiftKey || event.key === "Enter")
                chooseEmoji(choices.value[selectedOption.value][0], true);
            else if (event.key === "ArrowRight" || event.key === "ArrowLeft")
                selectedOption.value = (selectedOption.value + (event.key === "ArrowRight" ? 1 : -1) + choices.value.length) % choices.value.length;
            else return;
            event.stopPropagation();
            event.preventDefault();
        }

        function positionPicker() {
            if (!pickerOpen.value || !root.value) return;
            const field = root.value.getBoundingClientRect();
            const style = picker.value.style;
            const width = Math.min(290, window.innerWidth - 16);
            const left = Math.min(field.left, window.innerWidth - width - 8);
            style.inlineSize = width + "px";
            style.left = Math.max(left, 8) + "px";
            if (field.bottom + 350 <= window.innerHeight || field.top < window.innerHeight / 2) {
                style.top = field.bottom + 4 + "px";
                style.bottom = "auto";
                style.maxBlockSize = Math.max(100, window.innerHeight - field.bottom - 12) + "px";
            } else {
                style.top = "auto";
                style.bottom = window.innerHeight - field.top + 4 + "px";
                style.maxBlockSize = Math.max(100, field.top - 12) + "px";
            }
        }

        function togglePicker() {
            pickerOpen.value = !pickerOpen.value;
            if (pickerOpen.value) {
                picker.value.showPopover();
                positionPicker();
                Vue.nextTick(() => picker.value?.querySelector("input")?.focus());
            } else {
                picker.value.hidePopover();
                input.value.focus();
            }
        }

        function chooseEmoji(symbol, suggestion = false) {
            const start = input.value.selectionStart - (suggestion ? prefix.value.length : 0);
            const selected = input.value.selectionEnd;
            const updated = name.value.slice(0, start) + symbol + name.value.slice(selected);
            if (updated.length > props.limit) return;
            name.value = updated;
            cursor.value = 0;
            if (pickerOpen.value) togglePicker();
            Vue.nextTick(() => {
                input.value?.focus({ preventScroll: true });
                input.value?.setSelectionRange(start + symbol.length, start + symbol.length);
            });
        }

        function save() {
            const title = name.value.trim();
            if (title && !props.busy) emit("save", title);
        }

        function cancel(event) {
            if (event.isComposing || props.busy) return;
            event.stopPropagation();
            event.preventDefault();
            emit("cancel", true);
        }

        function outside(event) {
            if (!props.busy && !root.value?.contains(event.target)) emit("cancel", false);
        }

        Vue.onMounted(() => {
            void loadEmojis();
            input.value.focus();
            input.value.select();
            document.addEventListener("pointerdown", outside, true);
            window.addEventListener("resize", positionPicker);
            window.addEventListener("scroll", positionPicker, true);
        });

        Vue.onUnmounted(() => {
            document.removeEventListener("pointerdown", outside, true);
            window.removeEventListener("resize", positionPicker);
            window.removeEventListener("scroll", positionPicker, true);
        });

        return { root, input, picker, name, pickerOpen, togglePicker, chooseEmoji, save, cancel, choices, selectedOption, syncCursor, suggestionKeys, completeEmoji, handleEmojiPaste };
    },
    template: `<form class="inline-channel-name" ref="root" @submit.prevent="save" @keydown.esc="cancel">
        <input ref="input" type="text" class="input" :aria-label="label" :maxlength="limit"
            :disabled="busy" v-model="name" required @beforeinput="completeEmoji" @paste="handleEmojiPaste"
            @input="syncCursor" @click="syncCursor" @keydown="suggestionKeys">
        <icon-button icon="SentimentSatisfiedAltOutlined" label="Выбрать эмодзи" :disabled="busy"
            :aria-expanded="pickerOpen" @click="togglePicker"></icon-button>
        <button type="submit" class="chat-icon-btn" title="Сохранить название" aria-label="Сохранить название"
            :disabled="busy || !name.trim()"><material-icon name="CheckOutlined" :size="18"></material-icon></button>
        <div ref="picker" popover="manual" class="inline-channel-emoji">
            <emoji-picker v-if="pickerOpen" @pick="chooseEmoji"></emoji-picker>
        </div>
        <div v-if="choices.length" class="chat-flyout emoji-suggest inline-channel-suggestions">
            <button type="button" class="chat-icon-btn" v-for="(row, index) in choices" :key="row[0]"
                :class="{ 'chat-active': index === selectedOption }" :title="row[2][0]"
                @pointerdown.prevent @click="chooseEmoji(row[0], true)">{{ row[0] }}</button>
        </div>
        <small v-if="error" class="inline-channel-error" role="alert">{{ error }}</small>
    </form>`
};
