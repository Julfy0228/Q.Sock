export default {
    setup() {
        const revealed = Vue.ref(false);
        function toggle(event) {
            if (event.target.closest("a")) return;
            revealed.value = !revealed.value;
        }
        return { revealed, toggle };
    },
    template: `<span class="message-spoiler" role="button" tabindex="0" :aria-pressed="revealed"
        :aria-label="revealed ? 'Скрыть текст' : 'Показать скрытый текст'"
        @click.stop="toggle" @keydown.enter.self.prevent.stop="toggle" @keydown.space.self.prevent.stop="toggle"><span><slot></slot></span></span>`
};
