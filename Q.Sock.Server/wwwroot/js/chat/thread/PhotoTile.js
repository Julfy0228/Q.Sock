import { usePhotoSource } from "./usePhotoSource.js";

export default {
    props: { photo: Object, single: Boolean },
    emits: ["open"],
    setup(props) {
        const tile = Vue.ref(null);
        const visible = Vue.ref(false);
        const width = Vue.ref(null);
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
            width.value = Math.max(1, Math.round(naturalWidth * scale)) + "px";
        }
        return { tile, source, failed, width, measure };
    },
    template: `<button ref="tile" class="photo-tile" type="button" :disabled="failed"
        :aria-label="'Открыть фото «' + photo.name + '»'" @click.stop="$emit('open', photo.id)">
        <img v-if="source && !failed" :src="source" :alt="photo.name" :style="single && width ? {width} : null"
            @load="measure" @error="failed = true">
        <material-icon v-else :name="failed ? 'BrokenImageOutlined' : 'ImageOutlined'" :size="28"></material-icon>
    </button>`
};
