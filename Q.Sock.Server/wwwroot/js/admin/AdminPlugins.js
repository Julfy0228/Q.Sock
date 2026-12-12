import { api } from "../chat/chat-api.js";
import ModuleScreen from "../chat/modules/ModuleScreen.js";
import { useModuleUi } from "../chat/modules/useModuleUi.js";

export default {
    components:{ModuleScreen},
    setup(){
        const rows=Vue.ref([]), diagnostics=Vue.ref([]), selected=Vue.ref(null), enabled=Vue.ref(false), values=Vue.ref({}), reset=Vue.ref({});
        const busy=Vue.ref(false), error=Vue.ref(""), status=Vue.ref("");
        const context=Vue.ref({}), modules=useModuleUi(context), screen=Vue.ref(null);
        const screens=Vue.computed(()=>[...new Map([...modules.at("admin"),...modules.at("settings")].map(entry=>[entry.key,entry])).values()]);
        const labels={loaded:"Загружен",disabled:"Отключён",unconfigured:"Не настроен",incompatible:"Несовместим"};
        function select(row){
            selected.value=row;enabled.value=row.enabled;
            values.value=Object.fromEntries(row.fields.map(f=>[f.key,f.kind==="secret"?"":f.value??""]));
            reset.value={};
        }
        async function run(action){
            if(busy.value)return;
            busy.value=true;error.value=status.value="";
            try{await action();}catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        function load(){return run(async()=>{
            const data=await api("admin/plugins");
            rows.value=data.items;diagnostics.value=data.diagnostics;
            const row=rows.value.find(r=>r.id===selected.value?.id);
            if(row)select(row);else selected.value=null;
            await modules.load();
        });}
        function save(){return run(async()=>{
            const plugin=selected.value;if(!plugin)return;
            const data={};
            for(const f of plugin.fields){
                if(reset.value[f.key])data[f.key]=null;
                else if(f.kind==="secret"){if(values.value[f.key]!=="")data[f.key]=String(values.value[f.key]);}
                else if(String(values.value[f.key])!==String(f.value??""))data[f.key]=String(values.value[f.key]);
            }
            const result=await api("admin/plugins/"+encodeURIComponent(plugin.id),{method:"PUT",data:{enabled:enabled.value,values:data}});
            rows.value=rows.value.map(r=>r.id===result.id?result:r);select(result);
            status.value=result.restartRequired?"Настройки сохранены. Перезапустите сервер для применения.":"Настройки сохранены.";
        });}
        Vue.onMounted(load);
        Vue.onUnmounted(()=>{values.value={};});
        return {rows,diagnostics,selected,enabled,values,reset,busy,error,status,labels,select,load,save,screens,screen,context};
    },
    template:`<section class="admin-section">
        <div class="admin-heading"><button class="btn" type="button" :disabled="busy" @click="load"><material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить</button></div>
        <p>Плагины устанавливаются из доверенных DLL. Настройки из панели применяются после перезапуска сервера.</p>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p><p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Версия / автор</th><th>Состояние</th><th>Shared</th><th>Настройки</th></tr></thead><tbody>
            <tr v-for="row in rows" :key="row.id"><td>{{row.title}}<br><small>{{row.id}}</small></td><td>{{row.metadata.version||'—'}} / {{row.metadata.author||'—'}}</td><td>{{labels[row.status]||row.status}}<br><small v-if="row.restartRequired">Нужен перезапуск</small></td><td>{{row.sharedVersion}} / {{row.hostSharedVersion}}</td><td><button class="btn" :disabled="busy" @click="select(row)">Открыть</button></td></tr>
        </tbody></table><p v-if="!rows.length&&!busy">Нет обнаруженных плагинов.</p></div>
        <section v-if="diagnostics.length" class="admin-section"><h3>Диагностика DLL</h3><div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Файл</th><th>Shared</th><th>Причина</th></tr></thead><tbody><tr v-for="(row,i) in diagnostics" :key="i"><td>{{row.fileName}}</td><td>{{row.sharedVersion||'—'}}</td><td>{{row.message}}</td></tr></tbody></table></div></section>
        <form v-if="selected" class="form" @submit.prevent="save" :key="selected.id">
            <h3>{{selected.title}}</h3><p v-if="selected.metadata.description">{{selected.metadata.description}}</p><p v-if="selected.diagnostic">{{selected.diagnostic}}</p>
            <label class="field"><span><input type="checkbox" v-model="enabled" :disabled="busy"> Включить при следующем запуске</span></label>
            <div v-for="f in selected.fields" :key="f.key" class="field">
                <label :for="'plugin-field-'+f.key">{{f.label}}</label>
                    <select :id="'plugin-field-'+f.key" v-if="f.kind==='boolean'" class="input" v-model="values[f.key]" :disabled="busy||reset[f.key]"><option value="">Не задано</option><option value="true">Да</option><option value="false">Нет</option></select>
                    <select :id="'plugin-field-'+f.key" v-else-if="f.kind==='select'" class="input" v-model="values[f.key]" :disabled="busy||reset[f.key]"><option value="">Не задано</option><option v-for="o in f.options" :key="o.value" :value="o.value">{{o.label}}</option></select>
                    <input :id="'plugin-field-'+f.key" v-else class="input" :type="f.kind==='secret'?'password':f.kind==='integer'?'number':'text'" v-model="values[f.key]" :min="f.minimum" :max="f.maximum" :disabled="busy||reset[f.key]" :placeholder="f.kind==='secret'&&f.hasValue?'Сохранён; пустое поле не изменяет значение':''" autocomplete="off">
                <small v-if="f.description">{{f.description}}</small>
                <label><input type="checkbox" v-model="reset[f.key]" :disabled="busy"> Вернуть значение из конфигурации сервера</label>
            </div>
            <button class="btn btn-primary" :disabled="busy||selected.status==='incompatible'">Сохранить</button>
        </form>
        <section v-if="screens.length" class="admin-section"><h3>Разделы плагинов</h3><div class="admin-actions"><button v-for="entry in screens" :key="entry.key" class="btn" @click="screen=entry">{{entry.title}}</button></div>
        <module-screen v-if="screen" :key="screen.key" :entry="screen" :context="context"></module-screen></section>
    </section>`
};
