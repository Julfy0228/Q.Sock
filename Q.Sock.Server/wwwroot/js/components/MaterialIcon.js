import { loadMaterialIcons } from "../services/resources.js";

const materialIcons = Vue.shallowRef({});
void loadMaterialIcons().then(icons => {
    if (icons) materialIcons.value = icons;
});

export default {
    props: {
        name: String,
        size: {
            type: Number,
            default: 24
        }
    },

    setup() {
        return { materialIcons, slashId: Vue.useId() };
    },

    template: `
        <svg viewBox="0 0 24 24"
             :width="size"
             :height="size"
             fill="currentColor">

            <template v-if="name === 'HeadsetOffOutlined'">
                <defs><mask :id="slashId"><rect width="24" height="24" fill="white"></rect>
                    <path d="M3 3l18 18" stroke="black" stroke-width="4.3" stroke-linecap="round"></path>
                </mask></defs>
                <g :mask="'url(#' + slashId + ')'">
                    <path v-for="shape in materialIcons.HeadsetOutlined" :d="shape.data" :opacity="shape.opacity"></path>
                </g>
                <path d="M3 3l18 18" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"></path>
            </template>
            <path v-else-if="name === 'MessageReply' || name === 'MessageForward'"
                :transform="name === 'MessageForward' ? 'translate(24 0) scale(-1 1)' : null"
                d="M8.2 6 3.5 10.6l4.7 4.6M3.9 10.6h7.6c5.1 0 7.3 2.8 7.3 8"
                fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"></path>
            <template v-else><path v-for="shape in materialIcons[name]"
                  :d="shape.data"
                  :opacity="shape.opacity">
            </path></template>

        </svg>
    `
};