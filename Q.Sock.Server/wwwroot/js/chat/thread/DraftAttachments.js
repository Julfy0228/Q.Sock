import IconButton from "../../components/IconButton.js";
import { attachmentLimit } from "./draft-attachments.js";

export default {
    components: { IconButton },
    props: { entries: Array, original: Boolean, busy: Boolean },
    emits: ["preview", "remove", "update:original"],
    setup(props) {
        const photos = Vue.computed(() => props.entries.filter(entry => entry.kind === "image"));
        const files = Vue.computed(() => props.entries.filter(entry => entry.kind !== "image"));
        const batches = Vue.computed(() => Math.ceil(props.entries.length / attachmentLimit));
        return { photos, files, batches };
    },
    template: `
        <div class="draft-attachments">
            <div v-if="photos.length || batches > 1" class="draft-attachment-options">
                <span v-if="batches > 1" class="text-muted">Сообщений к отправке: {{ batches }}</span>
                <label v-if="photos.length" class="checkbox-row draft-original">
                    <material-icon name="ImageOutlined" :size="16" aria-hidden="true"></material-icon>
                    <span>Без сжатия</span>
                    <input class="checkbox" type="checkbox" :checked="original" :disabled="busy"
                        @change="$emit('update:original', $event.target.checked)">
                </label>
            </div>
            <div class="draft-attachment-scroll">
                <div v-if="photos.length" class="draft-photo-grid">
                    <div v-for="entry in photos" :key="entry.id" class="draft-photo">
                        <button class="draft-photo-open" type="button" :aria-label="'Посмотреть ' + entry.file.name"
                            :disabled="busy" @click="$emit('preview', entry.id)">
                            <img :src="entry.previewUrl" :alt="entry.file.name" loading="lazy">
                        </button>
                        <icon-button icon="CloseOutlined" :label="'Убрать ' + entry.file.name" :disabled="busy"
                            @click="$emit('remove', entry.id)"></icon-button>
                    </div>
                </div>
                <div v-if="files.length" class="draft-file-list">
                    <div v-for="entry in files" :key="entry.id" class="draft-file">
                        <material-icon :name="entry.kind === 'music' ? 'MusicNoteOutlined' : entry.kind === 'voice' ? 'MicOutlined' : 'InsertDriveFileOutlined'" :size="18"></material-icon>
                        <span :title="entry.file.name">{{ entry.file.name }}</span>
                        <icon-button icon="CloseOutlined" :label="'Убрать ' + entry.file.name" :disabled="busy"
                            @click="$emit('remove', entry.id)"></icon-button>
                    </div>
                </div>
            </div>
        </div>`
};
