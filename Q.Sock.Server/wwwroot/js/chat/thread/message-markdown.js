import { loadScript } from "../chat-api.js";

export function messageLink(value) {
    try {
        const url = new URL(value);
        return (url.protocol === "http:" || url.protocol === "https:") && !url.username && !url.password ? url : null;
    } catch { return null; }
}

const dateMarker = /^\[\[date:(\d{4}-\d\d-\d\dT\d\d:\d\d(?::\d\d(?:\.\d{3})?)?Z)\]\]/;
const dateFormat = new Intl.DateTimeFormat("ru", { dateStyle: "medium", timeStyle: "short" });

function dateRule(state, silent) {
    const match = dateMarker.exec(state.src.slice(state.pos, state.posMax));
    if (!match || !Number.isFinite(Date.parse(match[1]))) return false;
    if (!silent) state.push("message_date", "time", 0).content = match[1];
    state.pos += match[0].length;
    return true;
}

function pairedRule(marker, name, tag) {
    return function parsePair(state, silent) {
        const start = state.pos;
        if (!state.src.startsWith(marker, start) || state.level >= state.md.options.maxNesting) return false;
        const contentStart = start + marker.length;
        let end = state.src.indexOf(marker, contentStart);
        while (end >= 0 && state.src[end - 1] === "\\") end = state.src.indexOf(marker, end + marker.length);
        if (end <= contentStart || end + marker.length > state.posMax) return false;
        const content = state.src.slice(contentStart, end);
        if (!content.trim() || content.includes("\n")) return false;
        if (!silent) {
            state.push(name + "_open", tag, 1);
            const originalEnd = state.posMax;
            state.pos = contentStart;
            state.posMax = end;
            state.md.inline.tokenize(state);
            state.posMax = originalEnd;
            state.push(name + "_close", tag, -1);
        }
        state.pos = end + marker.length;
        return true;
    };
}

function inlineText(state, silent) {
    const text = /^[^\n!#$%&*+\-:<=>@[\\\]^_`{|}~]+/.exec(state.src.slice(state.pos, state.posMax))?.[0];
    if (!text) return false;
    if (!silent) state.pending += text;
    state.pos += text.length;
    return true;
}

export const parser = Vue.shallowRef(null);
let loadingParser;

export function loadMessageMarkdown() {
    loadingParser ??= loadScript("markdown-it.min.js", "markdownit").then(create => {
        const md = create({ html: false, breaks: true, linkify: true, maxNesting: 12 });
        md.validateLink = href => !!messageLink(href);
        md.disable(["image"]);
        md.linkify.set({ fuzzyLink: false, fuzzyEmail: false });
        md.inline.ruler.at("text", inlineText);
        md.inline.ruler.before("text", "message_date", dateRule);
        md.inline.ruler.before("text", "message_underline", pairedRule("++", "u", "u"));
        md.inline.ruler.before("text", "message_spoiler", pairedRule("||", "spoiler", "span"));
        parser.value = md;
    }).catch(() => { loadingParser = undefined; });
    return loadingParser;
}

const allowedTags = new Set([
    "p", "strong", "em", "u", "s", "blockquote", "ul", "ol", "li", "h1", "h2", "h3",
    "h4", "h5", "h6", "a", "table", "thead", "tbody", "tr", "th", "td"
]);

export function renderMessageMarkdown(tokens, h, components) {
    const root = [];
    const stack = [{ children: root }];
    for (const token of tokens) {
        const frame = stack.at(-1);
        if (token.type === "inline") frame.children.push(...renderMessageMarkdown(token.children, h, components));
        else if (token.type === "text") frame.children.push(token.content);
        else if (["hardbreak", "softbreak"].includes(token.type)) frame.children.push(h("br"));
        else if (token.type === "hr") frame.children.push(h("hr"));
        else if (token.type === "code_inline") frame.children.push(h("code", token.content));
        else if (["fence", "code_block"].includes(token.type))
            frame.children.push(h(components.code, { code: token.content.replace(/\r?\n$/, ""), language: token.info.trim().split(/\s+/)[0] }));
        else if (token.type === "message_date")
            frame.children.push(h("time", { datetime: token.content }, dateFormat.format(new Date(token.content))));
        else if (token.nesting === 1) stack.push({ token, children: [] });
        else if (token.nesting === -1 && stack.length > 1) {
            const { token: opening, children } = stack.pop();
            const parent = stack.at(-1).children;
            const attrs = {};
            if (opening.type === "spoiler_open") parent.push(h(components.spoiler, null, () => children));
            else if (!opening.hidden && allowedTags.has(opening.tag)) {
                if (opening.tag === "a") {
                    const url = messageLink(opening.attrGet("href"));
                    if (!url) { parent.push(...children); continue; }
                    Object.assign(attrs, { href: url.href, target: "_blank", rel: "noopener noreferrer" });
                }
                if (opening.tag === "ol" && opening.attrGet("start")) attrs.start = opening.attrGet("start");
                parent.push(h(opening.tag, attrs, children));
            } else parent.push(...children);
        }
    }
    return root;
}

export function asPlainMessage(text) {
    if (!parser.value) return text;
    function flatten(tokens) {
        return tokens.map(token => {
            if (token.children) return flatten(token.children);
            if (token.type === "message_date") return dateFormat.format(new Date(token.content));
            if (token.type === "paragraph_close" || token.type === "softbreak" || token.type === "hardbreak") return "\n";
            if (token.type === "text" || token.type === "code_inline" || token.type === "fence" || token.type === "code_block") return token.content;
            return "";
        }).join("");
    }
    return flatten(parser.value.parse(text, {})).trimEnd();
}
