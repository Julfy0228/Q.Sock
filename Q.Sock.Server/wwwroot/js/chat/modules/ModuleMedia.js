import MediaViewer from "../media/MediaViewer.js";
import { moduleApi } from "./module-contract.js";
export default {
    components:{ MediaViewer },
    props:{entry:Object,item:Object,context:Object},
    setup(props){
        const src=Vue.ref(""), error=Vue.ref(false);
        Vue.watch(()=>[props.item.url,props.item.kind],async ([url,kind],_,cleanup)=>{
            const controller=new AbortController();
            src.value="";error.value=false;
            cleanup(()=>{controller.abort();if(src.value) URL.revokeObjectURL(src.value);});
            if(!["image","audio","video"].includes(kind))return;
            try {
                const blob=await moduleApi(props.entry.moduleId,url,props.context,{blob:true,signal:controller.signal});
                if(!blob.type.startsWith(kind+"/")) throw new Error();
                if(!controller.signal.aborted)src.value=URL.createObjectURL(blob);
            } catch { if(!controller.signal.aborted)error.value=true; }
        },{immediate:true});
        return {src,error};
    },
    template:`<div class="module-media"><media-viewer v-if="src" :kind="item.kind" :src="src" :title="item.title"></media-viewer>
        <span v-else-if="error">Медиафайл недоступен</span></div>`
};
