import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";
import SelectField from "../components/SelectField.js";
import ModuleScreen from "../chat/modules/ModuleScreen.js";
import { useModuleUi } from "../chat/modules/useModuleUi.js";

export default {
    components:{IconButton,ModuleScreen,SelectField},
    setup(){
        const rows=Vue.ref([]), diagnostics=Vue.ref([]), selected=Vue.ref(null), enabled=Vue.ref(false), values=Vue.ref({}), reset=Vue.ref({});
        const busy=Vue.ref(false), error=Vue.ref(""), status=Vue.ref("");
        const editor=Vue.ref(null);
        const titleId=Vue.useId();
        const context=Vue.ref({}), modules=useModuleUi(context), screen=Vue.ref(null);
        const screens=Vue.computed(()=>[...new Map([...modules.at("admin"),...modules.at("settings")].map(entry=>[entry.key,entry])).values()]);
        const labels={loaded:"Загружен",disabled:"Отключён",unconfigured:"Не настроен",incompatible:"Несовместим"};
        function edit(row){
            selected.value=row;enabled.value=row.enabled;
            values.value=Object.fromEntries(row.fields.map(f=>[f.key,f.kind==="secret"?"":f.value??""]));
            reset.value={};
        }
        async function openEditor(row){
            edit(row);
            error.value=status.value="";
            await Vue.nextTick();
            editor.value?.showModal();
        }
        function closeEditor(){
            if(!busy.value)editor.value?.close();
        }
        function resetEditor(){
            selected.value=null;
            values.value={};
            reset.value={};
            error.value="";
        }
        async function run(action){
            if(busy.value)return;
            busy.value=true;error.value=status.value="";
            try{await action();}catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        function load(){return run(async()=>{
            const data=await api("admin/plugins");
            rows.value=data.items;diagnostics.value=data.diagnostics;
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
            rows.value=rows.value.map(r=>r.id===result.id?result:r);
            edit(result);
            status.value=result.restartRequired?"Настройки сохранены. Перезапустите сервер для применения.":"Настройки сохранены.";
        });}
        Vue.onMounted(load);
        Vue.onUnmounted(()=>{values.value={};});
        return {rows,diagnostics,selected,enabled,values,reset,busy,error,status,labels,
            editor,titleId,openEditor,closeEditor,resetEditor,load,save,screens,screen,context};
    },
    template:`<section class="admin-section">
        <div class="admin-heading"><button class="btn" type="button" :disabled="busy" @click="load"><material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить</button></div>
        <p>Плагины устанавливаются из доверенных DLL. Настройки из панели применяются после перезапуска сервера.</p>
        <p v-if="error && !selected" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Версия / автор</th><th>Состояние</th><th>Shared</th><th>Настройки</th></tr></thead><tbody>
            <tr v-for="row in rows" :key="row.id"><td>{{row.title}}<small>{{row.id}}</small></td><td>{{row.metadata.version||'—'}} / {{row.metadata.author||'—'}}</td><td>{{labels[row.status]||row.status}}<small v-if="row.restartRequired">Нужен перезапуск</small></td><td>{{row.sharedVersion}} / {{row.hostSharedVersion}}</td><td>
                <button class="btn" type="button" :disabled="busy" @click="openEditor(row)"><material-icon name="SettingsOutlined" :size="18"></material-icon>Открыть</button>
            </td></tr>
        </tbody></table><p v-if="!rows.length&&!busy" class="admin-table-empty text-muted">Нет обнаруженных плагинов.</p></div>
        <section v-if="diagnostics.length" class="admin-section"><h3>Диагностика DLL</h3><div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Файл</th><th>Shared</th><th>Причина</th></tr></thead><tbody><tr v-for="(row,i) in diagnostics" :key="i"><td>{{row.fileName}}</td><td>{{row.sharedVersion||'—'}}</td><td>{{row.message}}</td></tr></tbody></table></div></section>
        <dialog ref="editor" class="card chat-modal admin-editor" :aria-labelledby="titleId" @cancel.prevent="closeEditor" @close="resetEditor">
            <template v-if="selected">
                <header><h2 :id="titleId">{{selected.title}}</h2>
                    <icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="closeEditor"></icon-button>
                </header>
                <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
                <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
                <form class="form" @submit.prevent="save">
                    <p v-if="selected.metadata.description">{{selected.metadata.description}}</p>
                    <p v-if="selected.diagnostic">{{selected.diagnostic}}</p>
                    <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="enabled" :disabled="busy">Включить при следующем запуске</label>
                    <div v-for="f in selected.fields" :key="f.key" class="field">
                        <fieldset v-if="f.kind==='boolean'||f.kind==='select'" class="admin-plugin-select" :disabled="busy||reset[f.key]">
                            <select-field :label="f.label" v-model="values[f.key]">
                                <option value="">Не задано</option>
                                <template v-if="f.kind==='boolean'"><option value="true">Да</option><option value="false">Нет</option></template>
                                <template v-else><option v-for="o in f.options" :key="o.value" :value="o.value">{{o.label}}</option></template>
                            </select-field>
                        </fieldset>
                        <label v-else class="field">
                            <span>{{f.label}}</span>
                            <input-shell :icon="f.kind==='secret'?'LockOutlined':'EditOutlined'">
                                <input class="input" :type="f.kind==='secret'?'password':f.kind==='integer'?'number':'text'" v-model="values[f.key]" :min="f.minimum" :max="f.maximum" :disabled="busy||reset[f.key]" :placeholder="f.kind==='secret'&&f.hasValue?'Сохранён; пустое поле не изменяет значение':f.label" autocomplete="off">
                            </input-shell>
                        </label>
                        <small v-if="f.description">{{f.description}}</small>
                        <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="reset[f.key]" :disabled="busy">Вернуть значение из конфигурации сервера</label>
                    </div>
                    <button class="btn btn-primary" :disabled="busy||selected.status==='incompatible'"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button>
                </form>
            </template>
        </dialog>
        <section v-if="screens.length" class="admin-section"><h3>Разделы плагинов</h3><div class="admin-actions"><button v-for="entry in screens" :key="entry.key" class="btn" @click="screen=entry"><material-icon name="ExtensionOutlined" :size="18"></material-icon>{{entry.title}}</button></div>
        <module-screen v-if="screen" :key="screen.key" :entry="screen" :context="context"></module-screen></section>
    </section>`
};
