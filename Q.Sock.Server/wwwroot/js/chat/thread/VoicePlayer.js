export default {
    props: { src: String, blob: Blob },
    emits: ["failed"],
    setup(props) {
        const audio = Vue.ref(null);
        const playing = Vue.ref(false);
        const current = Vue.ref(0);
        const duration = Vue.ref(0);
        const wave = Vue.ref(null), count = Vue.ref(42);
        let observer;
        Vue.onMounted(() => {
            observer = new ResizeObserver(([entry]) => { count.value = Math.max(1, Math.min(42, Math.floor((entry.contentRect.width + 2) / 5))); });
            observer.observe(wave.value);
        });
        Vue.onBeforeUnmount(() => observer?.disconnect());
        const bars = Vue.ref(Array(42).fill(0.18));
        Vue.watch(() => props.blob, async (blob, _, cleanup) => {
            if (!blob || !window.AudioContext) return;
            let currentFile = true;
            cleanup(() => { currentFile = false; });
            let context;
            try {
                context = new AudioContext();
                const decoded = await context.decodeAudioData(await blob.arrayBuffer());
                if (!currentFile) return;
                duration.value = decoded.duration;
                const samples = decoded.getChannelData(0);
                const segments = bars.value.length;
                const peaks = Array.from({ length: segments }, (_, index) => {
                    const start = Math.floor(samples.length * index / segments);
                    const end = Math.floor(samples.length * (index + 1) / segments);
                    let sum = 0;
                    for (let cursor = start; cursor < end; cursor++) sum += samples[cursor] ** 2;
                    return Math.sqrt(sum / Math.max(1, end - start));
                });
                const max = Math.max(...peaks, 0.06);
                bars.value = peaks.map(peak => Math.max(0.12, peak / max));
            } catch {
                // The native player can play formats that Web Audio cannot decode.
            } finally { await context?.close().catch(() => {}); }
        }, { immediate: true });

        function sync() {
            if (!audio.value) return;
            playing.value = !audio.value.paused;
            current.value = audio.value.currentTime;
            if (Number.isFinite(audio.value.duration)) duration.value = audio.value.duration;
        }

        function toggle() {
            if (!audio.value) return;
            if (audio.value.paused) void audio.value.play().catch(() => {});
            else audio.value.pause();
        }

        function seek(event) {
            if (!audio.value || !duration.value) return;
            audio.value.currentTime = Number(event.target.value);
            sync();
        }

        const time = value => Math.floor(value / 60) + ":" + String(Math.floor(value) % 60).padStart(2, "0");
        return { audio, playing, current, duration, wave, bars: Vue.computed(() => Array.from({length: count.value}, (_, i) => Math.max(...bars.value.slice(Math.floor(i*42/count.value), Math.floor((i+1)*42/count.value))))), sync, seek, toggle, time };
    },
    template: `<div class="chat-voice">
        <audio ref="audio" :src="src" preload="metadata" @error="$emit('failed')" @timeupdate="sync"
            @durationchange="sync" @play="sync" @pause="sync" @ended="sync"></audio>
        <button type="button" class="chat-icon-btn chat-file-download"
            :aria-label="playing ? 'Пауза' : 'Воспроизвести голосовое'" :disabled="!src" @click="toggle">
            <material-icon :name="playing ? 'PauseOutlined' : 'PlayArrowOutlined'" :size="21"></material-icon></button>
        <div class="chat-wave-content">
            <div class="chat-wave" ref="wave">
                <span v-for="(bar, index) in bars" :key="index" :class="{ 'chat-wave-played': duration && index / bars.length <= current / duration }"
                    :style="{ height: (4 + bar * 25) + 'px' }"></span>
                <input type="range" min="0" :max="duration || 0" step="0.05" :value="current" :disabled="!duration"
                    aria-label="Позиция в голосовом сообщении" @input="seek">
            </div>
            <small>{{ time(playing || current ? current : duration) }}</small>
        </div>
    </div>`
};
