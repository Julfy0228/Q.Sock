import { directCallStatus } from "./call-state.js";
import ChatAvatar from "../components/ChatAvatar.js";
import AudioControls from "./AudioControls.js";
import CallAvatar from "./CallAvatar.js";
import ScreenShareAudioControls from "./ScreenShareAudioControls.js";
import { shareFrameRates, shareQualities } from "./useCall.js";
import IconButton from "../../components/IconButton.js";
import SelectField from "../../components/SelectField.js";
import TrackVideo from "./TrackVideo.js";

export default {
    components: { ChatAvatar, AudioControls, CallAvatar, IconButton, ScreenShareAudioControls, SelectField, TrackVideo },
    props: { people: Array, media: Object, profiles: Object, me: Object },
    setup(props) {
        const direct = Vue.computed(()=>props.media.active?.chat?.type==="direct");
        const peerPerson = Vue.computed(()=>props.people.find(person=>!person.local));
        const peer = Vue.computed(()=>!!peerPerson.value);
        const voiceOnly = Vue.computed(()=>direct.value&&!props.people.some(person=>person.camera?.attach||person.screen?.attach));
        const answeredAt=Vue.ref(null), now=Vue.ref(Date.now());
        // useCall owns the timestamp so minimizing the stage doesn't reset the elapsed time.
        Vue.watch(()=>[props.media.active?.call.id,peer.value],([id,connected],previous)=>{
            if(id!==previous?.[0]) answeredAt.value=props.media.answeredAt??null;
            if(connected&&answeredAt.value==null)answeredAt.value=props.media.answeredAt??Date.now();
        },{immediate:true});
        const directStatus=Vue.computed(()=>directCallStatus(props.media.phase,peer.value,props.media.answeredAt??answeredAt.value,now.value));
        let clock;
        const stage = Vue.ref(null);
        const grid = Vue.ref(null);
        const area = Vue.shallowRef({width:0,height:0});
        const expanded = Vue.ref(null);
        const expandedId = Vue.computed(() => props.people.some(person => person.id === expanded.value) ? expanded.value : null);
        const activeTile = Vue.ref(null);
        const swaps = Vue.reactive({});
        const hideMini = Vue.reactive({});
        const settings = Vue.ref(null);
        const gridLayout = Vue.computed(() => {
            if (expandedId.value || voiceOnly.value) return {};
            const {width, height} = area.value;
            const count = props.people.length;
            let fit = {columns:1, size:0};
            for (let columns = 1; columns <= count; columns++) {
                const rows = Math.ceil(count / columns);
                const size = Math.floor(Math.min((width-8*(columns-1))/columns,
                    (height-8*(rows-1))/rows*1.6));
                if (size > fit.size) fit = { columns, size };
            }
            return fit.size > 0 ? {gridTemplateColumns:"repeat(" + fit.columns + "," + fit.size + "px)"} : {};
        });
        let observer;
        const idle = Vue.ref(false);
        let timer;
        function wake() {
            idle.value = false;
            clearTimeout(timer);
            timer = setTimeout(() => idle.value = true, 2200);
        }
        function toggleTile(id) {
            expanded.value = expandedId.value === id ? null : id;
            activeTile.value = id;
            settings.value = null;
            wake();
        }
        function closeTileOverlay(event) {
            if (settings.value) settings.value = null;
            else if (expandedId.value) toggleTile(expandedId.value);
            else return;
            event.preventDefault();
            event.stopPropagation();
        }
        function nameOf(person) {
            return person.local ? props.me?.displayName || props.me?.userName || person.name : props.profiles[person.userId]?.name || person.name;
        }
        Vue.onMounted(() => {
            document.addEventListener("fullscreenchange", wake);
            observer = new ResizeObserver(([entry]) => { area.value = entry.contentRect; });
            observer.observe(grid.value);
            clock=setInterval(()=>now.value=Date.now(),1000);
            wake();
        });
        Vue.onUnmounted(() => { clearTimeout(timer); clearInterval(clock); observer?.disconnect(); document.removeEventListener("fullscreenchange",wake); });
        function fullscreen() {
            if (document.fullscreenElement) void document.exitFullscreen();
            else if (stage.value?.requestFullscreen) void stage.value.requestFullscreen().catch(() => {});
        }
        return { direct, voiceOnly, directStatus, peerPerson, stage, grid, gridLayout, shareQualities, shareFrameRates, expandedId, activeTile, swaps, hideMini,
            settings, fullscreen, idle, wake, toggleTile, closeTileOverlay, nameOf };
    },
    template: `<section class="call-stage" ref="stage" :class="{idle, 'direct-call-stage':direct, 'direct-call-voice':voiceOnly}" @pointermove="wake" @pointerdown="wake"
        @focusin="wake" @keydown="wake" @keydown.esc="closeTileOverlay">
        <div v-if="direct" class="direct-call-heading" role="status"><chat-avatar :chat="media.active.chat" :size="voiceOnly?112:40" decorative></chat-avatar><div><h2>{{media.active.chat.name}}</h2><p>{{directStatus}}</p></div><label v-if="voiceOnly && peerPerson" class="direct-call-volume">Громкость <input type="range" min="0" max="100" :value="media.volume(peerPerson.userId,'voice')" @input="media.setVolume(peerPerson.userId,'voice',Number($event.target.value))"></label></div>
        <div v-show="!voiceOnly" ref="grid" class="call-grid" :style="gridLayout" :class="{ 'call-expanded': !!expandedId }">
            <article v-for="person in people" v-show="!expandedId || expandedId === person.id" :key="person.id"
                class="call-tile" :class="{ 'call-speaking': person.speaking && !person.muted,
                    'call-tile-media': person.camera.attach || person.screen.attach,
                    'call-tile-awake': !idle && activeTile === person.id }"
                @pointermove="activeTile = person.id" @pointerdown="activeTile = person.id"
                @contextmenu.prevent="!person.local && (settings = settings === person.id ? null : person.id)">
                <track-video v-if="person.screen.attach || person.camera.attach"
                    :track="person.screen.attach && (!swaps[person.id] || !person.camera.attach) ? person.screen : person.camera"></track-video>
                <call-avatar v-else :id="person.userId"
                    :name="nameOf(person)"
                    :version="person.local ? me?.avatarVersion : profiles[person.userId]?.avatarVersion"></call-avatar>
                <button type="button" class="call-tile-target" :aria-label="'Развернуть или свернуть карточку: ' + nameOf(person)"
                    :aria-pressed="expandedId === person.id" @click="toggleTile(person.id)"></button>
                <div v-if="person.screen.attach && person.camera.attach && !hideMini[person.id]" class="call-mini"><button type="button"
                    aria-label="Поменять камеру и демонстрацию местами" @click="swaps[person.id] = !swaps[person.id]">
                    <track-video :track="swaps[person.id] ? person.screen : person.camera"></track-video></button><icon-button class="mini-hide" icon="RemoveOutlined" label="Скрыть миниатюру" @click="hideMini[person.id] = true"></icon-button></div>
                <div class="call-tile-tools">
                    <icon-button v-if="person.screen.attach && person.camera.attach && hideMini[person.id]" icon="PictureInPictureAltOutlined"
                        :label="hideMini[person.id] ? 'Показать миниатюру' : 'Скрыть миниатюру'" @click="hideMini[person.id] = !hideMini[person.id]"></icon-button>
                    <icon-button v-if="!person.local" icon="MoreVertOutlined" :label="media.active?.canModerateAudio ? 'Настройки участника' : 'Громкость участника'"
                        @click="settings = settings === person.id ? null : person.id"></icon-button>
                </div>
                <div v-if="settings === person.id" class="chat-flyout call-volume">
                    <label v-for="[kind, label] in [['voice','Голос'], ['screen','Демонстрация']]" :key="kind">{{ label }}
                        <input type="range" min="0" max="100" :value="media.volume(person.userId, kind)"
                            @input="media.setVolume(person.userId, kind, Number($event.target.value))">
                        {{ media.volume(person.userId, kind) }}%</label>
                    <div v-if="media.active?.canModerateAudio" class="call-moderation">
                        <button v-if="!person.soundLocked" type="button" class="chat-list-row" :class="{ 'chat-danger': !person.microphoneLocked }"
                            :disabled="media.busy.has('moderate:' + person.userId)"
                            @click="media.moderateAudio(person.userId, person.microphoneLocked ? 'allow-mic' : 'mute')">
                            <material-icon :name="person.microphoneLocked ? 'MicOutlined' : 'MicOffOutlined'" :size="18"></material-icon>
                            {{ person.microphoneLocked ? 'Разрешить микрофон' : 'Отключить микрофон' }}
                        </button>
                        <button type="button" class="chat-list-row" :class="{ 'chat-danger': !person.soundLocked }"
                            :disabled="media.busy.has('moderate:' + person.userId)"
                            @click="media.moderateAudio(person.userId, person.soundLocked ? 'allow-sound' : 'deafen')">
                            <material-icon :name="person.soundLocked ? 'HeadsetOutlined' : 'HeadsetOffOutlined'" :size="18"></material-icon>
                            {{ person.soundLocked ? 'Разрешить звук' : 'Отключить звук' }}
                        </button>
                    </div>
                </div>
                <div class="call-tile-name"><strong>{{ nameOf(person) }}</strong>
                    <material-icon v-if="person.deaf || person.muted" :name="person.deaf ? 'HeadsetOffOutlined' : 'MicOffOutlined'" :size="16"
                        :class="{ 'chat-danger': person.deaf ? person.soundLocked : person.microphoneLocked }"
                        :title="person.soundLocked ? 'Звук отключён модератором' : person.microphoneLocked && !person.deaf ? 'Микрофон отключён модератором' : null"></material-icon>
                    <material-icon v-if="person.camera.attach" name="VideocamOutlined" :size="16"></material-icon>
                    <material-icon v-if="person.screen.attach" name="ScreenShareOutlined" :size="16"></material-icon>
                </div>
            </article>
        </div>
        <div class="call-controls">
            <audio-controls :media="media"></audio-controls>
            <icon-button :icon="media.camera ? 'VideocamOutlined' : 'VideocamOffOutlined'" label="Камера" :active="media.camera" :aria-pressed="media.camera" :disabled="media.busy.has('camera')" @click="media.toggle('camera')"></icon-button>
            <icon-button icon="ScreenShareOutlined" label="Демонстрация экрана" :active="media.screen" :aria-pressed="media.screen" :disabled="media.busy.has('screen')" @click="media.toggle('screen')"></icon-button>
            <screen-share-audio-controls :media="media"></screen-share-audio-controls>
            <select-field v-if="media.screen" class="share-quality" compact label="Качество демонстрации" :model-value="media.quality" @update:model-value="media.setShareOption('quality', $event)">
                <option v-for="height in shareQualities" :key="height" :value="String(height)">{{height}}p</option>
            </select-field>
            <select-field v-if="media.screen" class="share-quality share-frame-rate" compact label="Частота кадров демонстрации"
                :model-value="media.frameRate" @update:model-value="media.setShareOption('frameRate', $event)">
                <option v-for="fps in shareFrameRates" :key="fps" :value="String(fps)">{{fps}} FPS</option>
            </select-field>
            <icon-button icon="FullscreenOutlined" label="Полноэкранный режим" @click="fullscreen"></icon-button>
            <icon-button icon="CallEndOutlined" :label="direct?'Завершить звонок':'Отключиться'" danger :disabled="media.busy.has('hangup')" @click="media.hangup()"></icon-button>
        </div>
    </section>`
};
