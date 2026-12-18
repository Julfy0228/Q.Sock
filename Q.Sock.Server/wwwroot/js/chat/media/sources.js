import {deviceFetch} from "./deviceFetch.js";
function secure(value, base) {
    if (!value) return null;
    const url = new URL(value, base);
    if (url.protocol !== "https:" || url.username || url.password) throw new Error("Недопустимый адрес источника");
    return url.href;
}

export function parseTracks(source, html, base) {
    const template = document.createElement("template");
    template.innerHTML = html;
    const tracks = [];
    for (const node of template.content.querySelectorAll(source.selector)) {
        const read = pattern => {
            const [selector, attr] = pattern.split("@");
            const part = selector ? node.querySelector(selector) : node;
            return (attr ? part?.getAttribute(attr) : part?.textContent)?.trim();
        };
        try {
            const title = read(source.title), artist = read(source.artist);
            const url = secure(read(source.audio),base);
            if (title && url) tracks.push({ id:url, title:title.slice(0,120), artist:artist?.slice(0,120) || "Неизвестный исполнитель",
                url, source:source.name });
        } catch { continue; }
        if (tracks.length === 30) break;
    }
    return tracks;
}

export async function searchSource(source, text, signal) {
    const url = secure(source.url.replace("{query}",encodeURIComponent(text)));
    const response = await deviceFetch(url,false,AbortSignal.any([signal, AbortSignal.timeout(12000)]));
    const html = response.text;
    if (html.length > 3000000) throw new Error("Слишком большой ответ");
    return parseTracks(source,html,response.url);
}

export function mergeTracks(...groups) {
    const seen = new Set();
    return groups.flat().filter(track => {
        const key = [track.artist,track.title].map(v=>v.normalize("NFKC").toLowerCase().trim().replace(/\s+/g," ")).join("\n");
        if (seen.has(key)) return false;
        seen.add(key);
        return true;
    });
}
