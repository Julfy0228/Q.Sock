export default {
    props: { side: String },
    emits: ["collapse"],
    setup(props, { emit }) {
        let start = 0, width = 0, root;
        const key = "qsock.panel." + props.side;
        const variable = props.side === "left" ? "--list-width" : "--inspector-width";
        const handle = Vue.ref(null);
        function apply(value) {
            const px = Math.max(185, Math.min(540, Math.round(value)));
            root.style.setProperty(variable, "clamp(185px, min(" + px + "px, 33vw), 540px)");
            return px;
        }
        Vue.onMounted(() => {
            root = handle.value.closest(".chat-workspace");
            try { const saved = Number(localStorage.getItem(key)); if (saved > 0) apply(saved); } catch {}
        });
        function down(event) {
            start = event.clientX; width = handle.value.parentElement.offsetWidth;
            handle.value.setPointerCapture(event.pointerId);
        }
        function draggedWidth(event) {
            return width + (event.clientX - start) * (props.side === "left" ? 1 : -1);
        }
        function move(event) {
            if (handle.value.hasPointerCapture(event.pointerId)) apply(draggedWidth(event));
        }
        function up(event) {
            if (!handle.value.hasPointerCapture(event.pointerId)) return;
            handle.value.releasePointerCapture(event.pointerId);
            if (draggedWidth(event) < 145) {
                apply(width);
                emit("collapse");
                return;
            }
            try { localStorage.setItem(key, apply(draggedWidth(event))); } catch {}
        }
        return { handle, down, move, up };
    },
    template: `<div ref="handle" class="panel-divider" :class="'divider-' + side" role="separator" aria-orientation="vertical"
        @pointerdown.prevent="down" @pointermove="move" @pointerup="up"></div>`
};
