export default {
    props:{file:Object,accept:String,label:String},emits:["select"],
    template:`<label class="btn" tabindex="0" @keydown.enter.prevent="$refs.input.click()" @keydown.space.prevent="$refs.input.click()">
        <material-icon name="AttachFileOutlined" :size="18"></material-icon>{{file?.name||label}}
        <input ref="input" hidden type="file" :accept="accept" @change="$emit('select',$event)">
    </label>`
};
