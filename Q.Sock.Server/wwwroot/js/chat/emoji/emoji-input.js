import { getSelection, replaceSelection } from "../../components/text-selection.js";
import { emojiForShortcode } from "./emojis.js";

const key = "qsock.emoji.text-mode";
const modes = new Set(["auto", "suggestions", "off"]);

function readMode() {
    try {
        const mode = localStorage.getItem(key);
        if (modes.has(mode)) return mode;
    } catch { }
    return "auto";
}

export const emojiMode = Vue.ref(readMode());
export const emojiHints = Vue.computed(() => emojiMode.value !== "off");

export function setEmojiMode(mode) {
    if (!modes.has(mode)) return;
    emojiMode.value = mode;
    try { localStorage.setItem(key, mode); } catch { }
}

window.addEventListener("storage", event => {
    if (event.key === key || event.key === null) emojiMode.value = readMode();
});

// Literal code and URLs retain their original characters.
const tokens = /(^ {0,3}~{3,}[^\n]*\n[\s\S]*?(?:^ {0,3}~{3,}[ \t]*(?=\n|$)|(?![\s\S])))|(\x60+)(?:[\s\S]*?\2(?!\x60)|(?![\s\S]))|(?:https?:\/\/|www\.)[^\s<>]+|\\:[\w+\-]+:|(:[a-z0-9_+\-]+:)/gim;

function replacementFor({ start, value }, text) {
    if (emojiMode.value !== "auto" || !text.includes(":")) return null;

    // Include the prefix so a pasted or typed colon can complete the code just before the caret.
    const head = value.slice(0, start) + text;
    let first = start;
    let offset = start;
    let result = "";
    let changed = false;
    for (const match of head.matchAll(tokens)) {
        const [token, , , shortcode] = match;
        const end = match.index + token.length;
        if (!shortcode || end <= start) continue;
        const emoji = emojiForShortcode(shortcode);
        if (!emoji) continue;
        if (!changed && match.index < first) first = offset = match.index;
        result += head.slice(offset, match.index) + emoji;
        offset = end;
        changed = true;
    }
    return changed ? { start: first, text: result + head.slice(offset) } : null;
}

function apply(input, selection, patch) {
    return replaceSelection(input, { start: patch.start, end: selection.end }, patch.text);
}

export function completeEmoji(event) {
    if (!event.cancelable || event.isComposing || event.inputType !== "insertText" || !event.data?.endsWith(":")) return;
    const input = event.currentTarget;
    const selection = getSelection(input);
    const patch = replacementFor(selection, event.data);
    if (patch && apply(input, selection, patch)) event.preventDefault();
}

export function insertEmojiPaste(input, selection, text) {
    const patch = replacementFor(selection, text);
    return patch ? apply(input, selection, patch) : replaceSelection(input, selection, text);
}

export function handleEmojiPaste(event) {
    const input = event.currentTarget;
    const text = event.clipboardData?.getData("text/plain");
    if (!event.cancelable || !text) return;
    const selection = getSelection(input);
    const patch = replacementFor(selection, text);
    if (patch && apply(input, selection, patch)) event.preventDefault();
}

