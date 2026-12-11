import IconButton from "../../components/IconButton.js";
import { insertEmojiPaste } from "../emoji/emoji-input.js";
import InputShell from "../../components/InputShell.js";
import { loadMessageMarkdown, messageLink } from "./message-markdown.js";
import { applyFormat, escapeLinkLabel, formats, getSelection, replaceSelection, shortcutLabel } from "./message-formatting.js";

const commands = [
    { id: "undo", label: "Отменить", key: "Z" },
    { id: "redo", label: "Повторить", key: "Y" },
    { id: "cut", label: "Вырезать", key: "X", needsSelection: true },
    { id: "copy", label: "Копировать", key: "C", needsSelection: true },
    { id: "paste", label: "Вставить", key: "V" },
    { id: "delete", label: "Удалить", key: "Delete", needsSelection: true }
];

export default {
    components: { IconButton, InputShell },
    props: { input: Object, allowFiles: Boolean },
    emits: ["error"],
    setup(props, { expose, emit }) {
        const menu = Vue.ref(null);
        const point = Vue.ref(null);
        const showFormats = Vue.ref(false);
        const hasSelection = Vue.ref(false);
        const dialog = Vue.ref(null);
        const dialogInput = Vue.ref(null);
        const dialogMode = Vue.ref("");
        const dialogValue = Vue.ref("");
        const dialogError = Vue.ref("");
        let saved;

        function focusInput(input = props.input) {
            input?.focus({ preventScroll: true });
        }
        function close(restoreFocus = false) {
            point.value = null;
            showFormats.value = false;
            if (restoreFocus) focusInput();
        }
        function outside(event) {
            if (point.value && !menu.value?.contains(event.target)) close();
        }
        function dismiss() {
            if (point.value) close(true);
        }
        function positionMenu(x, y) {
            Vue.nextTick(() => {
                if (!point.value || !menu.value) return;
                const { width, height } = menu.value.getBoundingClientRect();
                point.value = {
                    x: Math.max(6, Math.min(x, window.innerWidth - width - 6)),
                    y: Math.max(6, Math.min(y, window.innerHeight - height - 6))
                };
            });
        }
        function open(event) {
            if (!props.input || props.input.disabled) return;
            event.preventDefault();
            event.stopPropagation();
            saved = getSelection(props.input);
            hasSelection.value = saved.end > saved.start;
            showFormats.value = false;
            const bounds = props.input.getBoundingClientRect();
            const x = event.clientX || bounds.left;
            const y = event.clientY || bounds.top;
            point.value = { x, y };
            positionMenu(x, y);
            Vue.nextTick(() => menu.value?.querySelector("button")?.focus({ preventScroll: true }));
        }
        function toggleFormats(event) {
            const { x, y } = point.value;
            showFormats.value = !showFormats.value;
            positionMenu(x, y);
            if (showFormats.value && event.detail === 0)
                Vue.nextTick(() => menu.value?.querySelector(".message-format-options button")?.focus());
        }
        function navigate(event) {
            const buttons = Array.from(menu.value.querySelectorAll("button:not(:disabled)"));
            const index = buttons.indexOf(document.activeElement);
            const direction = event.key === "ArrowDown" ? 1 : -1;
            buttons[(index + direction + buttons.length) % buttons.length]?.focus();
        }
        function openDialog(mode) {
            dialogMode.value = mode;
            dialogError.value = "";
            const now = new Date();
            const localNow = new Date(now.getTime() - now.getTimezoneOffset() * 60000);
            dialogValue.value = mode === "date" ? localNow.toISOString().slice(0, 16) : "";
            Vue.nextTick(() => {
                dialog.value.showModal();
                dialogInput.value?.focus();
            });
        }
        function submitDialog() {
            const input = props.input;
            if (!input || input.value !== saved.value) {
                dialog.value.close();
                return;
            }
            if (dialogMode.value === "link") {
                const url = messageLink(dialogValue.value.trim());
                if (!url) {
                    dialogError.value = "Введите ссылку, начинающуюся с https:// или http://.";
                    return;
                }
                const label = escapeLinkLabel(saved.value.slice(saved.start, saved.end).trim() || url.href);
                if (!replaceSelection(input, saved, "[" + label + "](<" + url.href + ">)")) {
                    dialogError.value = "В сообщении недостаточно места для ссылки.";
                    return;
                }
            } else {
                const date = new Date(dialogValue.value);
                if (!Number.isFinite(date.getTime()) || date.getFullYear() < 1 || date.getFullYear() > 9999) {
                    dialogError.value = "Укажите дату и время.";
                    return;
                }
                if (!replaceSelection(input, saved, "[[date:" + date.toISOString() + "]]")) {
                    dialogError.value = "В сообщении недостаточно места для даты.";
                    return;
                }
            }
            dialog.value.close();
        }
        async function format(entry) {
            close();
            const input = props.input;
            const selection = saved;
            if (!input || selection.value !== input.value) return;
            if (entry.id === "link" || entry.id === "date") {
                openDialog(entry.id);
                return;
            }
            if (entry.id === "plain") await loadMessageMarkdown();
            if (props.input !== input || input.value !== selection.value || !input.isConnected) return;
            if (!applyFormat(input, selection, entry)) {
                focusInput(input);
                emit("error", "В сообщении недостаточно места для форматирования.");
            }
        }
        function shortcut(event) {
            if (event.isComposing || event.altKey || !(event.ctrlKey || event.metaKey)) return false;
            const entry = formats.find(item => event.code === item.code && event.shiftKey === !!item.shift);
            if (!entry || !props.input || props.input.disabled) return false;
            event.preventDefault();
            event.stopPropagation();
            saved = getSelection(props.input);
            void format(entry);
            return true;
        }

        async function paste(input, selection) {
            if (props.allowFiles && navigator.clipboard?.read && typeof DataTransfer !== "undefined") {
                const items = await navigator.clipboard.read().catch(() => []);
                const images = new DataTransfer();
                for (const item of items) {
                    const type = item.types.find(value => value.startsWith("image/"));
                    if (!type) continue;
                    const image = await item.getType(type);
                    images.items.add(new File([image], "clipboard." + (type === "image/jpeg" ? "jpg" : type.split("/")[1]), { type }));
                }
                if (images.files.length && props.input === input && input.value === selection.value && input.isConnected) {
                    input.dispatchEvent(new ClipboardEvent("paste", { bubbles: true, cancelable: true, clipboardData: images }));
                    return;
                }
            }
            const text = await navigator.clipboard.readText();
            if (props.input === input && input.value === selection.value && input.isConnected && text)
                insertEmojiPaste(input, selection, text);
        }
        async function command(id) {
            const input = props.input;
            const selection = saved;
            close(true);
            if (!input || input.value !== selection.value) return;
            input.setSelectionRange(selection.start, selection.end);
            try {
                if (id === "copy" || id === "cut") {
                    await navigator.clipboard.writeText(selection.value.slice(selection.start, selection.end));
                    if (id === "cut" && props.input === input && input.value === selection.value && input.isConnected)
                        replaceSelection(input, selection, "");
                } else if (id === "paste") await paste(input, selection);
                else if (id === "delete") replaceSelection(input, selection, "");
                else if (id === "selectAll") input.select();
                else document.execCommand(id);
            } catch {
                emit("error", "Не удалось обратиться к буферу обмена.");
            }
        }
        function handleFocusOut(event) {
            if (event.relatedTarget && !menu.value?.contains(event.relatedTarget)) close();
        }

        Vue.onMounted(() => {
            window.addEventListener("pointerdown", outside, true);
            window.addEventListener("resize", dismiss);
        });
        Vue.onUnmounted(() => {
            window.removeEventListener("pointerdown", outside, true);
            window.removeEventListener("resize", dismiss);
        });
        expose({ open, shortcut });
        return { menu, point, hasSelection, showFormats, dialog, dialogMode, dialogValue, dialogError, dialogInput,
            commands, formats, close, toggleFormats, navigate, command, format, shortcutLabel, submitDialog, focusInput, handleFocusOut };
    },
    template: `<teleport to="body">
        <div v-if="point" ref="menu" class="message-format-menu" role="group" aria-label="Действия с текстом"
            :style="{ left: point.x + 'px', top: point.y + 'px' }" @focusout="handleFocusOut"
            @keydown.esc.stop.prevent="close(true)" @keydown.up.prevent="navigate" @keydown.down.prevent="navigate">
            <button v-for="entry in commands" :key="entry.id" type="button" class="message-format-option"
                :disabled="entry.needsSelection && !hasSelection" @click="command(entry.id)">
                {{ entry.label }} <kbd>{{ entry.key === 'Delete' ? 'Del' : shortcutLabel(entry.key) }}</kbd>
            </button>
            <button type="button" class="message-format-option" :aria-expanded="showFormats" @click="toggleFormats">
                Форматирование <material-icon :name="showFormats ? 'ExpandLessOutlined' : 'ExpandMoreOutlined'" :size="18"></material-icon>
            </button>
            <div v-if="showFormats" class="message-format-options">
                <button v-for="entry in formats" :key="entry.id" type="button" class="message-format-option"
                    :disabled="entry.id === 'plain' && !hasSelection" @click="format(entry)">
                    {{ entry.label }} <kbd>{{ shortcutLabel(entry.code === 'Period' ? '.' : entry.code.slice(3), entry.shift) }}</kbd>
                </button>
            </div>
            <button type="button" class="message-format-option" @click="command('selectAll')">
                Выбрать всё <kbd>{{ shortcutLabel('A') }}</kbd>
            </button>
        </div>
        <dialog ref="dialog" class="message-format-dialog" :aria-label="dialogMode === 'link' ? 'Добавить ссылку' : 'Дата и время'" @close="focusInput()">
            <header><strong>{{ dialogMode === 'link' ? 'Добавить ссылку' : 'Дата и время' }}</strong>
                <icon-button icon="CloseOutlined" label="Закрыть" @click="dialog.close()"></icon-button>
            </header>
            <form novalidate @submit.prevent="submitDialog">
                <label v-if="dialogMode === 'link'" class="field">Адрес
                    <input-shell icon="LinkOutlined"><input ref="dialogInput" v-model="dialogValue" class="input" type="url" placeholder="https://example.com"></input-shell>
                </label>
                <label v-else class="field">Дата и время
                    <input-shell icon="CalendarTodayOutlined"><input ref="dialogInput" v-model="dialogValue" class="input" type="datetime-local"></input-shell>
                </label>
                <small v-if="dialogError" class="message-format-error" role="alert">{{ dialogError }}</small>
                <button class="btn btn-primary" type="submit"><material-icon name="CheckOutlined" :size="20"></material-icon>Вставить</button>
            </form>
        </dialog>
    </teleport>`
};
