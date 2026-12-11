import EmojiPicker from "./EmojiPicker.js";
import IconButton from "../../components/IconButton.js";
import { emojiSuggestions, loadEmojis, openEmojiPrefix } from "./emojis.js";
import { completeEmoji, emojiHints, handleEmojiPaste } from "./emoji-input.js";
export default {
    components: { EmojiPicker, IconButton },
    props: {modelValue:String, placeholder:String, label:String, maxlength:Number,required:Boolean},
    emits:["update:modelValue"],
    setup(props,{emit}) {
        const input = Vue.ref(null), root = Vue.ref(null), open = Vue.ref(false), caret = Vue.ref(0), index = Vue.ref(0);
        const prefix = Vue.computed(() => openEmojiPrefix(props.modelValue, caret.value));
        const choices = Vue.computed(() => emojiHints.value && !open.value ? emojiSuggestions(prefix.value) : []);
        function pick(symbol) {
            const start = input.value.selectionStart - (open.value ? 0 : prefix.value.length);
            const value = props.modelValue.slice(0,start)+symbol+props.modelValue.slice(input.value.selectionEnd);
            if(value.length>props.maxlength) return;
            emit("update:modelValue",value); open.value=false; caret.value=0;
            Vue.nextTick(()=>{ input.value.focus(); input.value.setSelectionRange(start+symbol.length,start+symbol.length); });
        }
        function key(event) {
            if(event.isComposing || event.shiftKey || !choices.value.length) return;
            if(["Tab","Enter","ArrowRight","ArrowLeft","Escape"].includes(event.key)) {
                event.preventDefault(); event.stopPropagation();
                if(event.key==="Escape") caret.value=0;
                else if(event.key.startsWith("Arrow")) index.value=(index.value+(event.key==="ArrowRight"?1:-1)+choices.value.length)%choices.value.length;
                else pick(choices.value[index.value][0]);
            }
        }
        function close(e){ if(!root.value.contains(e.target)){open.value=false;caret.value=0;} }
        Vue.onMounted(()=>{void loadEmojis();document.addEventListener("pointerdown",close);});
        Vue.onUnmounted(()=>document.removeEventListener("pointerdown",close));
        return {root,input,open,caret,index,choices,key,pick,completeEmoji,handleEmojiPaste};
    },
    template:`<div class="field" ref="root"><span>{{ label }}</span><div class="emoji-field">
        <input ref="input" class="input" :aria-label="label" :placeholder="placeholder" :maxlength="maxlength" :value="modelValue" :required="required"
        @beforeinput="completeEmoji" @paste="handleEmojiPaste"
        @input="$emit('update:modelValue',$event.target.value);caret=$event.target.selectionStart;index=0"
        @click="caret=$event.target.selectionStart;index=0" @keydown="key">
        <icon-button icon="SentimentSatisfiedAltOutlined" label="Выбрать эмодзи" @click="open=!open"></icon-button>
        <emoji-picker v-if="open" @pick="pick"></emoji-picker>
        <div v-else-if="choices.length" class="chat-flyout emoji-suggest"><button type="button" class="chat-icon-btn" v-for="(row,i) in choices" :class="{'chat-active':i===index}" :key="row[0]" @pointerdown.prevent @click="pick(row[0])">{{row[0]}}</button></div>
        </div></div>`
};
