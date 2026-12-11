import { avatarPaletteKey } from "../../services/avatar-palette.js";
import AvatarPaletteEditor from "./AvatarPaletteEditor.js";
import ThemeTransfer from "./ThemeTransfer.js";
import ComposerInput from "../thread/ComposerInput.js";
import ChatListItem from "../layout/ChatListItem.js";
import ColorPicker from "../../components/ColorPicker.js";
import IconButton from "../../components/IconButton.js";
import MessageContent from "../thread/MessageContent.js";

const labels = {
    background: "Фон чата", panel: "Панели", surface: "Поля и кнопки", text: "Текст",
    muted: "Вторичный текст", accent: "Акцент", "on-accent": "Текст на акценте",
    error: "Ошибка", warning: "Предупреждение", success: "Успех",
    "status-online": "В сети", "status-offline": "Не в сети",
    "logo-bg": "Фон логотипа", "logo-mark": "Знак логотипа"
};
const exampleUser = "53fc8781-3ae7-4a05-aa3e-83ef2b2377a4";
const exampleChat = { id: exampleUser, directUserId: exampleUser, name: "Алиса", lastMessagePreview: "Привет 👋", unreadCount: 1 };
const exampleMessage = { senderId: exampleUser, senderName: exampleChat.name, text: exampleChat.lastMessagePreview, sentAtUtc: new Date().toISOString(), attachments: [] };
const examplePresence = { [exampleUser]: { isOnline: true } };

export default {
    components: { AvatarPaletteEditor, ThemeTransfer, ChatListItem, ColorPicker, IconButton, MessageContent, ComposerInput },
    setup() {
        const name = Vue.ref("");
        const colors = Vue.reactive({});
        const avatarColors = Vue.ref([]);
        Vue.provide(avatarPaletteKey, avatarColors);
        const error = Vue.ref("");
        const themes = Vue.getCurrentInstance().appContext.config.globalProperties.$themes;
        const preferences = window.qsockThemes;
        const preview = Vue.computed(() => Object.fromEntries(Object.entries(colors).map(([key, value]) => ["--" + key, value])));
        const system = matchMedia("(prefers-color-scheme: dark)");
        let restoreVersion = 0;

        async function restore() {
            const revision = ++restoreVersion;
            const mode = themes.mode;
            const palette = await preferences.resolvePalette(mode);
            if (!palette || revision !== restoreVersion) return;
            for (const key of Object.keys(labels)) colors[key] = palette[key];
            avatarColors.value = [...(palette.avatarColors ?? [])];
            name.value = themes.custom.find(theme => theme.id === mode)?.name || "";
        }
        function systemChanged() {
            if (themes.mode === "system") void restore();
        }
        Vue.onMounted(() => system.addEventListener("change", systemChanged));
        Vue.onUnmounted(() => system.removeEventListener("change", systemChanged));
        Vue.watch(() => themes.mode, restore, { immediate: true });

        async function save() {
            try {
                const id = preferences.storePalette(name.value.trim(), { ...colors, avatarColors:avatarColors.value }, themes.mode);
                themes.custom = preferences.choices;
                if (themes.mode === id) await preferences.apply(id);
                else themes.mode = id;
                error.value = "";
            } catch (failure) {
                error.value = failure.message;
            }
        }
        function applyImported(id) {
            themes.custom = preferences.choices;
            themes.mode = id;
        }
        const transferName = Vue.computed(() => name.value ||
            themes.presets.find(theme => theme.id === themes.mode && theme.id !== "system")?.name || "Q.Sock");
        return { name, colors, avatarColors, labels, save, error, preview, exampleChat, exampleMessage, examplePresence, transferName, applyImported };
    },
    template: `<section class="appearance-editor">
        <theme-field></theme-field>
        <section class="theme-preview" :style="preview" aria-label="Предпросмотр темы" inert>
            <nav class="chat-rail"><button class="chat-logo" type="button" aria-label="Чаты"><qsock-logo :size="42"></qsock-logo></button></nav>
            <aside class="chat-sidebar">
                <header class="chat-side-head"><h1>Чаты</h1></header>
                <chat-list-item :chat="exampleChat" :presence="examplePresence[exampleChat.directUserId]" active></chat-list-item>
            </aside>
            <div class="theme-preview-thread">
                <header class="chat-main-head"><div class="chat-title"><h2>Алиса</h2></div></header>
                <div class="chat-timeline">
                    <article class="chat-message"><message-content :message="exampleMessage" :presence="examplePresence" :me="{}"></message-content></article>
                </div>
                <composer-input>
                    <template #attachments><icon-button icon="AddOutlined" label="Добавить вложение"></icon-button></template>
                    <textarea aria-label="Сообщение" placeholder="Сообщение" readonly></textarea>
                    <template #actions>
                        <icon-button icon="SentimentSatisfiedAltOutlined" label="Эмодзи"></icon-button>
                        <icon-button icon="MicOutlined" label="Голосовое сообщение"></icon-button>
                    </template>
                </composer-input>
            </div>
        </section>
        <form class="form" @submit.prevent="save">
            <input-shell icon="PaletteOutlined"><input class="input" v-model="name" required maxlength="60" placeholder="Название темы" aria-label="Название темы"></input-shell>
            <div class="theme-swatches"><color-picker v-for="(label, key) in labels" :key="key" :label="label" :color-key="key" :preview-colors="colors" v-model="colors[key]"></color-picker></div>
            <avatar-palette-editor v-model="avatarColors" :preview-colors="colors"></avatar-palette-editor>
            <theme-transfer :name="transferName" :colors="colors" :avatars="avatarColors" :ready="avatarColors.length === 32" @imported="applyImported"></theme-transfer>
            <button class="btn" type="submit"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить тему</button>
            <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>
        </form>
    </section>`
};

