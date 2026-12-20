import IconButton from "../../components/IconButton.js";
import {resolveUi, fieldKey, safeResource} from "./ui-bindings.js";

const containers=new Set(["Row","Column","Stack","Grid","ScrollView"]);
const styles=new Set(["dock","caption","timeline","primary","player","top","bold","muted","workspace","accent","danger"]);
export default {
    props:{node:Object,scope:Object},
    emits:["dispatch","change"],
    setup(props,{slots,emit}){
        const h=Vue.h;
        return ()=>{
            let remaining=1500;
            function render(node,scope,depth){
                if(!node || depth>16 || --remaining<0)return null;
                const read=value=>resolveUi(value,scope);
                if(node.visible!=null && !read(node.visible))return null;
                const {type,action}=node;
                const value=read(node.value);
                const children=()=>Array.isArray(node.children)?node.children.slice(0,160).map(n=>render(n,scope,depth+1)):[];
                const label=read(node.label);
                const dispatch=v=>{if(action)emit("dispatch",action,v,scope.item);};
                const change=v=>{
                    const key=fieldKey(node.value);
                    if(key)emit("change",key,v);
                    dispatch(v);
                };
                const attrs={class:styles.has(node.style)?"ui-"+node.style:undefined,"aria-label":label};
                if(typeof type==="string" && /^[A-Z][A-Za-z]+$/.test(type) && Object.hasOwn(slots,type))return slots[type]({node,item:scope.item});
                if(containers.has(type))return h("div",{...attrs,class:["ui-"+type.toLowerCase(),attrs.class]},children());
                switch(type){
                    case "List":{
                        const rows=read(node.items);
                        return Array.isArray(rows)?rows.slice(0,500).map(item=>render({type:"Column",children:node.children},{...scope,item},depth+1)):null;
                    }
                    case "Text":return h("span",attrs,String(read(node.text)??""));
                    case "Button":return h("button",{...attrs,type:"button",class:attrs.class||"btn",onClick:()=>dispatch()},node.children?children():String(read(node.text)??label??""));
                    case "IconButton":return h(IconButton,{...attrs,active:value===true,icon:read(node.icon),label,onClick:()=>dispatch()});
                    case "Slider":return h("input",{...attrs,type:"range",min:0,max:Number(read(node.max))||1,step:0.01,value,onInput:e=>change(e.target.valueAsNumber)});
                    case "ProgressBar":return h("progress",{...attrs,max:Number(read(node.max))||1,value});
                    case "Input":return h("input",{...attrs,class:"input",placeholder:label,value,onInput:e=>change(e.target.value)});
                    case "CheckBox":return h("label",[h("input",{type:"checkbox",checked:!!value,onChange:e=>change(e.target.checked)}),label]);
                    case "Select":{
                        const options=read(node.items);
                        return h("select",{...attrs,value,onChange:e=>change(e.target.value)},Array.isArray(options)?options.slice(0,500).map(o=>h("option",{value:o.value},o.label)):[]);
                    }
                    case "Image":case "Avatar":case "Audio":case "Video":{
                        const src=safeResource(value);
                        return src?h(type==="Video"?"video":type==="Audio"?"audio":"img",{...attrs,src,alt:label,controls:true,preload:"metadata"}):null;
                    }
                    case "Dialog":return h("dialog",{...attrs,open:true},children());
                    default:return null;
                }
            }
            return render(props.node,props.scope||{},0);
        };
    }
};
