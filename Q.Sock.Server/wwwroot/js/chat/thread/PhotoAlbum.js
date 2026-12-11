import PhotoTile from "./PhotoTile.js";
import PhotoViewer from "./PhotoViewer.js";

export default {
    components: { PhotoTile, PhotoViewer },
    props: { photos: Array, chatId: String },
    emits: ["jump"],
    setup() {
        return { active: Vue.ref(null) };
    },
    template: `<div class="chat-photo-album" :class="{ 'photo-single': photos.length === 1, 'photo-odd': photos.length % 2 }">
        <photo-tile v-for="photo in photos" :key="photo.id" :photo="photo" :single="photos.length === 1"
            @open="active = $event"></photo-tile>
        <photo-viewer v-if="active" v-model="active" :chat-id="chatId" :items="photos" @jump="$emit('jump', $event)"></photo-viewer>
    </div>`
};
