import {moduleApi} from "../modules/module-contract.js";
export default {
    props:{lib:Object,item:Object},
    setup(props){
        const urls=Vue.ref([]), element=Vue.ref(null), visible=Vue.ref(false);
        let observer;
        Vue.onMounted(()=>{
            observer=new IntersectionObserver(entries=>{if(entries[0].isIntersecting){visible.value=true;observer.disconnect();}});
            observer.observe(element.value);
        });
        Vue.onUnmounted(()=>observer?.disconnect());
        Vue.watchEffect(clean=>{
            const entry=props.lib.state.entry, ctrl=new AbortController(), loaded=[];
            urls.value=[];
            clean(()=>{ctrl.abort(); loaded.forEach(url=>URL.revokeObjectURL(url));});
            if(!visible.value||!entry)return;
            for(const hash of (props.item.covers||[props.item.cover]).slice(0,4)){
                if(!/^[a-f0-9]{64}$/.test(hash))continue;
                moduleApi(entry.moduleId,entry.dataUrl.replace(/\/library$/,"/covers/"+hash),{},{blob:true,signal:ctrl.signal})
                    .then(blob=>{if(!ctrl.signal.aborted){loaded.push(URL.createObjectURL(blob));urls.value=loaded.slice();}}).catch(()=>{});
            }
        });
        return {urls,element};
    },
    template:'<span ref="element" class="track-art"><img v-for="url in urls" :key="url" :src="url" alt=""><material-icon v-if="!urls.length" name="MusicNoteOutlined" :size="21"></material-icon></span>'
};
