import { api } from "../chat/chat-api.js";

export default {
    setup() {
        const spaces=Vue.ref([]), detail=Vue.ref(null), busy=Vue.ref(false), error=Vue.ref(""), status=Vue.ref("");
        const name=Vue.ref(""), owner=Vue.ref(""), search=Vue.ref(""), candidates=Vue.ref([]), candidate=Vue.ref("");
        const memberRole=Vue.ref("member"), filter=Vue.ref("");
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
        function open(id){return run(async()=>{detail.value=null; candidates.value=[]; candidate.value=search.value=""; await reload(id);});}
        function close(){detail.value=null; candidates.value=[]; candidate.value=search.value="";}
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
        return {spaces,detail,busy,error,status,name,owner,search,candidates,candidate,memberRole,filter,visibleSpaces,eligible,roleLabel,open,close,rename,findUsers,add,changeMember,remove,assign,transfer,renameChannel,channelOwner,deleteSpace};
    },
    template:`<section class="admin-section">
        <h2>Пространства</h2>
        <p v-if="error" class="feedback" data-kind="error" role="alert">{{error}}</p>
        <p v-if="status" class="feedback" data-kind="success" role="status">{{status}}</p>
        <template v-if="!detail">
            <input class="input" v-model="filter" placeholder="Поиск пространства" aria-label="Поиск пространства">
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th></th></tr></thead><tbody>
                <tr v-for="space in visibleSpaces" :key="space.id"><td>{{space.name}}</td><td><button class="btn" :disabled="busy" @click="open(space.id)">Открыть</button></td></tr>
            </tbody></table><p v-if="!visibleSpaces.length&&!busy" class="text-muted">Пространств нет</p></div>
        </template>
        <template v-else>
            <div class="admin-heading"><h3>{{detail.name}}</h3><button class="btn" :disabled="busy" @click="close">К списку</button></div>
            <div class="admin-editor">
                <form class="form" @submit.prevent="rename"><label class="field">Название<input class="input" v-model.trim="name" required maxlength="100"></label><button class="btn btn-primary" :disabled="busy">Сохранить</button></form>
                <form class="form" @submit.prevent="transfer"><label class="field">Владелец<select class="select" v-model="owner"><option v-for="m in detail.members" :key="m.userId" :value="m.userId" :disabled="m.isSuspended">{{m.displayName}} (@{{m.userName}})</option></select></label><button class="btn" :disabled="busy||owner===detail.ownerId">Передать владение</button></form>
            </div>
            <h3>Участники ({{detail.members.length}})</h3>
            <form class="admin-search" @submit.prevent="findUsers"><input class="input" v-model.trim="search" maxlength="100" placeholder="Найти пользователя по имени или логину"><button class="btn" :disabled="busy">Найти</button></form>
            <form v-if="candidates.length" class="form" @submit.prevent="add"><label class="field">Пользователь<select class="select" required v-model="candidate"><option value="" disabled>Выберите пользователя</option><option v-for="u in candidates" :key="u.id" :value="u.id">{{u.displayName}} (@{{u.userName}})</option></select></label><label class="field">Роль<select class="select" v-model="memberRole"><option value="member">Участник</option><option value="moderator">Модератор</option></select></label><button class="btn" :disabled="busy||!candidate">Добавить</button></form>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Пользователь</th><th>Роль</th><th>Дополнительные роли</th><th></th></tr></thead><tbody>
                <tr v-for="m in detail.members" :key="m.userId"><td><strong>{{m.displayName}}</strong><small>@{{m.userName}}</small><small v-if="m.isSuspended">Заблокирован</small></td>
                <td><span v-if="m.userId===detail.ownerId">{{roleLabel(m.role)}}</span><select v-else class="select" :value="m.role" :disabled="busy||m.isSuspended" @change="changeMember(m,$event.target.value)"><option value="member">Участник</option><option value="moderator">Модератор</option></select></td>
                <td><label v-for="role in detail.roles" :key="role.id" class="checkbox-row"><input type="checkbox" class="checkbox" :checked="m.roleIds.includes(role.id)" :disabled="busy" @change="assign(m,role,$event.target.checked)">{{role.name}}</label><span v-if="!detail.roles.length" class="text-muted">Нет ролей</span></td>
                <td><button class="btn" :disabled="busy||m.userId===detail.ownerId||detail.channels.some(c=>c.ownerId===m.userId)" @click="remove(m)">Исключить</button></td></tr>
            </tbody></table></div>
            <h3>Каналы ({{detail.channels.length}})</h3>
            <div class="admin-table-scroll"><table class="admin-table"><thead><tr><th>Название</th><th>Тип</th><th>Владелец</th></tr></thead><tbody>
                <tr v-for="c in detail.channels" :key="c.id"><td><form class="admin-search" @submit.prevent="renameChannel(c,$event.target.elements.channelName.value)"><input class="input" name="channelName" :value="c.name" required maxlength="100"><button class="btn" :disabled="busy">Сохранить</button></form></td><td>{{c.type==='room'?'Голосовой':'Текстовый'}}</td><td><select class="select" :value="c.ownerId" :disabled="busy" @change="channelOwner(c,$event.target.value)"><option v-for="m in detail.members" :key="m.userId" :value="m.userId" :disabled="m.isSuspended">{{m.displayName}}</option></select></td></tr>
            </tbody></table></div>
            <div class="admin-editor"><h3>Удаление пространства</h3><p>Удаляются каналы и сообщения. Предварительно создайте резервную копию.</p><button class="btn btn-outline" :disabled="busy" @click="deleteSpace">Удалить пространство</button></div>
        </template>
    </section>`
};
