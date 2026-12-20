import IconButton from "../../components/IconButton.js";
import TrackArt from "./TrackArt.js";
import SearchBox from "../../components/SearchBox.js";
export default {
    components:{IconButton,SearchBox,TrackArt},props:{lib:Object,mobile:Boolean},emits:["back"],
    setup(props) {
        const s=props.lib.state;
        return {s,clock:t=>Math.floor(t/60)+":"+String(Math.floor(t%60)).padStart(2,"0")};
    },
    template:`<main class="chat-main media-panel">
        <header class="chat-main-head">
            <icon-button v-if="mobile" icon="ArrowBackOutlined" label="Назад" @click="$emit('back')"></icon-button>
            <div class="chat-title"><h2>{{lib.title}}</h2></div>
            <icon-button v-if="lib.selected?.mine&&!lib.selected?.subscription" icon="EditOutlined" label="Изменить плейлист" @click="lib.edit('list',lib.selected)"></icon-button>
            <icon-button v-if="lib.selected?.public" icon="ShareOutlined" label="Поделиться плейлистом" @click="lib.edit('share')"></icon-button>
            <icon-button v-if="lib.selected?.subscription" icon="RefreshOutlined" label="Обновить подписку" @click="s.target=lib.selected;lib.subscription('','refresh')"></icon-button>
            <icon-button v-if="lib.selected?.subscription" icon="DeleteOutlineOutlined" label="Отписаться" @click="lib.edit('unsubscribe',lib.selected)"></icon-button>
            <icon-button v-if="s.accounts" icon="SettingsOutlined" label="Мои подключения" @click="lib.edit('accounts')"></icon-button>
            <icon-button icon="CloudUploadOutlined" label="Загрузить аудио" @click="lib.edit('upload')"></icon-button>
        </header>
        <div class="media-scroll">
            <div v-if="s.current" class="media-now"><track-art :lib="lib" :item="s.current"></track-art>
                <button class="media-play" :aria-label="s.loadingAudio?'Отменить загрузку':s.playing?'Пауза':'Играть'" @click="lib.toggle"><material-icon :name="s.loadingAudio?'CloseOutlined':s.playing?'PauseOutlined':'PlayArrowOutlined'" :size="30"></material-icon></button>
                <div class="media-meta"><b>{{s.current.title}}</b><small>{{s.current.artist}} · <span v-if="s.loadingAudio" role="status">Загрузка…</span><template v-else>{{clock(s.progress)}} / {{clock(s.duration)}}</template></small></div>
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
            <p class="text-muted" v-if="s.list==='library'">Поиск по серверу<template v-if="s.providers.length"> и {{s.providers.join(', ')}}. Сердечко сохраняет трек в общую библиотеку и в «Мою музыку».</template><span v-if="s.sources?.length"> и {{s.sources.join(', ')}}. При поиске запрос отправляется на эти сайты с устройства.</span></p>
            <p v-if="s.blocked.length" class="text-muted">Не ответили: {{s.blocked.join(', ')}}</p>
            <p v-if="s.error" role="alert" class="chat-danger">{{s.error}}</p>
            <div class="admin-actions" v-if="s.error && s.failedTrack?.source==='YouTube'">
                <button class="btn" type="button" @click="lib.alternatives"><material-icon name="SearchOutlined" :size="18"></material-icon>Найти другие версии</button>
                <a class="btn" v-if="/^[A-Za-z0-9_-]{11}$/.test(s.failedTrack.videoId||'')" :href="'https://www.youtube.com/watch?v='+s.failedTrack.videoId" target="_blank" rel="noopener noreferrer"><material-icon name="PlayArrowOutlined" :size="18"></material-icon>Открыть на YouTube</a>
            </div>
            <p v-if="s.info" role="status">{{s.info}}</p>
            <div v-for="t in lib.visible" :key="t.id" class="media-row" :style="{'--tint':/^#[a-f0-9]{6}$/i.test(t.color)&&t.importKey?t.color:'transparent'}" :class="{'is-playing':s.current?.id===t.id}">
                <button class="media-pick" @click="s.current?.id===t.id?lib.toggle():lib.play(t)">
                    <track-art :lib="lib" :item="t"></track-art><span class="media-play"><material-icon :name="s.loadingAudio&&s.current?.id===t.id?'CloseOutlined':s.playing&&s.current?.id===t.id?'PauseOutlined':'PlayArrowOutlined'" :size="23"></material-icon></span>
                    <span class="media-meta"><b>{{t.title}}</b><small>{{t.artist}}<template v-if="t.source"> · {{t.source}}</template></small></span>
                </button>
                <small class="media-duration">{{t.duration?clock(t.duration):"–:––"}}</small>
                <small v-if="s.importing===t" role="status">Сохранение…</small>
                <icon-button :disabled="s.sending" :icon="t.saved?'FavoriteOutlined':'FavoriteBorderOutlined'" :label="t.saved?'Убрать из моей музыки':t.importKey?'Добавить в мою музыку и общую библиотеку':'Добавить в мою музыку'" @click="lib.save(t,'saved',!t.saved)"></icon-button>
                <icon-button v-if="!t.url&&!t.importKey" v-show="t.saved" icon="PlaylistAddOutlined" label="В плейлист" @click="lib.edit('add',t)"></icon-button>
                <icon-button v-if="lib.selected?.mine&&!lib.selected?.subscription" icon="RemoveOutlined" label="Убрать запись" @click="lib.save(t,s.list,false)"></icon-button>
                <icon-button v-if="!t.url&&!t.importKey" icon="ShareOutlined" label="Отправить в чат" @click="lib.edit('share',t)"></icon-button>
            </div>
            <p v-if="s.busy" role="status">{{s.pending.length?'Ищем в '+s.pending.join(', ')+'…':'Загрузка…'}}</p>
            <p v-else-if="!lib.visible.length && !s.error" class="text-muted">{{s.q?'Ничего не найдено':'Здесь пока нет записей'}}</p>
            <button v-if="s.more && !s.busy" class="btn" @click="lib.load(true)"><material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Показать ещё</button>
        </div>
    </main>`
};
