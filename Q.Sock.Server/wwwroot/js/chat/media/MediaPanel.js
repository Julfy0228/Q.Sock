import UiTree from "../modules/UiTree.js";
import IconButton from "../../components/IconButton.js";
import TrackArt from "./TrackArt.js";
import SearchBox from "../../components/SearchBox.js";
export default {
    components:{UiTree,IconButton,SearchBox,TrackArt},props:{lib:Object,mobile:Boolean},emits:["back"],
    setup(props) {
        const s=props.lib.state;
        return {s,clock:t=>Math.floor(t/60)+":"+String(Math.floor(t%60)).padStart(2,"0")};
    },
    template:`<main class="chat-main media-panel">
        <ui-tree :node="s.entry.ui" :scope="lib.scope" @dispatch="lib.dispatch">
            <template #Toolbar>
        <header class="chat-main-head">
            <icon-button v-if="mobile" icon="ArrowBackOutlined" label="Назад" @click="$emit('back')"></icon-button>
            <div class="chat-title"><h2>{{lib.title}}</h2></div>
            <icon-button v-if="lib.selected?.mine&&!lib.selected?.subscription" icon="EditOutlined" label="Изменить плейлист" @click="lib.edit('list',lib.selected)"></icon-button>
            <icon-button v-if="lib.selected?.public" icon="ShareOutlined" label="Поделиться плейлистом" @click="lib.edit('share')"></icon-button>
            <icon-button v-if="lib.selected?.subscription" icon="RefreshOutlined" label="Обновить подписку" @click="s.target=lib.selected;lib.subscription('','refresh')"></icon-button>
            <icon-button v-if="lib.selected?.subscription" icon="DeleteOutlineOutlined" label="Отписаться" @click="lib.edit('unsubscribe',lib.selected)"></icon-button>
            <icon-button v-if="s.connections?.length" icon="SettingsOutlined" label="Мои подключения" @click="lib.edit('accounts')"></icon-button>
            <icon-button icon="CloudUploadOutlined" label="Загрузить аудио" @click="lib.edit('upload')"></icon-button>
        </header>
            </template>
            <template #Artwork><track-art :lib="lib" :item="s.current"></track-art></template>
            <template #Search>
            <form class="media-search" @submit.prevent="lib.load(false,true)">
                <search-box action label="Найти запись"><input class="input" type="search" v-model="s.q" placeholder="Найти трек или исполнителя" maxlength="100" @search="!s.q && lib.load()"></search-box>
            </form>
            </template>
            <template #Results>
            <p class="text-muted" v-if="s.list==='library'">Поиск по серверу<template v-if="s.providers.length"> и {{s.providers.join(', ')}}. Сердечко сохраняет трек в общую библиотеку и в избранное.</template><span v-if="s.sources?.length"> и {{s.sources.join(', ')}}. При поиске запрос отправляется на эти сайты с устройства.</span></p>
            <p v-if="s.blocked.length" class="text-muted">Не ответили: {{s.blocked.join(', ')}}</p>
            <p v-if="s.error" role="alert" class="chat-danger">{{s.error}}</p>
            <div class="admin-actions" v-if="s.error && s.failedTrack?.externalUrl?.startsWith('https://')">
                <button class="btn" type="button" @click="lib.alternatives"><material-icon name="SearchOutlined" :size="18"></material-icon>Найти другие версии</button>
                <a class="btn" :href="s.failedTrack.externalUrl" target="_blank" rel="noopener noreferrer"><material-icon name="PlayArrowOutlined" :size="18"></material-icon>Открыть на {{s.failedTrack.source}}</a>
            </div>
            <p v-if="s.info" role="status">{{s.info}}</p>
            <div v-for="t in lib.visible" :key="t.id" class="media-row" :style="{'--tint':/^#[a-f0-9]{6}$/i.test(t.color)&&t.importKey?t.color:'transparent'}" :class="{'is-playing':s.current?.id===t.id}">
                <button class="media-pick" @click="s.current?.id===t.id?lib.toggle():lib.play(t)">
                    <track-art :lib="lib" :item="t"></track-art><span class="media-play"><material-icon :name="s.loadingAudio&&s.current?.id===t.id?'CloseOutlined':s.playing&&s.current?.id===t.id?'PauseOutlined':'PlayArrowOutlined'" :size="23"></material-icon></span>
                    <span class="media-meta"><b>{{t.title}}</b><small>{{t.artist}}<template v-if="t.source"> · {{t.source}}</template></small></span>
                </button>
                <small class="media-duration">{{t.duration?clock(t.duration):"–:––"}}</small>
                <small v-if="s.importing===t" role="status">Сохранение…</small>
                <icon-button :disabled="s.sending" :icon="t.saved?'FavoriteOutlined':'FavoriteBorderOutlined'" :label="t.saved?'Убрать из избранного':t.importKey?'Добавить в избранное и общую библиотеку':'Добавить в избранное'" @click="lib.save(t,'saved',!t.saved)"></icon-button>
                <icon-button v-if="!t.url&&!t.importKey" v-show="t.saved" icon="PlaylistAddOutlined" label="В плейлист" @click="lib.edit('add',t)"></icon-button>
                <icon-button v-if="lib.selected?.mine&&!lib.selected?.subscription" icon="RemoveOutlined" label="Убрать запись" @click="lib.save(t,s.list,false)"></icon-button>
                <icon-button v-if="!t.url&&!t.importKey" icon="ShareOutlined" label="Отправить в чат" @click="lib.edit('share',t)"></icon-button>
            </div>
            <p v-if="s.busy" role="status">{{s.pending.length?'Ищем в '+s.pending.join(', ')+'…':'Загрузка…'}}</p>
            <p v-else-if="!lib.visible.length && !s.error" class="text-muted">{{s.q?'Ничего не найдено':'Здесь пока нет записей'}}</p>
            <button v-if="s.more && !s.busy" class="btn" @click="lib.load(true)"><material-icon name="ExpandMoreOutlined" :size="18"></material-icon>Показать ещё</button>
            </template>
        </ui-tree>
    </main>`
};
