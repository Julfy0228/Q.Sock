import TrackArt from "./TrackArt.js";
export default {
    components:{TrackArt},props:{lib:Object},emits:["choose"],
    setup(props){
        const groups=Vue.computed(()=>[
            {id:"library",title:"Все записи",icon:"LibraryMusicOutlined"},
            {id:"saved",title:props.lib.state.savedTitle || "Избранное",icon:"FavoriteBorderOutlined"},
            {id:"recent",title:"Недавно слушали",icon:"HistoryOutlined"},
            ...props.lib.state.lists.filter(l=>!l.subscription)
        ]);
        return {groups};
    },
    template:`<nav class="chat-admin-nav" aria-label="Медиатека">
        <button v-for="group in groups" :key="group.id" class="chat-list-row" :aria-current="group.id===lib.state.list?'page':null"
            @click="$emit('choose',group.id)">
            <track-art v-if="!group.icon" :item="group" :lib="lib"></track-art><material-icon v-else :name="group.icon || (group.public?'QueueMusicOutlined':'LockOutlined')" :size="20"></material-icon>
            <span><b>{{group.title}}</b></span></button>
        <button class="chat-list-row" @click="lib.edit('list')"><material-icon name="AddOutlined" :size="20"></material-icon>Создать плейлист</button>
        <template v-if="lib.state.subscriptions">
            <button class="chat-list-row" @click="lib.edit('subscription')"><material-icon name="AddOutlined" :size="20"></material-icon>Подписки</button>
            <button v-for="l in lib.state.lists.filter(x=>x.subscription)" :key="l.id" class="chat-list-row" :aria-current="l.id===lib.state.list?'page':null" @click="$emit('choose',l.id)">
                <track-art :lib="lib" :item="l"></track-art>{{l.title}} · {{l.count}}</button>
        </template>
    </nav>`
};
