import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";

export default {
    components: { IconButton },
    setup() {
        const summary=Vue.ref(null),rows=Vue.ref([]),total=Vue.ref(0),offset=Vue.ref(0);
        const kind=Vue.ref(""),minMb=Vue.ref(0),busy=Vue.ref(false),error=Vue.ref("");
        const limit=50;
        const orphans=Vue.ref(null),cleanupResult=Vue.ref(null);
        const migration = Vue.ref(null);
        const migrating = Vue.ref(false);
        let migrationRequest;
        function stopMigration() { migrationRequest?.abort(); }
        Vue.onBeforeUnmount(stopMigration);
        function migrate(local) {
            const warning = local
                ? "Сохранять новые файлы локально и скачать недостающие из S3? Копии в бакете останутся."
                : "Сохранять новые файлы в S3 и перенести туда существующие? Локальные копии будут удалены после проверки.";
            if (busy.value || !confirm(warning)) return;
            return run(async () => {
                migrationRequest = new AbortController();
                const { signal } = migrationRequest;
                migrating.value = true;
                migration.value = { migrated: 0, complete: false, failure: "" };
                const query = new URLSearchParams({ local, incremental:true });
                try {
                    while (!signal.aborted) {
                        const batch = await api("admin/storage/s3/migrate?" + query, { method: "POST", signal });
                        if (batch.after) query.set("after", batch.after);
                        migration.value.migrated += batch.migrated;
                        if (!batch.more) {
                            migration.value.complete = true;
                            await loadRows();
                            break;
                        }
                    }
                } catch (failure) {
                    if (!signal.aborted) {
                        if (migration.value.complete) throw failure;
                        migration.value.failure = failure.message || "Нет ответа от сервера.";
                    }
                } finally {
                    migrating.value = false;
                    migrationRequest = null;
                    summary.value = await api("admin/storage/summary");
                }
            });
        }
        function cleanup(){
            if(busy.value||!orphans.value?.count)return;
            if(!confirm("Безвозвратно удалить до 100 бесхозных файлов старше 24 часов? Сервер повторно проверит отсутствие ссылок в базе."))return;
            return run(async()=>{
                cleanupResult.value=null;orphans.value=null;
                cleanupResult.value=await api("admin/storage/cleanup?confirm=true&limit=100",{method:"POST"});
                orphans.value=await api("admin/storage/orphans");
                summary.value=await api("admin/storage/summary");
                await loadRows();
            });
        }
        function scan(){return run(async()=>{orphans.value=null;orphans.value=await api("admin/storage/orphans");});}
        const labels={ok:"В порядке",missing:"Файл отсутствует","size-mismatch":"Размер отличается","invalid-key":"Некорректный ключ",unsafe:"Небезопасный файл",unavailable:"Недоступен"};
        const kinds={file:"Файлы",image:"Изображения",video:"Видео",audio:"Аудио",voice:"Голосовые",gif:"GIF"};
        function formatBytes(n){
            if(n==null)return "Недоступно";
            const units=["Б","КиБ","МиБ","ГиБ","ТиБ"];
            let i=0;while(n>=1024&&i<units.length-1){n/=1024;i++;}
            return new Intl.NumberFormat("ru-RU",{maximumFractionDigits:i===0?0:1}).format(n)+" "+units[i];
        }
        async function run(action){
            if(busy.value)return;
            busy.value=true;error.value="";
            try{await action();}catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        async function loadRows(){
            const data=await api("admin/storage/attachments?"+new URLSearchParams({kind:kind.value,minBytes:Math.round(minMb.value*1048576),offset:offset.value,limit}));
            rows.value=data.items;total.value=data.total;
        }
        function refresh(){return run(async()=>{summary.value=await api("admin/storage/summary");await loadRows();});}
        function filter(){return run(async()=>{offset.value=0;await loadRows();});}
        function page(delta){return run(async()=>{offset.value=Math.max(0,offset.value+delta*limit);await loadRows();});}
        const storage=Vue.reactive({bucket:"",region:"us-east-1",endpoint:"",prefix:"qsock",accessKey:"",secretKey:""});
        const feedback=Vue.ref("");
        function configure(save){feedback.value="";return run(async()=>{
            await api("admin/storage/s3/configure?save="+save,{method:"POST",data:storage});
            feedback.value=save?"Сохранено. Перезапустите сервер, затем выберите направление переноса.":"Бакет доступен для чтения.";
            if(save)storage.secretKey=storage.accessKey="";
        });}
        Vue.onMounted(()=>{refresh();api("admin/storage/s3/configuration").then(v=>Object.assign(storage,v)).catch(e=>error.value=e.message);});
        return {storage,configure,feedback,summary,rows,total,offset,kind,minMb,busy,error,limit,labels,kinds,formatBytes,refresh,filter,page,orphans,scan,cleanup,cleanupResult,migrate,migration,migrating,stopMigration};
    },
    template:`<section class="admin-section">
        <div class="admin-heading"><button class="btn" type="button" :disabled="busy" @click="refresh"><material-icon name="RefreshOutlined" :size="18" aria-hidden="true"></material-icon>Обновить</button></div>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <details class="admin-section"><summary>Настроить хранилище S3</summary>
            <form class="admin-form" @submit.prevent="configure(true)" autocomplete="off">
             <label v-for="(label,k) in {bucket:'Бакет',endpoint:'HTTPS-адрес (для AWS можно оставить пустым)',region:'Регион',prefix:'Префикс',accessKey:'Ключ доступа',secretKey:'Секретный ключ'}" :key="k">{{label}}
             <input class="input" v-model.trim="storage[k]" :type="k==='secretKey'?'password':'text'" :placeholder="label"></label>
             <div class="admin-actions"><button type="button" class="btn" :disabled="busy" @click="configure(false)"><material-icon name="CheckOutlined" :size="18"></material-icon>Проверить</button>
             <button class="btn" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button></div>
             <p role="status">{{feedback}}</p></form></details>
        <div v-if="summary" class="admin-stats">
            <div><small>Вложения</small><strong>{{summary.total}}</strong></div>
            <div><small>Объём по данным БД</small><strong>{{formatBytes(summary.bytes)}}</strong></div>
            <div><small>Неотправленные</small><strong>{{summary.drafts}}</strong></div>
            <div><small>Свободно на диске</small><strong>{{formatBytes(summary.diskFreeBytes)}}</strong><small>Всего: {{formatBytes(summary.diskTotalBytes)}}</small></div>
        </div>
        <section v-if="summary" class="admin-section"><h3>По типам</h3><div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Тип</th><th>Количество</th><th>Объём</th></tr></thead><tbody><tr v-for="row in summary.byKind" :key="row.kind"><td>{{kinds[row.kind]??row.kind}}</td><td>{{row.count}}</td><td>{{formatBytes(row.bytes)}}</td></tr></tbody></table></div></section>
        <section class="admin-section"><h3>Бесхозные файлы</h3><p class="text-muted">Поиск файлов старше 24 часов, на которые нет ссылок в базе. Проверка не удаляет данные.</p><div class="admin-actions"><button class="btn" :disabled="busy" @click="scan"><material-icon name="SearchOutlined" :size="18"></material-icon>Проверить хранилище</button><button class="btn chat-danger" :disabled="busy||!orphans?.count" @click="cleanup"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить до 100 бесхозных файлов</button></div><p v-if="cleanupResult" role="status">Удалено: {{cleanupResult.deleted}}. Освобождено: {{formatBytes(cleanupResult.bytes)}}. Пропущено: {{cleanupResult.skipped}}. Ошибок: {{cleanupResult.failed}}.</p><div v-if="orphans" class="admin-stats" role="status"><div><small>Кандидаты на очистку</small><strong>{{orphans.count}}</strong></div><div><small>Потенциально освободится</small><strong>{{formatBytes(orphans.bytes)}}</strong></div><div><small>Пропущено</small><strong>{{orphans.skipped}}</strong></div></div></section>
        <section v-if="summary?.s3Enabled" class="admin-section">
            <h3>Хранение файлов</h3>
            <p class="text-muted">Новые файлы — {{ summary.s3Writes ? 'в S3' : 'на сервере' }}. Сообщения хранятся в SQLite.</p>
            <p v-if="summary.backupHours" class="text-muted">Копирование SQLite в S3 каждые {{ summary.backupHours }} ч. Хранятся три копии.</p>
            <div class="admin-actions">
            <button type="button" class="btn" :disabled="busy" @click="migrate(false)">
                <material-icon name="CloudUploadOutlined" :size="18" aria-hidden="true"></material-icon>Перенести файлы в S3
            </button>
            <button type="button" class="btn" :disabled="busy" @click="migrate(true)">
                <material-icon name="DownloadOutlined" :size="18" aria-hidden="true"></material-icon>Вернуть файлы на сервер
            </button>
            </div>
            <button v-if="migrating" type="button" class="btn" @click="stopMigration">
                <material-icon name="StopOutlined" :size="18" aria-hidden="true"></material-icon>Остановить перенос
            </button>
            <p v-if="migration" role="status">Подтверждено за этот запуск: {{ migration.migrated }}. {{ migration.complete ? 'Перенос завершён.' : migrating ? 'Перенос продолжается.' : migration.failure ? 'Перенос прерван.' : 'Перенос остановлен.' }}</p>
            <p v-if="migration?.failure" class="feedback" data-kind="error" role="alert">{{ migration.failure }} Для продолжения повторите перенос в том же направлении.</p>
        </section>
        <h3>Проверка вложений</h3><p class="text-muted">Проверяется наличие и размер файлов. Содержимое, имена и пути скрыты. Неотправленное вложение не считается бесхозным.</p>
        <form class="form" @submit.prevent="filter"><label class="field">Тип<span class="select-wrap"><select class="select" v-model="kind"><option value="">Все типы</option><option v-for="row in summary?.byKind??[]" :key="row.kind" :value="row.kind">{{kinds[row.kind]??row.kind}}</option></select></span></label><label class="field">Минимальный размер, МиБ<input-shell icon="AttachFileOutlined"><input class="input" type="number" min="0" max="1048576" step="0.1" placeholder="Например, 10" required v-model.number="minMb"></input-shell></label><button class="btn" :disabled="busy"><material-icon name="FilterListOutlined" :size="18"></material-icon>Применить фильтр</button></form>
        <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>ID</th><th>Тип</th><th>Размер</th><th>Отправлено</th><th>Целостность</th></tr></thead><tbody><tr v-for="row in rows" :key="row.id"><td>{{row.id}}</td><td>{{kinds[row.kind]??row.kind}}</td><td>{{formatBytes(row.size)}}</td><td>{{row.attached?'Да':'Нет'}}</td><td>{{labels[row.integrity]??row.integrity}}</td></tr></tbody></table><p v-if="!rows.length&&!busy" class="admin-table-empty text-muted">Нет вложений</p></div>
        <div class="admin-heading"><span>Всего: {{total}}</span><div class="admin-actions">
            <icon-button icon="ChevronLeftOutlined" label="Назад" :disabled="busy||offset===0" @click="page(-1)"></icon-button>
            <icon-button icon="ChevronRightOutlined" label="Далее" :disabled="busy||offset+limit>=total" @click="page(1)"></icon-button>
        </div></div>
    </section>`
};
