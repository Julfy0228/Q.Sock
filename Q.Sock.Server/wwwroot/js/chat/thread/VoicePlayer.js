import { waveformSize, waveformPeaks, compressWaveform, audioTime } from "./voice-waveform.js";

export default {
    props: { src: String, blob: Blob },
    emits: ["failed"],
    setup(props) {
        const audio=Vue.ref(null), wave=Vue.ref(null), playing=Vue.ref(false);
        const current=Vue.ref(0), duration=Vue.ref(0), count=Vue.ref(42), rate=Vue.ref(1);
        const peaks=Vue.ref(Array(waveformSize).fill(.15));
        const bars=Vue.computed(()=>compressWaveform(peaks.value,count.value));
        const progress=Vue.computed(()=>duration.value>0?Math.min(1,Math.max(0,current.value/duration.value)):0);
        const clipId="voice-progress-"+Vue.useId();
        let observer;
        Vue.onMounted(()=>{
            if(typeof ResizeObserver==="undefined")return;
            observer=new ResizeObserver(([entry])=>{count.value=Math.max(8,Math.min(waveformSize,Math.floor(entry.contentRect.width/4)));});
            observer.observe(wave.value);
        });
        Vue.onBeforeUnmount(()=>{observer?.disconnect();audio.value?.pause();});
        Vue.watch(()=>props.src,()=>{playing.value=false;current.value=duration.value=0;});
        Vue.watch(()=>props.blob,async(blob,_,cleanup)=>{
            peaks.value=Array(waveformSize).fill(.15);
            const Audio=window.AudioContext||window.webkitAudioContext;
            if(!blob||!Audio)return;
            let alive=true, context;
            cleanup(()=>{alive=false;});
            try{
                context=new Audio();
                const decoded=await context.decodeAudioData(await blob.arrayBuffer());
                if(!alive)return;
                duration.value=decoded.duration;
                peaks.value=waveformPeaks(Array.from({length:decoded.numberOfChannels},(_,i)=>decoded.getChannelData(i)));
            }catch{/* Native playback remains available. */}
            finally{await context?.close().catch(()=>{});}
        },{immediate:true});
        function sync(){
            const player=audio.value;if(!player)return;
            playing.value=!player.paused;current.value=player.currentTime;
            if(Number.isFinite(player.duration))duration.value=player.duration;
        }
        async function toggle(){
            if(!audio.value)return;
            if(audio.value.paused){try{await audio.value.play();}catch{}}
            else audio.value.pause();
        }
        function seek(event){if(audio.value&&duration.value>0){audio.value.currentTime=Number(event.target.value);sync();}}
        function changeRate(){const rates=[1,1.5,2];rate.value=rates[(rates.indexOf(rate.value)+1)%rates.length];if(audio.value)audio.value.playbackRate=rate.value;}
        const barPath=Vue.computed(()=>bars.value.map((bar,i)=>{
            const x=(i+.5)*256/bars.value.length, height=3+bar*21;
            return "M"+x.toFixed(2)+" "+((28-height)/2).toFixed(2)+"v"+height.toFixed(2);
        }).join(" "));
        return {audio,wave,playing,current,duration,rate,progress,clipId,barPath,sync,toggle,seek,changeRate,time:audioTime};
    },
    template:`<div class="chat-voice">
        <audio ref="audio" :src="src" preload="metadata" @error="$emit('failed')" @timeupdate="sync" @durationchange="sync" @play="sync" @pause="sync" @ended="sync"></audio>
        <button type="button" class="chat-icon-btn chat-file-download voice-play" :aria-label="playing?'Пауза':'Воспроизвести голосовое'" :disabled="!src" @click="toggle"><material-icon :name="playing?'PauseOutlined':'PlayArrowOutlined'" :size="23"></material-icon></button>
        <div class="chat-wave-content"><div class="chat-wave" ref="wave">
            <svg viewBox="0 0 256 28" preserveAspectRatio="none" aria-hidden="true">
                <defs><clipPath :id="clipId"><rect width="0" :width="256*progress" height="28"></rect></clipPath></defs>
                <path :d="barPath" class="voice-wave-unplayed"></path><path :d="barPath" class="voice-wave-played" :clip-path="'url(#'+clipId+')'"></path>
            </svg>
            <input type="range" min="0" :max="duration||0" step="0.05" :value="current" :disabled="!duration" aria-label="Позиция в голосовом сообщении" @input="seek">
        </div><div class="voice-footer"><small>{{time(current)}} / {{time(duration)}}</small><button type="button" class="voice-rate" :aria-label="'Скорость воспроизведения '+rate+'; изменить'" @click="changeRate">{{rate}}×</button></div></div>
    </div>`
};
