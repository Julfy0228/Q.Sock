import {api} from "../chat-api.js";
import Avatar from "../components/Avatar.js";
import ImageCropInput from "../../components/ImageCropInput.js";
import IconButton from "../../components/IconButton.js";
import TextField from "../../components/TextField.js";
import SpaceRoleSettings from "./SpaceRoleSettings.js";
import DeleteSpaceButton from "./DeleteSpaceButton.js";
export default {
    components:{Avatar,IconButton,TextField,ImageCropInput,SpaceRoleSettings,DeleteSpaceButton},
    props:{space:Object}, emits:["updated","deleted"],
    setup(props,{emit}){
        const rolesOpen = Vue.ref(false);
        const members=Vue.ref([]),people=Vue.ref([]),query=Vue.ref(""),error=Vue.ref(""),busy=Vue.ref(false);
        async function refresh(){ members.value=await api("spaces/"+props.space.id+"/members"); }
        Vue.onMounted(()=>refresh().catch(e=>error.value=e.message));
        Vue.watch(query,(value,_,cleanup)=>{
            let current=true;
            const timer=setTimeout(async()=>{
                try {const found=value.trim()?await api("users?search="+encodeURIComponent(value.trim())):[];if(current)people.value=found.filter(user=>!members.value.some(m=>m.userId===user.id));}
                catch(e){if(current)error.value=e.message;}
            },180);
            cleanup(()=>{current=false;clearTimeout(timer);});
        });
        async function update(person,file){
            if(busy.value)return; busy.value=true;error.value="";
            try {
                if(person){await api("spaces/"+props.space.id+"/members/"+person.id,{method:"PUT",data:{role:"member"}});await refresh();people.value=people.value.filter(p=>p.id!==person.id);}
                else {const data=new FormData();if(file)data.append("file",file);await api("avatars/space/"+props.space.id,{method:file?"POST":"DELETE",data:file?data:undefined});}
                emit("updated");
            }catch(e){error.value=e.message;}finally{busy.value=false;}
        }
        return {members,people,query,error,busy,update,rolesOpen};
    },
    template:`<space-role-settings v-if="rolesOpen" :space-id="space.id"
        :can-manage-administrative-roles="space.canManageAdministrativeRoles"
        @back="rolesOpen = false" @changed="$emit('updated')"></space-role-settings>
      <div v-else class="form">
        <button type="button" class="btn" @click="rolesOpen = true"><material-icon name="BadgeOutlined" :size="18"></material-icon>Роли пространства</button>
        <avatar kind="space" :id="space.id" :name="space.name" :version="space.avatarVersion" :size="56"></avatar>
        <image-crop-input label="Изменить аватар пространства" :disabled="busy" @crop="file => update(null,file)"></image-crop-input>
        <button class="btn chat-danger" :disabled="busy || !space.avatarVersion" @click="update(null,null)"><material-icon name="DeleteOutlineOutlined" :size="18"></material-icon>Удалить аватар</button>
        <template v-if="space.canManageMembers"><text-field label="Добавить участника" placeholder="Имя или @логин" icon="PersonAddOutlined" v-model="query"></text-field>
        <button type="button" class="chat-list-row" v-for="person in people" :disabled="busy" @click="update(person)"><material-icon name="PersonAddOutlined" :size="18"></material-icon>{{person.displayName}} · @{{person.userName}}</button></template>
        <delete-space-button v-if="space.canDelete" :space="space" @deleted="$emit('deleted', $event)"></delete-space-button>
        <p v-if="error" class="feedback" data-kind="error">{{error}}</p></div>`
};
