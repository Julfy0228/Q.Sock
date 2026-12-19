import IconButton from "./IconButton.js";
export default {
    components:{IconButton}, props:{title:String,busy:Boolean},emits:["close"],
    setup(){const dialog=Vue.ref(null);Vue.onMounted(()=>dialog.value.showModal());return {dialog};},
    template:`<teleport to="body"><dialog class="media-dialog" :aria-label="title" ref="dialog" @cancel.prevent="!busy&&$emit('close')" @click.self="!busy&&$emit('close')">
        <section class="card" @keydown.esc.stop>
            <header><strong>{{title}}</strong><icon-button icon="CloseOutlined" label="Закрыть" :disabled="busy" @click="$emit('close')"></icon-button></header>
            <slot></slot>
        </section></dialog></teleport>`
};
