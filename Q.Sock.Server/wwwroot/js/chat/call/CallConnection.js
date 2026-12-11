export default {
    props: { media: { type: Object, required: true } },
    emits: ["resume"],
    setup(props) {
        const pingLabel = Vue.computed(() => props.media.ping === null
            ? "—"
            : props.media.ping + " мс");
        return { pingLabel, hintId: Vue.useId() };
    },
    template: `<button type="button" class="chat-text-btn chat-connected" :class="'connection-' + media.phase"
        aria-label="Открыть звонок" :aria-describedby="hintId" :disabled="!media.active" @click="$emit('resume')">
        <span class="call-signal">
            <span class="call-bars" aria-hidden="true"><i v-for="bar in 3" :key="bar" :class="{ 'call-bar-on': bar <= media.bars }"></i></span>
            <span :id="hintId" class="chat-flyout call-ping" role="tooltip">{{ pingLabel }}</span>
        </span>
        <span class="call-connection-label"><b aria-live="polite">{{ media.status }}</b>
            <small><material-icon v-if="media.callChat.type === 'room'" name="VolumeUpOutlined" :size="15"></material-icon>{{ media.callChat.name }}</small>
        </span>
    </button>`
};

