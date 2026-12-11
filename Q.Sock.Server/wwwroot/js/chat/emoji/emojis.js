export const emojis = Vue.shallowRef([]);
let emojiTask;
// Emoji joined into one glyph fit in the same slot as a regular face. Skip sequences
// the installed font and its fallbacks render as separate symbols in the picker.
async function supportedEntries(entries) {
    await document.fonts.load('24px "Q.Sock Emoji"', "😀").catch(() => []);
    const context = document.createElement("canvas").getContext("2d");
    if (!context) return entries;
    context.font = '24px "Q.Sock Emoji", "Segoe UI Emoji", sans-serif';
    const maxGlyphWidth = context.measureText("😀").width * 1.35;
    return entries.filter(([symbol]) => !symbol.includes("\u200D") || context.measureText(symbol).width <= maxGlyphWidth);
}

export function loadEmojis() {
    emojiTask ??= fetch("/lib/chat/emoji-shortcodes.json").then(response => {
        if (!response.ok) throw new Error();
        return response.json();
    }).then(supportedEntries).then(entries => {
        const unique = new Map();
        for (const [symbol, group, aliases] of entries) {
            const key = symbol.normalize("NFC").replaceAll("\uFE0F", "");
            const existing = unique.get(key);
            if (existing) existing[2] = [...new Set([...existing[2], ...aliases])];
            else unique.set(key, [symbol, group, aliases]);
        }
        emojis.value = [...unique.values()];
    }).catch(() => { emojiTask = undefined; });
    return emojiTask;
}

const emojiMap = Vue.computed(() => new Map(emojis.value.flatMap(([symbol, , aliases]) => aliases.map(alias => [alias, symbol]))));
export const emojiForShortcode = code => emojiMap.value.get(code.slice(1, -1).toLowerCase());

export function openEmojiPrefix(text, caret) {
    return text.slice(0, caret).match(/(?<!\\):[\w+\-]+$/)?.[0] || "";
}

export function emojiSuggestions(prefix) {
    const query = prefix.replace(/^:|:$/g, "").toLowerCase();
    if (!query) return [];
    const exact = [], matches = [];
    for (const entry of emojis.value) {
        const aliases = entry[2];
        if (aliases.includes(query)) exact.push(entry);
        else if (matches.length < 8 && aliases.some(alias => alias.startsWith(query))) matches.push(entry);
    }
    return [...exact, ...matches].slice(0, 8);
}
