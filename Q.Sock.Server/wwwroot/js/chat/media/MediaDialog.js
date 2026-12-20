import AppDialog from "../../components/AppDialog.js";
import FilePicker from "../../components/FilePicker.js";
export default {
    components:{AppDialog,FilePicker},props:{lib:Object,chats:Array},
    setup(props) {
        const s=props.lib.state, title=Vue.ref(s.target?.title||""), artist=Vue.ref(s.target?.artist||"");
        const isPublic=Vue.ref(!!s.target?.public), file=Vue.shallowRef(null), link=Vue.ref("");
        function select(event){
            file.value=event.target.files?.[0];
            if (!file.value) return;
            const parts=file.value.name.replace(/\.(mp3|m4a|webm|ogg|opus|aac|wav|flac)$/i,"").split(/\s+[-—]\s+/);
            artist.value=parts.length>1?parts.shift():"Неизвестный исполнитель";
            title.value=parts.join(" — ");
        }
        function remove(){if(confirm("Удалить плейлист? Записи останутся в библиотеке.")) props.lib.playlist(title.value,isPublic.value,true);}
        return {confirmed:Vue.ref(false),s,title,artist,isPublic,file,select,link,remove};
    },
    template:`<app-dialog :title="({accounts:'Мои подключения',upload:'Загрузить аудио',list:'Плейлист',add:'В плейлист',share:'Отправить в чат',subscription:'Подписка на плейлист',unsubscribe:'Отписаться?'})[s.dialog]" :busy="s.sending" @close="lib.edit('')">
            <section v-if="s.dialog==='accounts' && s.accounts">
                <p>Подключения действуют до 8 часов или до перезапуска сервера.</p>
                <h3>VK ID</h3>
                <button v-if="s.accounts.vk" class="btn" :disabled="s.sending" @click="lib.account('VK')">Отключить VK</button>
                <template v-else-if="s.accounts.vkConfigured">
                    <p>Доступ к музыке зависит от разрешений приложения VK.</p>
                    <button class="btn" :disabled="s.sending" @click="lib.account('connectVK')">Войти через VK ID</button>
                </template>
                <p v-else>Администратор ещё не настроил VK ID.</p>
                <template v-if="s.accounts.youtubeEnabled">
                    <h3>YouTube</h3>
                    <button v-if="s.accounts.youtube" class="btn" :disabled="s.sending" @click="lib.account('YouTube')">Отключить YouTube</button>
                    <form v-else @submit.prevent="lib.account('connectYT',file,confirmed)">
                        <strong class="chat-danger">YouTube может временно или навсегда заблокировать аккаунт за использование yt-dlp.</strong>
                        <p>Cookies дают серверу доступ к вашей сессии. Подключайтесь только на доверенном сервере. Выберите файл Netscape только для youtube.com, до 64 КБ.</p>
                        <file-picker :file="file" accept=".txt" label="Выбрать cookies.txt" @select="file=$event.target.files[0]"></file-picker>
                        <label><input type="checkbox" required v-model="confirmed"> Я понимаю риск и разрешаю передать сессию серверу</label>
                        <button class="btn" :disabled="s.sending || !confirmed || !file">Подключить YouTube</button>
                    </form>
                </template>
            </section>
            <form v-if="s.dialog==='subscription'" @submit.prevent="lib.subscription(link)">
                <input class="input" required type="url" v-model="link" placeholder="Ссылка на плейлист YouTube">
                <button class="btn" :disabled="s.sending"><material-icon name="AddOutlined" :size="18"></material-icon>Подписаться</button>
            </form>
            <button v-if="s.dialog==='unsubscribe'" class="btn" @click="lib.subscription('','remove')">Отписаться</button>
            <p v-if="s.error" role="alert" class="chat-danger">{{s.error}}</p>
            <form v-if="s.dialog==='upload'||s.dialog==='list'" @submit.prevent="s.dialog==='list'?lib.playlist(title,isPublic,false,file):lib.upload(file,title,artist)">
                <template v-if="s.dialog==='upload'">
                    <file-picker :file="file" accept=".mp3,.m4a,.webm,.ogg,.opus,.aac,.wav,.flac" label="Выбрать аудио" @select="select"></file-picker>
                    <label>Исполнитель<input class="input" v-model.trim="artist" maxlength="120" placeholder="Исполнитель" required></label>
                </template>
                <file-picker v-if="s.dialog==='list'" :file="file" accept="image/png,image/jpeg,image/webp" label="Выбрать обложку" @select="file=$event.target.files[0]"></file-picker><label>Название<input class="input" v-model.trim="title" :maxlength="s.dialog==='list'?64:120" placeholder="Название" required></label>
                <label v-if="s.dialog==='list'"><input type="checkbox" v-model="isPublic"> Открыть плейлист всем на сервере</label>
                <label v-else><input type="checkbox" required> Могу поделиться этой записью со всеми на сервере. До 24 МБ.</label>
                <button type="submit" class="btn" :disabled="s.sending||(s.dialog==='upload'&&!file&&!s.target)"><material-icon name="CheckOutlined" :size="18"></material-icon>Сохранить</button>
                <button v-if="s.dialog==='list' && s.target" class="btn chat-danger" type="button" @click="remove"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить плейлист</button>
            </form>
            <template v-else-if="s.dialog==='add'">
                <button v-for="item in s.lists.filter(x=>x.mine&&!x.subscription)" class="btn" :key="item.id" @click="lib.save(s.target,item.id)">{{item.title}}</button>
                <p v-if="!s.lists.some(x=>x.mine&&!x.subscription)">Сначала создайте плейлист в разделе «Музыка».</p>
            </template>
            <template v-else-if="s.dialog==='share'">
                <p v-if="!chats.length">Пока нет доступных чатов.</p>
                <button v-for="chat in chats" :key="chat.id" class="btn" :disabled="s.sending"
                    @click="lib.share(chat.id)">{{chat.name}}</button>
            </template>
        </app-dialog>`
};
