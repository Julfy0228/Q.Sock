import CodeBlock from "./CodeBlock.js";
import MessageSpoiler from "./MessageSpoiler.js";
import { loadMessageMarkdown, parser, renderMessageMarkdown } from "./message-markdown.js";

const graphemes = new Intl.Segmenter(undefined, { granularity: "grapheme" });
const emojiGrapheme = /^(?:\p{Extended_Pictographic}|\p{Emoji_Presentation}|[0-9#*]\uFE0F?\u20E3)/u;
const components = { code: CodeBlock, spoiler: MessageSpoiler };

export default {
    props: { text: String, enlargeEmoji: Boolean },
    setup(props) {
        void loadMessageMarkdown();
        const emojiOnly = Vue.computed(() => {
            if (!props.enlargeEmoji) return false;
            const text = (props.text ?? "").trim();
            return !!text && Array.from(graphemes.segment(text)).every(({ segment }) =>
                !segment.trim() || emojiGrapheme.test(segment));
        });
        return () => {
            const source = props.text ?? "";
            const children = emojiOnly.value || !parser.value
                ? source
                : renderMessageMarkdown(parser.value.parse(source, {}), Vue.h, components);
            return Vue.h("div", {
                class: ["chat-message-text", { "chat-emoji-only": emojiOnly.value }]
            }, children);
        };
    }
};
