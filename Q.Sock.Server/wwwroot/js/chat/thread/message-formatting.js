import { asPlainMessage } from "./message-markdown.js";
import { replaceSelection } from "../../components/text-selection.js";
export { getSelection, replaceSelection } from "../../components/text-selection.js";

export const formats = [
    { id: "bold", label: "Жирный", code: "KeyB", marker: "**" },
    { id: "italic", label: "Курсив", code: "KeyI", marker: "_" },
    { id: "underline", label: "Подчёркнутый", code: "KeyU", marker: "++" },
    { id: "strike", label: "Зачёркнутый", code: "KeyX", shift: true, marker: "~~" },
    { id: "quote", label: "Цитата", code: "Period", shift: true },
    { id: "code", label: "Моноширинный", code: "KeyM", shift: true },
    { id: "spoiler", label: "Скрытый текст", code: "KeyP", shift: true, marker: "||" },
    { id: "link", label: "Добавить ссылку", code: "KeyK" },
    { id: "date", label: "Дата и время", code: "KeyD", shift: true },
    { id: "plain", label: "Без форматирования", code: "KeyN", shift: true }
];

export function shortcutLabel(key, shift = false) {
    return (navigator.platform.startsWith("Mac") ? "⌘" : "Ctrl+") + (shift ? "Shift+" : "") + key;
}

function wrapSelection(input, selection, text, prefix, suffix = prefix) {
    const { start, end, value } = selection;
    if (text.startsWith(prefix) && text.endsWith(suffix) && text.length >= prefix.length + suffix.length) {
        const bare = text.slice(prefix.length, text.length - suffix.length);
        return replaceSelection(input, selection, bare, 0, bare.length);
    }
    if (start >= prefix.length && value.slice(start - prefix.length, start) === prefix && value.startsWith(suffix, end))
        return replaceSelection(input, { start: start - prefix.length, end: end + suffix.length }, text, 0, text.length);

    return replaceSelection(input, selection, prefix + text + suffix, prefix.length, prefix.length + text.length);
}

function quoteSelection(input, { start, end, value }) {
    const first = start > 0 ? value.lastIndexOf("\n", start - 1) + 1 : 0;
    const searchFrom = end > start && value[end - 1] === "\n" ? end - 1 : end;
    const newline = value.indexOf("\n", searchFrom);
    const last = newline < 0 ? value.length : newline;
    const lines = value.slice(first, last).split("\n");
    const alreadyQuoted = lines.every(line => /^> ?/.test(line));
    const replacement = lines.map(line => alreadyQuoted ? line.replace(/^> ?/, "") : "> " + line).join("\n");
    return replaceSelection(input, { start: first, end: last }, replacement,
        start === end ? replacement.length : 0, replacement.length);
}

function formatLines(input, selection, text, marker) {
    const leading = text.match(/^\s*/)[0];
    const trailing = text.slice(leading.length).match(/\s*$/)[0];
    const inner = text.slice(leading.length, text.length - trailing.length);
    if (!inner) return wrapSelection(input, selection, text, marker);
    const { start, end } = selection;
    if (!text.includes("\n"))
        return wrapSelection(input, { ...selection, start: start + leading.length, end: end - trailing.length }, inner, marker);

    const lines = inner.split("\n");
    const wrap = lines.every(line => !line.trim() || line.trim().startsWith(marker) && line.trim().endsWith(marker));
    const result = lines.map(line => line.replace(/^(\s*)(.*?)(\s*)$/, (whole, left, content, right) => {
        if (!content) return whole;
        return left + (wrap ? content.slice(marker.length, -marker.length) : marker + content + marker) + right;
    })).join("\n");
    return replaceSelection(input, selection, leading + result + trailing, leading.length, leading.length + result.length);
}

export function applyFormat(input, selection, format) {
    const text = selection.value.slice(selection.start, selection.end);
    if (format.id === "quote") return quoteSelection(input, selection);
    if (format.id === "plain") {
        const plain = asPlainMessage(text);
        return replaceSelection(input, selection, plain, 0, plain.length);
    }
    if (format.id === "code") {
        const longestRun = Math.max(0, ...Array.from(text.matchAll(/`+/g), match => match[0].length));
        const marker = "`".repeat(Math.max(text.includes("\n") ? 3 : 1, longestRun + 1));
        if (text.includes("\n")) {
            const prefix = selection.start > 0 && selection.value[selection.start - 1] !== "\n" ? "\n" : "";
            const suffix = selection.end < selection.value.length && selection.value[selection.end] !== "\n" ? "\n" : "";
            return wrapSelection(input, selection, text, prefix + marker + "\n", "\n" + marker + suffix);
        }
        const pad = text.startsWith("`") || text.endsWith("`") ? " " : "";
        return wrapSelection(input, selection, text, marker + pad, pad + marker);
    }
    return formatLines(input, selection, text, format.marker);
}

export function escapeLinkLabel(text) {
    return text.replace(/[\\[\]`*_~+|]/g, "\\$&").replace(/\s+/g, " ");
}
