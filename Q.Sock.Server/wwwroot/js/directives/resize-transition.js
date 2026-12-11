const states = new WeakMap();

export default {
    beforeUpdate(element, { value, oldValue }) {
        if (value === oldValue || matchMedia("(prefers-reduced-motion: reduce)").matches) return;
        const previousHeight = element.getBoundingClientRect().height;
        states.get(element)?.animation?.cancel();
        states.set(element, { previousHeight });
    },
    updated(element, { value, oldValue }) {
        if (value === oldValue) return;
        const state = states.get(element);
        if (!state?.previousHeight) return;
        const height = element.getBoundingClientRect().height;
        if (height === state.previousHeight) return;
        state.animation = element.animate([
            { height: state.previousHeight + "px", overflow:"clip" },
            { height: height + "px", overflow:"clip" }
        ], { duration:220, easing:"ease-in-out" });
        state.animation.onfinish = () => states.delete(element);
    },
    unmounted(element) {
        states.get(element)?.animation?.cancel();
        states.delete(element);
    }
};

