import UiTree from "./UiTree.js";

// Only active entries participate. A module can open its own screen, never another module's.
export default {
    props:{name:String,context:Object},
    emits:["open"],
    setup(props,{emit}){
        const host=Vue.inject("moduleHost",null);
        if(!host)return ()=>null;
        return ()=>host.regions.value[props.name]?.map(entry=>{
            const active=host.library.state.entry?.key===entry.key;
            return Vue.h(UiTree,{
                key:entry.key,
                node:entry.regions[props.name],
                scope:{data:props.context,player:active?host.library.scope.player:null},
                onDispatch:(id,value)=>{
                    if(id==="screen.open"){
                        emit("open");
                        host.open(entry,props.context);
                    } else if(active)host.library.dispatch(id,value);
                }
            });
        });
    }
};
