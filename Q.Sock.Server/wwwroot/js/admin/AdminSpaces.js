import { api } from "../chat/chat-api.js";
import IconButton from "../components/IconButton.js";

export default {
    components: { IconButton },
    setup() {
        const spaces=Vue.ref([]), detail=Vue.ref(null), busy=Vue.ref(false), error=Vue.ref(""), status=Vue.ref("");
        const name=Vue.ref(""), owner=Vue.ref(""), search=Vue.ref(""), candidates=Vue.ref([]), candidate=Vue.ref("");
        const memberRole=Vue.ref("member"), filter=Vue.ref("");
        const roleDraft=Vue.ref(null);
        const emptyId="00000000-0000-0000-0000-000000000000";
        function editRole(role){
            roleDraft.value=role?{...role,color:role.color??""}:{id:emptyId,name:"",color:"",position:1,separateSection:false,canAdminister:false};
        }
        function saveRole(){
            return run(async()=>{
                const id=detail.value.id;
                if(roleDraft.value.canAdminister&&!confirm("Эта роль даёт право управления пространством. Сохранить?"))return;
                await api(base()+"/roles",{method:"POST",data:{...roleDraft.value,color:roleDraft.value.color.trim()||null}});
                roleDraft.value=null;await reload(id);status.value="Роль сохранена.";
            });
        }
        function deleteRole(role){
            if(!confirm("Удалить роль «"+role.name+"» и все её назначения?"))return;
            return run(async()=>{
                const id=detail.value.id;
                await api(base()+"/roles/"+role.id,{method:"DELETE"});
                roleDraft.value=null;await reload(id);status.value="Роль удалена.";
            });
        }
        const visibleSpaces=Vue.computed(() => spaces.value.filter(s=>s.name.toLocaleLowerCase().includes(filter.value.toLocaleLowerCase())));
        const eligible=Vue.computed(()=>(detail.value?.members??[]).filter(m=>!m.isSuspended));
        const roleLabel=role=>({owner:"Владелец",moderator:"Модератор",member:"Участник"}[role]??role);
        const base=()=> "admin/spaces/"+detail.value.id;
        async function run(action) {
            if(busy.value)return;
            busy.value=true; error.value=status.value="";
            try{await action();}catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        async function reloadList(){spaces.value=await api("admin/spaces");}
        async function reload(id){
            detail.value=await api("admin/spaces/"+id);
            name.value=detail.value.name; owner.value=detail.value.ownerId;
        }
        function open(id){return run(async()=>{roleDraft.value=null;detail.value=null; candidates.value=[]; candidate.value=search.value=""; await reload(id);});}
        function close(){roleDraft.value=null;detail.value=null; candidates.value=[]; candidate.value=search.value="";}
        function mutate(path,data,method="PUT"){
            return run(async()=>{const id=detail.value.id; await api(base()+path,{method,data}); await reload(id); await reloadList(); status.value="Изменения сохранены.";});
        }
        function rename(){return mutate("/name",{name:name.value});}
        function findUsers(){return run(async()=>{
            if(!search.value.trim()){candidates.value=[];candidate.value="";return;}
            const page=await api("admin/users?"+new URLSearchParams({search:search.value.trim(),limit:30}));
            const existing=new Set(detail.value.members.map(m=>m.userId));
            candidates.value=page.items.filter(u=>!u.isSuspended&&!existing.has(u.id));candidate.value="";
        });}
        function add(){if(!candidate.value)return;return mutate("/members/"+candidate.value,{role:memberRole.value});}
        function changeMember(m,role){if(role!==m.role)return mutate("/members/"+m.userId,{role});}
        function remove(m){if(confirm("Исключить "+m.displayName+" из пространства?"))return mutate("/members/"+m.userId,undefined,"DELETE");}
        function assign(m,role,assigned){return mutate("/roles/"+role.id+"/members/"+m.userId,{assigned});}
        function transfer(){if(owner.value!==detail.value.ownerId&&confirm("Передать пространство и каналы прежнего владельца выбранному участнику?"))return mutate("/owner",{userId:owner.value});}
        function renameChannel(c,newName){if(newName.trim()&&newName.trim()!==c.name)return mutate("/channels/"+c.id+"/name",{name:newName.trim()});}
        function channelOwner(c,userId){if(userId!==c.ownerId&&confirm("Передать владение каналом "+c.name+"?"))return mutate("/channels/"+c.id+"/owner",{userId});}
        function deleteSpace(){if(confirm("Удалить пространство «"+detail.value.name+"» со всеми каналами и сообщениями? Это действие необратимо."))return run(async()=>{await api("spaces/"+detail.value.id,{method:"DELETE"});close();await reloadList();status.value="Пространство удалено.";});}
        Vue.onMounted(()=>run(reloadList));
        return {roleDraft,editRole,saveRole,deleteRole,spaces,detail,busy,error,status,name,owner,search,candidates,candidate,memberRole,filter,visibleSpaces,eligible,roleLabel,open,close,rename,findUsers,add,changeMember,remove,assign,transfer,renameChannel,channelOwner,deleteSpace};
    },
    template:`<section class="admin-section">
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <template v-if="!detail">
            <search-box><input class="input" type="search" v-model="filter" placeholder="Поиск пространства" aria-label="Поиск пространства"></search-box>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Действия</th></tr></thead><tbody>
                <tr v-for="space in visibleSpaces" :key="space.id"><td>{{space.name}}</td><td><button class="btn" :disabled="busy" @click="open(space.id)"><material-icon name="FolderOpenOutlined" :size="18"></material-icon>Открыть</button></td></tr>
            </tbody></table><p v-if="!visibleSpaces.length&&!busy" class="admin-table-empty text-muted">Пространств нет</p></div>
        </template>
        <template v-else>
            <div class="admin-heading"><h3>{{detail.name}}</h3><button class="btn" :disabled="busy" @click="close"><material-icon name="ArrowBackOutlined" :size="18"></material-icon>К списку</button></div>
            <div class="admin-editor">
                <form class="form" @submit.prevent="rename"><label class="field">Название<input-shell icon="EditOutlined"><input class="input" v-model.trim="name" required maxlength="100" placeholder="Название пространства"></input-shell></label><button class="btn btn-primary" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button></form>
                <form class="form" @submit.prevent="transfer"><label class="field">Владелец<span class="select-wrap"><select class="select" v-model="owner"><option v-for="m in detail.members" :key="m.userId" :value="m.userId" :disabled="m.isSuspended">{{m.displayName}} (@{{m.userName}})</option></select></span></label><button class="btn" :disabled="busy||owner===detail.ownerId"><material-icon name="SwapHorizOutlined" :size="18"></material-icon>Передать владение</button></form>
            </div>
            <div class="admin-heading"><h3>Роли ({{detail.roles.length}})</h3><button class="btn" :disabled="busy" @click="editRole(null)"><material-icon name="AddOutlined" :size="18"></material-icon>Создать роль</button></div>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Приоритет</th><th>Права</th><th>Действия</th></tr></thead><tbody>
                <tr v-for="role in detail.roles" :key="role.id"><td><strong :style="{color:role.color||undefined}">{{role.name}}</strong></td><td>{{role.position}}</td><td>{{role.canAdminister?'Управление пространством':'Обычная роль'}}<small v-if="role.separateSection">Отдельная группа участников</small></td><td><div class="admin-actions">
                    <icon-button icon="EditOutlined" label="Изменить роль" :disabled="busy" @click="editRole(role)"></icon-button>
                    <icon-button icon="DeleteOutlineOutlined" label="Удалить роль" danger :disabled="busy" @click="deleteRole(role)"></icon-button>
                </div></td></tr>
            </tbody></table></div>
            <form v-if="roleDraft" class="form admin-editor" @submit.prevent="saveRole">
                <h3>Редактор роли</h3>
                <label class="field">Название<input-shell icon="BadgeOutlined"><input class="input" v-model.trim="roleDraft.name" required maxlength="64" placeholder="Название роли"></input-shell></label>
                <label class="field">Цвет (необязательно)<input-shell icon="PaletteOutlined"><input class="input" v-model.trim="roleDraft.color" placeholder="#5865f2" pattern="#[a-fA-F0-9]{6}" maxlength="7"></input-shell></label>
                <label class="field">Приоритет<input-shell icon="FormatListNumberedOutlined"><input class="input" type="number" v-model.number="roleDraft.position" required min="1" max="1000" placeholder="Например, 1"></input-shell></label>
                <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="roleDraft.separateSection">Отдельная группа участников</label>
                <label class="checkbox-row"><input class="checkbox" type="checkbox" v-model="roleDraft.canAdminister">Управление пространством</label>
                <div class="admin-actions"><button class="btn btn-primary" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button><button type="button" class="btn" :disabled="busy" @click="roleDraft=null"><material-icon name="CloseOutlined" :size="18"></material-icon>Отмена</button></div>
            </form>
            <h3>Участники ({{detail.members.length}})</h3>
            <form class="admin-search" @submit.prevent="findUsers"><search-box><input class="input" type="search" v-model.trim="search" maxlength="100" placeholder="Найти пользователя по имени или логину" aria-label="Имя или логин"></search-box><button class="btn" :disabled="busy"><material-icon name="SearchOutlined" :size="18"></material-icon>Найти</button></form>
            <form v-if="candidates.length" class="form" @submit.prevent="add"><label class="field">Пользователь<span class="select-wrap"><select class="select" required v-model="candidate"><option value="" disabled>Выберите пользователя</option><option v-for="u in candidates" :key="u.id" :value="u.id">{{u.displayName}} (@{{u.userName}})</option></select></span></label><label class="field">Роль<span class="select-wrap"><select class="select" v-model="memberRole"><option value="member">Участник</option><option value="moderator">Модератор</option></select></span></label><button class="btn" :disabled="busy||!candidate"><material-icon name="PersonAddOutlined" :size="18"></material-icon>Добавить</button></form>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Пользователь</th><th>Роль</th><th>Дополнительные роли</th><th>Действия</th></tr></thead><tbody>
                <tr v-for="m in detail.members" :key="m.userId"><td><strong>{{m.displayName}}</strong><small>@{{m.userName}}</small><small v-if="m.isSuspended">Заблокирован</small></td>
                <td><span v-if="m.userId===detail.ownerId">{{roleLabel(m.role)}}</span><span v-else class="select-wrap"><select class="select" :aria-label="'Роль участника ' + m.displayName" :value="m.role" :disabled="busy||m.isSuspended" @change="changeMember(m,$event.target.value)"><option value="member">Участник</option><option value="moderator">Модератор</option></select></span></td>
                <td><div v-if="detail.roles.length" class="admin-role-options">
                    <label v-for="role in detail.roles" :key="role.id" class="checkbox-row">
                        <input type="checkbox" class="checkbox" :checked="m.roleIds.includes(role.id)" :disabled="busy" @change="assign(m,role,$event.target.checked)">
                        <span>{{role.name}}</span>
                    </label>
                </div><span v-else class="text-muted">Нет ролей</span></td>
                <td><button class="btn chat-danger" :disabled="busy||m.userId===detail.ownerId||detail.channels.some(c=>c.ownerId===m.userId)" @click="remove(m)"><material-icon name="PersonRemoveOutlined" :size="18"></material-icon>Исключить</button></td></tr>
            </tbody></table></div>
            <h3>Каналы ({{detail.channels.length}})</h3>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Тип</th><th>Владелец</th></tr></thead><tbody>
                <tr v-for="c in detail.channels" :key="c.id"><td><form class="admin-search" @submit.prevent="renameChannel(c,$event.target.elements.channelName.value)"><input-shell icon="EditOutlined"><input class="input" name="channelName" :value="c.name" required maxlength="100" placeholder="Название канала" aria-label="Название канала"></input-shell><button class="btn" :disabled="busy"><material-icon name="SaveOutlined" :size="18"></material-icon>Сохранить</button></form></td><td>{{c.type==='room'?'Голосовой':'Текстовый'}}</td><td><span class="select-wrap"><select class="select" :aria-label="'Владелец канала ' + c.name" :value="c.ownerId" :disabled="busy" @change="channelOwner(c,$event.target.value)"><option v-for="m in detail.members" :key="m.userId" :value="m.userId" :disabled="m.isSuspended">{{m.displayName}}</option></select></span></td></tr>
            </tbody></table></div>
            <div class="admin-editor"><h3>Удаление пространства</h3><p>Удаляются каналы и сообщения. Предварительно создайте резервную копию.</p><button class="btn btn-outline chat-danger" :disabled="busy" @click="deleteSpace"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить пространство</button></div>
        </template>
    </section>`
};
