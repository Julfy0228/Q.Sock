export default {
    props:{ kind:String, src:String, title:String },
    template: `<video v-if="kind==='video'" controls playsinline preload="metadata" :aria-label="title" :src="src"></video>
        <audio v-else controls preload="metadata" :aria-label="title" :src="src"></audio>`
};
