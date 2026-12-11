import { articlePath, docsUrl } from "../services/help.js";

const { h } = Vue;
const inlineTokens = /(\x60[^\x60\r\n]+\x60)|!\[([^\]\n]*)\]\(([^)\s]+)\)|\[((?:!\[[^\]\n]*\]\([^)\s]+\))|[^\]\n]+)\]\(([^)\s]+)\)|(\*\*[^*\n]+\*\*)|(\*[^*\n]+\*)/g;
const heading = /^(#{1,6})\s+(.+)$/;
const list = /^\s*((?:[-+*])|\d+[.)])\s+(.+)$/;
const fence = /^(?:\x60{3}|~{3})/;

function inline(text, path, open) {
    const nodes = [];
    let offset = 0;
    for (const match of text.matchAll(inlineTokens)) {
        const [token, code, alt, source, label, href, bold, emphasis] = match;
        if (match.index > offset) nodes.push(text.slice(offset, match.index));
        if (code) nodes.push(h("code", code.slice(1, -1)));
        else if (source) {
            const url = docsUrl(source, path);
            nodes.push(url ? h("img", { src: url.href, alt, loading: "lazy", referrerpolicy: "no-referrer" }) : alt);
        } else if (href) {
            const url = docsUrl(href, path);
            const content = inline(label, path, open);
            const article = url && articlePath(url);
            if (article) {
                nodes.push(h("a", {
                    href: url.href,
                    onClick(event) {
                        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
                        event.preventDefault();
                        open(article, url.hash);
                    }
                }, content));
            } else if (url) nodes.push(h("a", { href: url.href, target: "_blank", rel: "noopener noreferrer" }, content));
            else nodes.push(...content);
        } else if (bold) nodes.push(h("strong", bold.slice(2, -2)));
        else nodes.push(h("em", emphasis.slice(1, -1)));
        offset = match.index + token.length;
    }
    if (offset < text.length) nodes.push(text.slice(offset));
    return nodes;
}

function renderBlocks(markdown, path, open) {
    const lines = markdown.replace(/\r\n?/g, "\n").split("\n");
    const renderInline = text => inline(text, path, open);
    const blocks = [];
    let cursor = 0;
    while (cursor < lines.length) {
        const line = lines[cursor++];
        if (!line.trim()) continue;
        const title = line.match(heading);
        if (title) {
            const [, prefix, text] = title;
            const id = text.toLowerCase().replace(/[^\p{L}\p{N} -]/gu, "").replaceAll(" ", "-");
            blocks.push(h("h" + prefix.length, { id }, renderInline(text)));
        } else if (fence.test(line)) {
            const body = [];
            while (cursor < lines.length && !fence.test(lines[cursor])) body.push(lines[cursor++]);
            if (cursor < lines.length) cursor++;
            blocks.push(h("pre", [h("code", body.join("\n"))]));
        } else if (list.test(line)) {
            let item = line.match(list);
            const ordered = /^\d/.test(item[1]);
            const children = [];
            while (item && /^\d/.test(item[1]) === ordered) {
                const task = item[2].match(/^\[([ xX])\]\s+(.+)$/);
                const content = renderInline(task ? task[2] : item[2]);
                if (task) content.unshift(h("input", { type: "checkbox", checked: task[1] !== " ", disabled: true }));
                children.push(h("li", { class: task ? "help-task" : undefined }, content));
                item = lines[cursor]?.match(list);
                if (item && /^\d/.test(item[1]) === ordered) cursor++;
            }
            const start = ordered ? Number.parseInt(line.match(list)[1], 10) : undefined;
            blocks.push(h(ordered ? "ol" : "ul", { start }, children));
        } else if (line.startsWith("> ")) {
            const quote = [line.slice(2)];
            while (lines[cursor]?.startsWith("> ")) quote.push(lines[cursor++].slice(2));
            blocks.push(h("blockquote", renderInline(quote.join(" "))));
        } else {
            const paragraph = [line];
            while (lines[cursor]?.trim()
                && !heading.test(lines[cursor]) && !fence.test(lines[cursor])
                && !list.test(lines[cursor]) && !lines[cursor].startsWith("> ")) paragraph.push(lines[cursor++]);
            blocks.push(h("p", renderInline(paragraph.join(" "))));
        }
    }
    return blocks;
}

export default {
    props: { source: String, path: String },
    emits: ["open"],
    render() {
        return h("article", { class: "help-article" },
            renderBlocks(this.source, this.path, (path, hash) => this.$emit("open", path, hash)));
    }
};
