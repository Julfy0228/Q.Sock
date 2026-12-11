const minScale = 1;
const maxScale = 5;
const midpoint = (a, b) => ({ x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 });
const distance = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);
const point = event => ({ x: event.clientX, y: event.clientY });
const clamp = (value, limit) => Math.max(-limit, Math.min(limit, value));

export function usePhotoZoom() {
    const stage = Vue.ref(null);
    const frame = Vue.ref(null);
    const scale = Vue.ref(1);
    const offset = Vue.reactive({ x: 0, y: 0 });
    const pointers = new Map();
    let safariScale = 1;
    let dragged = false;

    function reset() {
        scale.value = 1;
        offset.x = offset.y = 0;
        pointers.clear();
        dragged = false;
    }

    function pan(x, y) {
        if (!frame.value || !stage.value || scale.value === 1) {
            offset.x = offset.y = 0;
            return;
        }
        offset.x = clamp(x, Math.max(0, (frame.value.offsetWidth * scale.value - stage.value.clientWidth) / 2));
        offset.y = clamp(y, Math.max(0, (frame.value.offsetHeight * scale.value - stage.value.clientHeight) / 2));
    }

    function zoom(factor, from = null, to = from) {
        if (!frame.value || !Number.isFinite(factor) || factor <= 0) return;
        const bounds = frame.value.getBoundingClientRect();
        const center = { x: bounds.left + bounds.width / 2, y: bounds.top + bounds.height / 2 };
        const before = from ?? center;
        const after = to ?? center;
        const previous = scale.value;
        scale.value = Math.max(minScale, Math.min(maxScale, previous * factor));
        const ratio = scale.value / previous;
        pan(after.x - center.x - (before.x - center.x - offset.x) * ratio,
            after.y - center.y - (before.y - center.y - offset.y) * ratio);
    }

    function wheel(event) {
        if (!event.ctrlKey && !event.metaKey) return;
        event.preventDefault();
        const delta = event.deltaY * (event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? 200 : 1);
        zoom(Math.exp(-delta / 300), point(event));
    }

    function keydown(event) {
        if (!event.ctrlKey && !event.metaKey) return;
        if (!["+", "=", "-", "_", "0"].includes(event.key)) return;
        event.preventDefault();
        if (event.key === "0") reset();
        else zoom(event.key === "+" || event.key === "=" ? 1.25 : 0.8);
    }

    function down(event) {
        if (event.button !== 0 || event.target.closest("button") || !frame.value?.querySelector("img")) return;
        if (!pointers.size) dragged = false;
        pointers.set(event.pointerId, point(event));
        if (scale.value > 1 || pointers.size > 1) event.currentTarget.setPointerCapture(event.pointerId);
    }

    function move(event) {
        const previous = pointers.get(event.pointerId);
        if (!previous) return;
        const next = point(event);
        const other = [...pointers].find(([id]) => id !== event.pointerId)?.[1];
        pointers.set(event.pointerId, next);
        if (other) {
            const original = distance(previous, other);
            if (original > 0) zoom(distance(next, other) / original, midpoint(previous, other), midpoint(next, other));
            dragged = true;
        } else if (scale.value > 1) {
            if (distance(previous, next) > 0) dragged = true;
            pan(offset.x + next.x - previous.x, offset.y + next.y - previous.y);
        }
    }

    function end(event) { pointers.delete(event.pointerId); }

    function gestureStart(event) {
        event.preventDefault();
        safariScale = 1;
    }

    function gestureChange(event) {
        event.preventDefault();
        zoom(event.scale / safariScale, Number.isFinite(event.clientX) ? point(event) : undefined);
        safariScale = event.scale;
    }

    function backdropClicked() {
        const click = !dragged;
        dragged = false;
        return click;
    }

    return {
        stage, frame, scale, reset, wheel, keydown, down, move, end, gestureStart, gestureChange, backdropClicked,
        style: Vue.computed(() => ({ transform: "translate(" + offset.x + "px, " + offset.y + "px) scale(" + scale.value + ")" })),
    };
}

