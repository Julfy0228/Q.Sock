import IconButton from "../../components/IconButton.js";
export default {
    components:{IconButton}, props:{lib:Object}, emits:["expand"],
    setup(props){return {s:props.lib.state};},
    template:`<section class="media-mini" aria-label="Мини-плеер">
        <input type="range" min="0" :max="s.duration||1" :value="s.progress" step="0.1" aria-label="Позиция" @input="lib.seek($event.target.value)">
        <icon-button icon="SkipPreviousOutlined" label="Предыдущая" @click="lib.step(-1)"></icon-button>
        <icon-button :icon="s.loadingAudio?'CloseOutlined':s.playing?'PauseOutlined':'PlayArrowOutlined'" :label="s.loadingAudio?'Отменить загрузку':s.playing?'Пауза':'Играть'" @click="lib.toggle"></icon-button>
        <icon-button icon="SkipNextOutlined" label="Следующая" @click="lib.step(1)"></icon-button>
        <button class="media-meta" @click="$emit('expand')"><b>{{s.current.title}}</b><small>{{s.loadingAudio?'Загрузка…':s.current.artist}}</small></button>
        <icon-button icon="CloseOutlined" label="Закрыть плеер" @click="lib.close"></icon-button>
    </section>`
};
