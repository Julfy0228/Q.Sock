import IconButton from "../../components/IconButton.js";
import SearchBox from "../../components/SearchBox.js";
export default {
    components:{IconButton,SearchBox},props:{lib:Object,mobile:Boolean},emits:["back"],
    setup(props) {
        const s=props.lib.state;
        return {s,clock:t=>Math.floor(t/60)+":"+String(Math.floor(t%60)).padStart(2,"0")};
    },
    template:`<main class="chat-main media-panel">
        <header class="chat-main-head">
            <icon-button v-if="mobile" icon="ArrowBackOutlined" label="Назад" @click="$emit('back')"></icon-button>
            <div class="chat-title"><h2>{{lib.title}}</h2></div>
            <icon-button v-if="lib.selected?.mine" icon="EditOutlined" label="Изменить плейлист" @click="lib.edit('list',lib.selected)"></icon-button>
            <icon-button v-if="lib.selected?.public" icon="ShareOutlined" label="Поделиться плейлистом" @click="lib.edit('share')"></icon-button>
            <icon-button icon="CloudUploadOutlined" label="Загрузить MP3" @click="lib.edit('upload')"></icon-button>
            <icon-button :icon="s.sync?'StopOutlined':'GroupOutlined'" :active="!!s.sync" :label="s.sync?'Отключиться':'Слушать вместе'" @click="s.sync?lib.stopSync():lib.edit('sync')"></icon-button>
        </header>
        <div class="media-scroll">
            <div v-if="s.current" class="media-now">
                <button class="media-play" @click="lib.toggle"><material-icon :name="s.playing?'PauseOutlined':'PlayArrowOutlined'" :size="30"></material-icon></button>
                <div class="media-meta"><b>{{s.current.title}}</b><small>{{s.current.artist}} · {{clock(s.progress)}} / {{clock(s.duration)}}</small></div>
                <icon-button icon="SkipNextOutlined" label="Следующая запись" @click="lib.step(1)"></icon-button>
                <icon-button icon="ShuffleOutlined" label="Перемешать" :active="s.shuffle" @click="s.shuffle=!s.shuffle"></icon-button>
                <icon-button icon="RepeatOutlined" label="Повтор" :active="s.repeat" @click="s.repeat=!s.repeat"></icon-button>
                <icon-button icon="MusicNoteOutlined" label="Установить трек в статус" @click="lib.status"></icon-button>
                <input type="range" aria-label="Громкость" v-model.number="s.volume" min="0" max="1" step=".01">
                <input class="media-time" type="range" min="0" :max="s.duration||1" step=".1" :value="s.progress" aria-label="Перемотка" @input="lib.seek($event.target.value)">
            </div>
            <form class="media-search" @submit.prevent="lib.load(false,true)">
                <search-box action label="Найти запись"><input class="input" type="search" v-model="s.q" placeholder="Найти трек или исполнителя" maxlength="100" @search="!s.q && lib.load()"></search-box>
            </form>
            <p class="text-muted" v-if="s.list==='library'">Поиск по серверу<span v-if="s.sources?.length"> и {{s.sources.join(', ')}}. При поиске запрос отправляется на эти сайты с устройства.</span></p>
            <p v-if="s.sync">{{s.sync.guest?'Слушаете вместе':'Вы ведущий'}}</p>
            <p v-if="s.blocked.length" class="text-muted">Недоступны из браузера: {{s.blocked.join(', ')}}</p>
            <p v-if="s.error" role="alert" class="chat-danger">{{s.error}}</p>
            <p v-if="s.info" role="status">{{s.info}}</p>
            <div v-for="t in lib.visible" :key="t.id" class="media-row" :class="{'is-playing':s.current?.id===t.id}">
                <button class="media-pick" @click="s.current?.id===t.id?lib.toggle():lib.play(t)">
                    <span class="media-play"><material-icon :name="s.playing&&s.current?.id===t.id?'PauseOutlined':'PlayArrowOutlined'" :size="23"></material-icon></span>
                    <span class="media-meta"><b>{{t.title}}</b><small>{{t.artist}}<template v-if="t.source"> · {{t.source}}</template></small></span>
                </button>
                <small v-if="t.duration">{{clock(t.duration)}}</small>
                <icon-button :icon="t.saved?'FavoriteOutlined':'FavoriteBorderOutlined'" :label="t.saved?'Убрать из моей музыки':'Добавить в мою музыку'" @click="lib.save(t,'saved',!t.saved)"></icon-button>
                <icon-button v-if="!t.url" icon="PlaylistAddOutlined" label="В плейлист" @click="lib.edit('add',t)"></icon-button>
                <icon-button v-if="lib.selected?.mine" icon="RemoveOutlined" label="Убрать запись" @click="lib.save(t,s.list,false)"></icon-button>
                <icon-button v-if="!t.url" icon="ShareOutlined" label="Отправить в чат" @click="lib.edit('share',t)"></icon-button>
            </div>
            <p v-if="s.busy" role="status">Загрузка…</p>
            <p v-else-if="!lib.visible.length && !s.error" class="text-muted">{{s.q?'Ничего не найдено':'Здесь пока нет записей'}}</p>
            <button v-if="s.more && !s.busy" class="btn" @click="lib.load(true)"><material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Показать ещё</button>
        </div>
    </main>`
};
