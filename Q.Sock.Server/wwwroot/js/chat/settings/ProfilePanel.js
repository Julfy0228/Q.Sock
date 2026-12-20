import UiOutlet from "../modules/UiOutlet.js";
import ProfileCard from "./ProfileCard.js";
import AppearanceEditor from "./AppearanceEditor.js";
import SessionList from "./SessionList.js";
import SelectField from "../../components/SelectField.js";
import { emojiMode, setEmojiMode } from "../emoji/emoji-input.js";

export default {
    components: { UiOutlet, ProfileCard, AppearanceEditor, SessionList, SelectField },
    setup() { return { emojiMode, setEmojiMode }; },
    props: { id: String, me: Object, page: String, presence: Object },
    emits: ["update:page", "updated", "chat", "logout", "help"],
    template: `<div>
        <profile-card v-if="!page || id !== me.id" :id="id" full :own="id === me.id" :presence="presence"
          @updated="$emit('updated', $event)" @chat="$emit('chat', $event)"></profile-card>
        <ui-outlet v-if="!page || id!==me.id" name="profile" :context="{userId:id}"></ui-outlet>
        <template v-if="id === me.id">
          <appearance-editor v-if="page === 'theme'"></appearance-editor>
          <session-list v-else-if="page === 'sessions'"></session-list>
          <div v-else class="profile-actions">
            <ui-outlet name="settings"></ui-outlet><slot name="actions"></slot>
            <select-field class="profile-emoji-mode" label="Эмодзи из текста" :model-value="emojiMode" @update:model-value="setEmojiMode">
              <option value="auto">Автозамена</option>
              <option value="suggestions">Только подсказки</option>
              <option value="off">Отключить</option>
            </select-field>
            <button type="button" class="btn" @click="$emit('update:page', 'theme')">
              <material-icon name="PaletteOutlined" :size="18"></material-icon>Оформление
            </button>
            <button type="button" class="btn" @click="$emit('update:page', 'sessions')">
              <material-icon name="DevicesOutlined" :size="18"></material-icon>Активные сеансы
            </button>
            <button type="button" class="btn" @click="$emit('help')"><material-icon name="HelpOutlineOutlined" :size="18"></material-icon>Справка</button>
            <button type="button" class="btn" @click="$emit('logout')">
              <material-icon name="LogoutOutlined" :size="18"></material-icon>Выйти
            </button>
          </div>
        </template>
    </div>`
};
