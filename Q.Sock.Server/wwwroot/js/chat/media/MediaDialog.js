import IconButton from "../../components/IconButton.js";
export default {
    components:{IconButton},props:{lib:Object,chats:Array},
    setup(props) {
        const s=props.lib.state, title=Vue.ref(s.target?.title||""), artist=Vue.ref(s.target?.artist||"");
        const isPublic=Vue.ref(!!s.target?.public), file=Vue.shallowRef(null), guest=Vue.ref(false);
        const dialog=Vue.ref(null);
        Vue.onMounted(()=>dialog.value.showModal());
        function select(event){
            file.value=event.target.files?.[0];
            if (!file.value) return;
            const parts=file.value.name.replace(/\.mp3$/i,"").split(/\s+[-—]\s+/);
            artist.value=parts.length>1?parts.shift():"Неизвестный исполнитель";
            title.value=parts.join(" — ");
        }
        function remove(){if(confirm("Удалить плейлист? Записи останутся в библиотеке.")) props.lib.playlist(title.value,isPublic.value,true);}
        return {s,title,artist,isPublic,file,select,guest,dialog,remove};
    },
    template:`<teleport to="body"><dialog class="media-dialog" ref="dialog" @cancel.prevent="!s.sending && lib.edit('')"
        @click.self="!s.sending && lib.edit('')">
        <section class="card" @keydown.esc.stop>
            <header><strong>{{({upload:'Загрузить MP3',list:'Плейлист',add:'Добавить в плейлист',share:'Отправить в чат',sync:'Слушать вместе'})[s.dialog]}}</strong>
            <icon-button icon="CloseOutlined" label="Закрыть" :disabled="s.sending" @click="lib.edit('')"></icon-button></header>
            <p v-if="s.error" role="alert" class="chat-danger">{{s.error}}</p>
            <form v-if="s.dialog==='upload'||s.dialog==='list'" @submit.prevent="s.dialog==='list'?lib.playlist(title,isPublic):lib.upload(file,title,artist)">
                <template v-if="s.dialog==='upload'">
                    <input v-if="!s.target || s.error" type="file" accept=".mp3,audio/mpeg" :required="!s.target" @change="select">
                    <label>Исполнитель<input class="input" v-model.trim="artist" maxlength="120" placeholder="Исполнитель" required></label>
                </template>
                <label>Название<input class="input" v-model.trim="title" :maxlength="s.dialog==='list'?64:120" placeholder="Название" required></label>
                <label v-if="s.dialog==='list'"><input type="checkbox" v-model="isPublic"> Открыть плейлист всем на сервере</label>
                <label v-else><input type="checkbox" required> Могу поделиться этой записью со всеми на сервере. До 24 МБ.</label>
                <button type="submit" class="btn" :disabled="s.sending"><material-icon name="CheckOutlined" :size="18"></material-icon>Сохранить</button>
                <button v-if="s.dialog==='list' && s.target" class="btn chat-danger" type="button" @click="remove"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить плейлист</button>
            </form>
            <template v-else-if="s.dialog==='add'">
                <button v-for="item in s.lists.filter(x=>x.mine)" class="btn" :key="item.id" @click="lib.save(s.target,item.id)">{{item.title}}</button>
                <p v-if="!s.lists.some(x=>x.mine)">Сначала создайте плейлист в разделе «Музыка».</p>
            </template>
            <template v-else>
                <label v-if="s.dialog==='sync'"><input type="checkbox" v-model="guest"> Присоединиться к ведущему</label>
                <p v-if="!chats.length">Пока нет доступных чатов.</p>
                <button v-for="chat in chats" :key="chat.id" class="btn" :disabled="s.sending"
                    @click="s.dialog==='share'?lib.share(chat.id):lib.sync(chat.id,guest)">{{chat.name}}</button>
            </template>
        </section>
    </dialog></teleport>`
};
