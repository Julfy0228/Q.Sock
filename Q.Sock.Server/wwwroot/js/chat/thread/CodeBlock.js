import { loadScript } from "../chat-api.js";

import IconButton from "../../components/IconButton.js";
import AttachmentFrame from "./AttachmentFrame.js";

export default {
    components: { IconButton, AttachmentFrame },
    props: { code: String, language: String },
    setup(props) {
        const highlighter = Vue.shallowRef(null);
        void loadScript("highlight.min.js", "hljs").then(value => { highlighter.value = value; }).catch(() => {});
        const markup = Vue.computed(() => {
            const hljs = highlighter.value;
            if (!hljs || !props.language || !hljs.getLanguage(props.language)) return null;
            return hljs.highlight(props.code, { language: props.language, ignoreIllegals: true }).value;
        });
        const copy = () => navigator.clipboard?.writeText(props.code).catch(() => {});
        return { markup, copy };
    },
    template: `<attachment-frame class="chat-code">
        <div class="chat-code-head"><span>{{ language || 'Код' }}</span></div>
        <pre><code v-if="markup" v-html="markup"></code><code v-else>{{ code }}</code></pre>
        <template #actions><icon-button icon="ContentCopyOutlined" label="Копировать" @click="copy"></icon-button></template>
    </attachment-frame>`
};
