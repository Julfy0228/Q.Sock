export default {
    props: { label: String, banner: Boolean, disabled: Boolean },
    emits: ["crop"],
    setup(props, { emit }) {
        const input = Vue.ref(null);
        const dialog = Vue.ref(null);
        const canvas = Vue.ref(null);
        const error = Vue.ref("");
        const decoding = Vue.ref(false);
        const exporting = Vue.ref(false);
        const zoom = Vue.ref(1);
        const dimensions = props.banner ? { width: 1024, height: 256 } : { width: 448, height: 448 };
        let bitmap, pointer, offsetX = 0, offsetY = 0, revision = 0;

        function area() {
            const { width, height } = dimensions;
            const scale = Math.max(width / bitmap.width, height / bitmap.height) * zoom.value;
            return {
                width: bitmap.width * scale,
                height: bitmap.height * scale,
                extraX: Math.max(0, bitmap.width * scale - width),
                extraY: Math.max(0, bitmap.height * scale - height)
            };
        }

        function draw() {
            if (!bitmap || !canvas.value) return;
            const { width, height, extraX, extraY } = area();
            offsetX = Math.min(extraX / 2, Math.max(-extraX / 2, offsetX));
            offsetY = Math.min(extraY / 2, Math.max(-extraY / 2, offsetY));
            const context = canvas.value.getContext("2d");
            context.clearRect(0, 0, dimensions.width, dimensions.height);
            context.drawImage(bitmap, offsetX - extraX / 2, offsetY - extraY / 2, width, height);
        }

        async function choose(event) {
            const file = event.target.files[0];
            event.target.value = "";
            if (!file) return;
            const current = ++revision;
            error.value = "";
            decoding.value = true;
            try {
                const image = await createImageBitmap(file);
                if (revision !== current) { image.close(); return; }
                bitmap?.close();
                bitmap = image;
                zoom.value = 1;
                offsetX = offsetY = 0;
                dialog.value.showModal();
                draw();
            } catch {
                if (revision === current) error.value = "Не удалось открыть изображение.";
            } finally {
                if (revision === current) decoding.value = false;
            }
        }

        function startDrag(event) {
            if (event.button !== 0 || !bitmap) return;
            event.currentTarget.setPointerCapture(event.pointerId);
            pointer = { id: event.pointerId, x: event.clientX, y: event.clientY };
        }

        function drag(event) {
            if (pointer?.id !== event.pointerId) return;
            const scale = dimensions.width / canvas.value.getBoundingClientRect().width;
            offsetX += (event.clientX - pointer.x) * scale;
            offsetY += (event.clientY - pointer.y) * scale;
            pointer.x = event.clientX;
            pointer.y = event.clientY;
            draw();
        }

        function nudge(event) {
            const direction = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key];
            if (!direction) return;
            event.preventDefault();
            const step = event.shiftKey ? 40 : 10;
            offsetX += direction[0] * step;
            offsetY += direction[1] * step;
            draw();
        }

        function release() {
            revision++;
            bitmap?.close();
            bitmap = pointer = null;
            exporting.value = decoding.value = false;
            error.value = "";
        }

        async function confirm() {
            if (exporting.value) return;
            const current = revision;
            exporting.value = true;
            try {
                const image = await new Promise(resolve => canvas.value.toBlob(resolve, "image/png"));
                if (revision !== current || !dialog.value.open) return;
                if (!image) throw new Error("Не удалось обрезать изображение.");
                emit("crop", new File([image], props.banner ? "banner.png" : "avatar.png", { type: "image/png" }));
                dialog.value.close();
            } catch (failure) {
                if (revision === current) error.value = failure.message;
            } finally {
                if (revision === current) exporting.value = false;
            }
        }

        Vue.watch(zoom, draw);
        Vue.onBeforeUnmount(release);
        return { input, dialog, canvas, dimensions, zoom, error, decoding, exporting, choose, startDrag, drag, stopDrag: () => { pointer = null; }, nudge, release, confirm };
    },
    template: [
        '<div class="image-crop-input">',
        '    <button type="button" class="btn" :disabled="disabled || decoding" @click="input.click()">',
        '        <material-icon name="ImageOutlined" :size="18"></material-icon>{{ label }}',
        '    </button>',
        '    <input ref="input" type="file" accept="image/*" hidden @change="choose">',
        '    <p v-if="error && !exporting && !dialog?.open" class="feedback" data-kind="error" role="alert">{{ error }}</p>',
        '    <teleport to="body">',
        '        <dialog ref="dialog" class="image-crop-dialog card" aria-label="Обрезка изображения" @close="release">',
        '            <header><h2>Обрезка изображения</h2>',
        '                <button type="button" class="btn image-crop-close" aria-label="Закрыть обрезку" @click="dialog.close()">',
        '                    <material-icon name="CloseOutlined" :size="20"></material-icon>',
        '                </button>',
        '            </header>',
        '            <div class="image-crop-view" :class="{ \'image-crop-square\': !banner }">',
        '                <canvas ref="canvas" :width="dimensions.width" :height="dimensions.height" tabindex="0"',
        '                    aria-label="Изображение. Используйте стрелки для перемещения."',
        '                    @keydown="nudge" @pointerdown="startDrag" @pointermove="drag" @lostpointercapture="stopDrag">',
        '                </canvas>',
        '            </div>',
        '            <label class="image-crop-zoom"><material-icon name="ZoomOutOutlined" :size="20"></material-icon>',
        '                <input v-model.number="zoom" type="range" min="1" max="4" step="0.05" aria-label="Масштаб изображения">',
        '                <material-icon name="ZoomInOutlined" :size="20"></material-icon>',
        '            </label>',
        '            <p v-if="error" class="feedback" data-kind="error" role="alert">{{ error }}</p>',
        '            <button type="button" class="btn btn-primary" @click="confirm" :disabled="exporting">',
        '                <material-icon name="CheckOutlined" :size="18"></material-icon>Применить',
        '            </button>',
        '        </dialog>',
        '    </teleport>',
        '</div>'
    ].join("\n")
};

