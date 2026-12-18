export default {
    props:{lib:Object},emits:["choose"],
    setup(props){
        const groups=Vue.computed(()=>[
            {id:"library",title:"Все записи",icon:"LibraryMusicOutlined"},
            {id:"saved",title:"Моя музыка",icon:"FavoriteBorderOutlined"},
            {id:"recent",title:"Недавно слушали",icon:"HistoryOutlined"},
            ...props.lib.state.lists
        ]);
        return {groups};
    },
    template:`<nav class="chat-admin-nav" aria-label="Музыкальная библиотека">
        <button v-for="group in groups" :key="group.id" class="chat-list-row" :aria-current="group.id===lib.state.list?'page':null"
            @click="$emit('choose',group.id)">
            <material-icon :name="group.icon || (group.public?'QueueMusicOutlined':'LockOutlined')" :size="20"></material-icon>
            <span><b>{{group.title}}</b></span></button>
        <button class="chat-list-row" @click="lib.edit('list')"><material-icon name="AddOutlined" :size="20"></material-icon>Создать плейлист</button>
    </nav>`
};
