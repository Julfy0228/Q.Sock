import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";

export default {
    components: { IconButton },
    setup() {
        const rows=Vue.ref([]), total=Vue.ref(0), offset=Vue.ref(0), filter=Vue.ref("live");
        const busy=Vue.ref(false), error=Vue.ref(""), status=Vue.ref(""), configured=Vue.ref(null);
        const limit=50;
        const types={direct:"Личный",group:"Групповой",room:"Голосовая комната"};
        async function run(action) {
            if(busy.value)return;
            busy.value=true;error.value="";status.value="";
            try{await action();}catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        async function load(page=offset.value){
            const data=await api("admin/calls?"+new URLSearchParams({status:filter.value,offset:page,limit}));
            rows.value=data.items;total.value=data.total;offset.value=page;configured.value=data.mediaConfigured;
        }
        function refresh(){return run(()=>load());}
        function apply(){return run(()=>load(0));}
        function page(delta){return run(()=>load(Math.max(0,offset.value+delta*limit)));}
        function end(row){
            if(busy.value||!confirm(row.status==="live"?"Завершить звонок для всех участников?":"Повторить очистку медиакомнаты завершённого звонка?"))return;
            return run(async()=>{
                try{
                    await api("admin/calls/"+encodeURIComponent(row.id)+"/end",{method:"POST"});
                    status.value="Звонок завершён.";
                }catch(e){
                    const failure=e.message;
                    await load(0);
                    throw new Error(failure+" Проверьте обновлённый статус звонка; при недоступности медиасервера можно повторить очистку.");
                }
                await load(0);
            });
        }
        const dateLabel=value=>!value||value.startsWith("0001-")?"—":new Date(value).toLocaleString("ru-RU");
        Vue.onMounted(refresh);
        return {rows,total,offset,filter,busy,error,status,configured,limit,types,dateLabel,refresh,apply,page,end};
    },
    template:`<section class="admin-section">
        <div class="admin-heading"><button class="btn" type="button" :disabled="busy" @click="refresh"><material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить</button></div>
        <p v-if="configured===false" class="text-muted">LiveKit не настроен. Завершение звонка изменит его состояние в базе.</p>
        <p class="text-muted">Только технические сведения. Содержимое звонков и имена участников не отображаются. Число подключённых берётся из последнего снимка медиасервера.</p>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <form class="form" @submit.prevent="apply"><label class="field">Статус<span class="select-wrap"><select class="select" v-model="filter" :disabled="busy"><option value="live">Активные</option><option value="ended">Завершённые</option><option value="all">Все</option></select></span></label><button class="btn" :disabled="busy"><material-icon name="FilterListOutlined" :size="18"></material-icon>Применить</button></form>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>ID звонка</th><th>Тип</th><th>Создан</th><th>Последняя выдача доступа</th><th>Подключено</th><th>Статус</th><th>Действие</th></tr></thead><tbody>
            <tr v-for="row in rows" :key="row.id"><td>{{row.id}}</td><td>{{types[row.chatType]??row.chatType??'—'}}</td><td>{{dateLabel(row.createdAtUtc)}}</td><td>{{dateLabel(row.lastJoinIssuedAtUtc)}}</td><td>{{row.connectedCount}}</td><td>{{row.status==='live'?'Активен':'Завершён'}}</td><td><button class="btn chat-danger" :disabled="busy" @click="end(row)"><material-icon :name="row.status==='live'?'CallEndOutlined':'CleaningServicesOutlined'" :size="18"></material-icon>{{row.status==='live'?'Завершить':'Очистить медиакомнату'}}</button></td></tr>
        </tbody></table><p v-if="!rows.length&&!busy" class="admin-table-empty text-muted">Нет звонков.</p></div>
        <div class="admin-heading"><span>Всего: {{total}}</span><div class="admin-actions">
            <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy||offset===0" @click="page(-1)"></icon-button>
            <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy||offset+limit>=total" @click="page(1)"></icon-button>
        </div></div>
    </section>`
};
