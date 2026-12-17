import { usePhotoSource } from "./usePhotoSource.js";

const sizes = new Map();

export default {
    props: { photo: Object, single: Boolean },
    emits: ["open"],
    setup(props) {
        const tile = Vue.ref(null);
        const visible = Vue.ref(false);
        const size = Vue.ref(sizes.get(props.photo.id));
        const { source, failed } = usePhotoSource(Vue.computed(() => visible.value ? props.photo : null));
        let observer;
        Vue.onMounted(() => {
            observer = new IntersectionObserver(([entry]) => {
                if (!entry.isIntersecting) return;
                visible.value = true;
                observer.disconnect();
            }, { rootMargin: "200px" });
            observer.observe(tile.value);
        });
        Vue.onUnmounted(() => observer?.disconnect());

        function measure(event) {
            const { naturalWidth, naturalHeight } = event.target;
            if (!naturalWidth || !naturalHeight) return;
            const largestSide = Math.max(naturalWidth, naturalHeight);
            const scale = Math.min(390 / naturalWidth, 335 / naturalHeight, Math.max(1, 128 / largestSide));
            size.value = { width: Math.max(1, Math.round(naturalWidth * scale)), height: Math.max(1, Math.round(naturalHeight * scale)) };
            sizes.delete(props.photo.id);
            sizes.set(props.photo.id, size.value);
            if (sizes.size > 512) sizes.delete(sizes.keys().next().value);
        }
        return { tile, source, failed, size, measure };
    },
    template: `<button ref="tile" class="photo-tile" type="button" :disabled="failed"
        :style="single && size ? { inlineSize: size.width + 'px', aspectRatio: size.width + ' / ' + size.height } : null"
        :aria-label="'Открыть фото «' + photo.name + '»'" @click.stop="$emit('open', photo.id)">
        <img v-if="source && !failed" :src="source" :alt="photo.name"
            @load="measure" @error="failed = true">
        <material-icon v-else :name="failed ? 'BrokenImageOutlined' : 'ImageOutlined'" :size="28"></material-icon>
    </button>`
};
