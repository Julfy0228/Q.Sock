import MediaViewer from "../media/MediaViewer.js";
import { api } from "../chat-api.js";
import { usePhotoSource } from "./usePhotoSource.js";
import { usePhotoZoom } from "./usePhotoZoom.js";

export default {
    components: { MediaViewer },
    props: { modelValue: String, items: { type: Array, default: () => [] }, chatId: String },
    emits: ["update:modelValue", "remove", "jump"],
    setup(props, { emit }) {
        const dialog = Vue.ref(null);
        const remotePage = Vue.shallowRef(null);
        const busy = Vue.ref(false);
        const error = Vue.ref("");
        let request;

        const items = Vue.computed(() => remotePage.value?.items || props.items);
        const index = Vue.computed(() => items.value.findIndex(photo => photo.id === props.modelValue));
        const active = Vue.computed(() => items.value[index.value]);
        const { source, failed } = usePhotoSource(active);
        const zoom = usePhotoZoom();
        Vue.watch(() => props.modelValue, zoom.reset);
        const canPrevious = Vue.computed(() => index.value > 0 || !!remotePage.value?.hasPrevious);
        const canNext = Vue.computed(() => index.value >= 0 && index.value + 1 < items.value.length || !!remotePage.value?.hasNext);

        async function requestPage(id) {
            request?.abort();
            const controller = new AbortController();
            request = controller;
            busy.value = true;
            error.value = "";
            try {
                const page = await api("chats/" + props.chatId + "/photos/" + id, { signal: controller.signal });
                if (!controller.signal.aborted) remotePage.value = page;
            } catch (failure) {
                if (!controller.signal.aborted) error.value = failure.message;
            } finally {
                if (request === controller) busy.value = false;
            }
        }

        Vue.watch(() => [dialog.value, props.modelValue], ([node, id], [oldNode] = []) => {
            if (!node) return;
            if (!id) {
                request?.abort();
                remotePage.value = null;
                error.value = "";
                if (node.open) node.close();
                return;
            }
            if (!node.open) {
                node.showModal();
                if (props.chatId) void requestPage(id);
            } else if (node !== oldNode && props.chatId) {
                void requestPage(id);
            }
        }, { immediate: true, flush: "post" });
        Vue.onUnmounted(() => request?.abort());

        async function move(step) {
            const start = props.modelValue;
            if (!start || busy.value) return;
            let target = items.value[index.value + step];
            const hasMore = step < 0 ? canPrevious.value : canNext.value;
            if (!target && hasMore && props.chatId) {
                await requestPage(start);
                if (props.modelValue !== start || error.value) return;
                target = items.value[index.value + step];
            }
            if (target) emit("update:modelValue", target.id);
        }

        function close() {
            if (props.modelValue) emit("update:modelValue", null);
        }

        function remove() {
            if (props.chatId || !active.value) return;
            const current = active.value.id;
            const next = items.value[index.value + 1] || items.value[index.value - 1];
            emit("update:modelValue", next?.id ?? null);
            emit("remove", current);
        }

        function jump() {
            if (!active.value?.messageId) return;
            emit("jump", { chatId: props.chatId, messageId: active.value.messageId });
            close();
        }

        return { dialog, items, index, active, source, failed, busy, error, canPrevious, canNext, move, close, remove, jump,
            zoom, zoomStage: zoom.stage, zoomFrame: zoom.frame, photoScale: zoom.scale, photoTransform: zoom.style };
    },
    template: `<teleport to="body"><dialog class="photo-viewer" ref="dialog" aria-label="Просмотр фото"
        @close="close" @click.self="close" @keydown.left.prevent="move(-1)" @keydown.right.prevent="move(1)"
        @wheel="zoom.wheel" @keydown="zoom.keydown" @gesturestart="zoom.gestureStart" @gesturechange="zoom.gestureChange">
        <button type="button" class="photo-viewer-button photo-viewer-close" aria-label="Закрыть фото" autofocus @click="close">
            <material-icon name="CloseOutlined" :size="25"></material-icon>
        </button>
        <div class="photo-viewer-stage" ref="zoomStage" :class="{ 'photo-zoomed': photoScale > 1 }"
            @pointerdown="zoom.down" @pointermove="zoom.move" @pointerup="zoom.end" @pointercancel="zoom.end"
            @lostpointercapture="zoom.end" @pointerleave="zoom.end" @click.self="zoom.backdropClicked() && close()">
            <div class="photo-viewer-frame" ref="zoomFrame">
                <media-viewer kind="image" v-if="source && !failed" :src="source" :title="active?.name || 'Фото'" :style="photoTransform"
                    @error="failed = true"></media-viewer>
                <p v-else role="status">{{ error || (failed ? 'Не удалось открыть фото.' : 'Загрузка фото…') }}</p>
                <button v-if="canPrevious" type="button" class="photo-viewer-edge photo-viewer-previous"
                    :disabled="busy" aria-label="Предыдущее фото" @click="move(-1)">
                    <material-icon name="ChevronLeftOutlined" :size="34"></material-icon>
                </button>
                <button v-if="canNext" type="button" class="photo-viewer-edge photo-viewer-next"
                    :disabled="busy" aria-label="Следующее фото" @click="move(1)">
                    <material-icon name="ChevronRightOutlined" :size="34"></material-icon>
                </button>
            </div>
            <p v-if="source && !failed && error" class="photo-viewer-error" role="status">{{ error }}</p>
        </div>
        <div class="photo-viewer-actions">
            <template v-if="!chatId && index >= 0">
                <span aria-live="polite">{{ index + 1 }} из {{ items.length }}</span>
                <button type="button" class="photo-viewer-button photo-viewer-remove" aria-label="Открепить фото" @click="remove">
                    <material-icon name="DeleteOutlineOutlined" :size="21"></material-icon>
                </button>
            </template>
            <button v-else-if="active?.messageId" type="button" class="photo-viewer-button" @click="jump">
                <material-icon name="ChatBubbleOutlineOutlined" :size="17"></material-icon>К сообщению
            </button>
        </div>
    </dialog></teleport>`
};
