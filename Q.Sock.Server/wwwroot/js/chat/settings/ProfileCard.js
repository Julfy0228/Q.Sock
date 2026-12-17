import Avatar from "../components/Avatar.js";
import EmojiField from "../emoji/EmojiField.js";
import TextField from "../../components/TextField.js";
import ColorPicker from "../../components/ColorPicker.js";
import ImageCropInput from "../../components/ImageCropInput.js";
import { useProfileBanner } from "../useProfileBanner.js";
import { api } from "../chat-api.js";

export default {
    components: { Avatar, EmojiField, TextField, ColorPicker, ImageCropInput },
    props: { id: String, own: Boolean, full: Boolean, presence: Object },
    emits: ["open", "updated", "chat"],
    setup(props, { emit }) {
        const { profileRules, aboutMaxLength } = document.querySelector(".workspace-root").dataset;
        const rules = JSON.parse(profileRules);
        const profile = Vue.ref(null), editing = Vue.ref(false), error = Vue.ref(""), saving = Vue.ref(false);
        const { color: autoColor, image: bannerImage } = useProfileBanner(() => profile.value, failure => {
            error.value = failure.message;
        });
        const banner = Vue.ref(null);
        const login = Vue.ref(""), display = Vue.ref(""), status = Vue.ref("");
        const about = Vue.ref("");
        const formatDate = new Intl.DateTimeFormat("ru-RU", { dateStyle: "long" });
        const accountDate = Vue.computed(() => {
            if (profile.value?.registeredAtUtc)
                return formatDate.format(new Date(profile.value.registeredAtUtc));
            const date = profile.value?.firstKnownDate;
            return date ? formatDate.format(new Date(date + "T00:00:00")) : "Неизвестна";
        });
        Vue.watch(() => props.id, async (id, _, cleanup) => {
            let current = true;
            cleanup(() => current = false);
            profile.value = null; editing.value = false; error.value = "";
            try {
                const data = await api("users/" + id + "/profile");
                if (current) profile.value = data;
            } catch (e) { if (current) error.value = e.message; }
        }, { immediate: true });
        async function updateImage(file, isBanner = false) {
            if (saving.value) return;
            saving.value = true; error.value = "";
            try {
                const data = new FormData();
                if (file) data.append("file", file);
                const route = isBanner ? "avatars/me/banner" : "avatars/me";
                const field = isBanner ? "bannerImageVersion" : "avatarVersion";
                const currentProfile = profile.value;
                const result = await api(route, { method: file ? "POST" : "DELETE", data: file ? data : undefined });
                if (profile.value === currentProfile) currentProfile[field] = result?.[field] ?? null;
                emit("updated", await api("me"));
            } catch (e) { error.value = e.message; } finally { saving.value = false; }
        }
        function edit() {
            banner.value = profile.value.bannerColor;
            login.value = profile.value.userName;
            display.value = profile.value.displayName;
            status.value = profile.value.customStatus || "";
            about.value = profile.value.aboutMe || "";
            editing.value = true;
        }
        async function save() {
            if (saving.value) return;
            saving.value = true;
            try {
                const data = await api("me", {
                    method: "PATCH",
                    data: {
                        userName: login.value, displayName: display.value,
                        customStatus: status.value, aboutMe: about.value, banner: { color: banner.value }
                    }
                });
                Object.assign(profile.value, data, {bannerColor:banner.value}); emit("updated", data); editing.value = false; error.value = "";
            } catch (e) { error.value = e.message; } finally { saving.value = false; }
        }
        return { banner, bannerImage, autoColor, rules, updateImage, profile, editing, error, saving, login, display, status, about, aboutMaxLength, accountDate, edit, save };
    },
    template: `<section class="chat-peer-profile" :class="{ 'has-banner-image': bannerImage }"
        :style="{ '--banner': (editing ? banner : profile?.bannerColor) || autoColor || 'var(--surface)', '--banner-image': bannerImage ? 'url(' + bannerImage + ')' : null }"><template v-if="profile">
        <div class="profile-avatar-row"><avatar :id="id" :name="profile.displayName" :version="profile.avatarVersion" :presence="presence" :size="84" decorative></avatar>
            <p v-if="profile.customStatus" class="profile-custom-status">{{ profile.customStatus }}</p>
        </div>
        <strong>{{ profile.displayName }}</strong><span>@{{ profile.userName }}</span>
        <section v-if="profile.aboutMe"><h3>Обо мне</h3><p class="profile-about">{{ profile.aboutMe }}</p></section>
        <section v-if="!own"><h3>Общие чаты</h3><span v-if="!profile.commonChats.length">Пока нет</span>
            <button type="button" v-for="chat in profile.commonChats" :key="chat.id" class="chat-list-row" @click="$emit('chat', chat.id)">
                <material-icon name="GroupOutlined" :size="18"></material-icon>{{ chat.name }}</button></section>
        <section><h3>Дата регистрации</h3>{{ accountDate }}</section>
        <button v-if="!full" class="btn" type="button" @click="$emit('open', id)"><material-icon name="BadgeOutlined" :size="18"></material-icon>Полный профиль</button>
        <button v-if="full && own && !editing" class="btn" @click="edit"><material-icon name="EditOutlined" :size="18"></material-icon>Редактировать профиль</button>
        <form v-if="editing" class="form" @submit.prevent="save">
            <div class="profile-image-actions">
                <image-crop-input label="Изменить аватар" :disabled="saving" @crop="updateImage"></image-crop-input>
                <button type="button" class="btn chat-danger profile-remove-image" aria-label="Удалить аватар" title="Удалить аватар"
                    :disabled="saving || !profile.avatarVersion" @click="updateImage(null)"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon></button>
            </div>
            <div class="profile-image-actions">
                <image-crop-input banner label="Изменить обложку" :disabled="saving" @crop="file => updateImage(file, true)"></image-crop-input>
                <button type="button" class="btn chat-danger profile-remove-image" aria-label="Удалить обложку" title="Удалить обложку"
                    :disabled="saving || !profile.bannerImageVersion" @click="updateImage(null, true)"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon></button>
            </div>
            <div class="banner-picker">
                <color-picker v-model="banner" :fallback="autoColor || '#444444'" label="Цвет обложки"></color-picker>
                <button type="button" class="btn" @click="banner=null" :disabled="!banner"><material-icon name="RefreshOutlined" :size="18"></material-icon>Сбросить</button>
            </div>
            <text-field v-model="display" v-bind="rules.displayName" icon="BadgeOutlined" label="Отображаемое имя" placeholder="Как вас будут видеть" required></text-field>
            <text-field v-model="login" v-bind="rules.userName" icon="PersonOutlineOutlined" label="Логин" placeholder="Латинские буквы и цифры" required></text-field>
            <emoji-field v-model="status" label="Статус" placeholder="Чем заняты?" :maxlength="80"></emoji-field>
            <label class="field"><span>Обо мне</span><input-shell icon="BadgeOutlined">
                <textarea class="input profile-about-input" v-model="about" rows="3" :maxlength="aboutMaxLength" placeholder="Расскажите о себе"></textarea>
            </input-shell></label>
            <button class="btn btn-primary" :disabled="saving"><material-icon name="CheckOutlined" :size="18"></material-icon>Сохранить</button>
        </form></template><p v-if="error" class="feedback" data-kind="error">{{ error }}</p></section>`
};
