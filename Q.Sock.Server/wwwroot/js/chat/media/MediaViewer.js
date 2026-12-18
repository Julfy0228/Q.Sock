import MediaPlayer from "./MediaPlayer.js";

export default {
    components:{ MediaPlayer },
    props:{ kind:String, src:String, title:String },
    template:`<img v-if="kind==='image'" :src="src" :alt="title" draggable="false">
        <media-player v-else :kind="kind" :src="src" :title="title"></media-player>`
};
