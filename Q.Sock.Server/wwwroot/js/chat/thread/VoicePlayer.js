import { waveformSize, waveformPeaks, compressWaveform, audioTime, waveformPaths } from "./voice-waveform.js";
import { pcmWave } from "./voice-wav.js";

export default {
    props: { src: String, blob: Blob },
    emits: ["failed"],
    setup(props, { emit }) {
        const audio=Vue.ref(null), wave=Vue.ref(null), playing=Vue.ref(false);
        const current=Vue.ref(0), duration=Vue.ref(0), count=Vue.ref(42), rate=Vue.ref(1);
        const peaks=Vue.ref(Array(waveformSize).fill(.15));
        const bars=Vue.computed(()=>compressWaveform(peaks.value,count.value));
        const progress=Vue.computed(()=>duration.value>0?Math.min(1,Math.max(0,current.value/duration.value)):0);
        const fallback = Vue.ref(null), recovering = Vue.ref(false);
        const playbackSource = Vue.computed(() => fallback.value || props.src);
        let observer, decodeTask, generation = 0, triedFallback = false, wantsPlayback = false, resumePosition = null;

        function resetFallback() {
            generation++;
            if (fallback.value) URL.revokeObjectURL(fallback.value);
            fallback.value = null;
            recovering.value = triedFallback = wantsPlayback = false;
            resumePosition = null;
            decodeTask = null;
        }

        async function decode(blob) {
            if (decodeTask?.blob === blob) return decodeTask.promise;
            const Audio = window.AudioContext || window.webkitAudioContext;
            if (!Audio || !blob) throw new Error("Audio decoding unavailable");
            const context = new Audio();
            const task = { blob, promise: (async () => {
                try { return await context.decodeAudioData(await blob.arrayBuffer()); }
                finally { await context.close().catch(() => {}); }
            })() };
            decodeTask = task;
            try { return await task.promise; }
            finally { if (decodeTask === task) decodeTask = null; }
        }
        Vue.onMounted(()=>{
            if(typeof ResizeObserver==="undefined")return;
            observer=new ResizeObserver(([entry])=>{count.value=Math.max(8,Math.min(waveformSize,Math.floor(entry.contentRect.width/4)));});
            observer.observe(wave.value);
        });
        Vue.onBeforeUnmount(()=>{observer?.disconnect();audio.value?.pause();resetFallback();});
        Vue.watch(()=>props.src,()=>{resetFallback();playing.value=false;current.value=duration.value=0;});
        Vue.watch(()=>props.blob,async(blob,_,cleanup)=>{
            peaks.value=Array(waveformSize).fill(.15);
            const Audio=window.AudioContext||window.webkitAudioContext;
            if(!blob||!Audio)return;
            let alive=true;
            cleanup(()=>{alive=false;});
            try{
                const decoded=await decode(blob);
                if(!alive)return;
                duration.value=decoded.duration;
                peaks.value=waveformPeaks(Array.from({length:decoded.numberOfChannels},(_,i)=>decoded.getChannelData(i)));
            } catch (error) {
                if (alive) emit("failed", { source: "waveform", errorName: error.name, terminal: false });
            }

        },{immediate:true});
        function sync(){
            const player=audio.value;if(!player)return;
            playing.value=!player.paused;current.value=player.currentTime;
            if(Number.isFinite(player.duration))duration.value=player.duration;
        }
        async function recover(player, details) {
            if (recovering.value) return;
            if (triedFallback || !props.blob) {
                wantsPlayback = false;
                emit("failed", { ...details, terminal: true });
                return;
            }
            triedFallback = recovering.value = true;
            const attempt = generation;
            resumePosition = player.currentTime || current.value;
            emit("failed", { ...details, terminal: false, fallback: "wav" });
            try {
                const decoded = await decode(props.blob);
                if (generation !== attempt) return;
                fallback.value = URL.createObjectURL(pcmWave(decoded));
                duration.value = decoded.duration;
            } catch (error) {
                if (generation === attempt) {
                    wantsPlayback = false;
                    emit("failed", { source: "audio.fallback", errorName: error.name, terminal: true });
                }
            } finally {
                if (generation === attempt) recovering.value = false;
            }
        }
        function mediaError(event) {
            const player = event.target;
            if (!player.error || player.error.code === 1) return;
            void recover(player, {
                source: "audio.error", code: player.error.code, message: player.error.message,
                readyState: player.readyState, networkState: player.networkState
            });
        }
        function metadata() {
            const player = audio.value;
            if (!player) return;
            player.playbackRate = rate.value;
            if (fallback.value && resumePosition !== null) {
                player.currentTime = Math.min(resumePosition, player.duration || 0);
                resumePosition = null;
                if (wantsPlayback) void play(player);
            }
            sync();
        }
        async function play(player) {
            const source = playbackSource.value;
            try { await player.play(); }
            catch (error) {
                if (audio.value !== player || source !== playbackSource.value || error.name === "AbortError") return;
                if (player.error || error.name === "NotSupportedError") {
                    void recover(player, { source: "audio.play", errorName: error.name,
                        code: player.error?.code, message: player.error?.message,
                        readyState: player.readyState, networkState: player.networkState });
                } else {
                    wantsPlayback = false;
                    emit("failed", { source: "audio.play", errorName: error.name, terminal: false });
                }
            }
        }
        async function toggle() {
            const player = audio.value;
            if (!player || recovering.value) return;
            wantsPlayback = player.paused;
            if (!wantsPlayback) player.pause();
            else await play(player);
        }
        function ended() { wantsPlayback = false; sync(); }
        function seek(event){if(audio.value&&duration.value>0){audio.value.currentTime=Number(event.target.value);sync();}}
        function changeRate(){const rates=[1,1.5,2];rate.value=rates[(rates.indexOf(rate.value)+1)%rates.length];if(audio.value)audio.value.playbackRate=rate.value;}
        const paths=Vue.computed(()=>waveformPaths(bars.value,progress.value));
        return {audio,wave,playing,current,duration,rate,paths,sync,toggle,seek,changeRate,mediaError,metadata,ended,playbackSource,recovering,time:audioTime};
    },
    template:`<div class="chat-voice">
        <audio v-if="playbackSource" ref="audio" :src="playbackSource" preload="metadata" @loadedmetadata="metadata" @error="mediaError" @timeupdate="sync" @seeked="sync" @durationchange="sync" @play="sync" @pause="sync" @ended="ended"></audio>
        <button type="button" class="chat-icon-btn chat-file-download voice-play" :aria-label="playing?'Пауза':'Воспроизвести голосовое'" :disabled="!playbackSource || recovering" @click="toggle"><material-icon :name="playing?'PauseOutlined':'PlayArrowOutlined'" :size="23"></material-icon></button>
        <div class="chat-wave-content"><div class="chat-wave" ref="wave">
            <svg viewBox="0 0 256 28" preserveAspectRatio="none" aria-hidden="true">
                <path :d="paths.unplayed" class="voice-wave-unplayed"></path><path :d="paths.played" class="voice-wave-played"></path>
            </svg>
            <input type="range" min="0" :max="duration||0" step="0.05" :value="current" :disabled="!duration" aria-label="Позиция в голосовом сообщении" @input="seek">
        </div><div class="voice-footer"><small>{{time(current)}} / {{time(duration)}}</small><button type="button" class="voice-rate" :aria-label="'Скорость воспроизведения '+rate+'; изменить'" @click="changeRate">{{rate}}×</button></div></div>
    </div>`
};
