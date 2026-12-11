export const docsRoot = new URL("https://raw.githubusercontent.com/Julfy0228/Q.Sock.Docs/main/docs/");
const files = new Map();

function request(url) {
    return fetch(url, { credentials: "omit", signal: AbortSignal.timeout(10000) }).then(response => {
        if (!response.ok) throw new Error("Справка временно недоступна.");
        return response.text();
    });
}

export function articlePath(url) {
    if (url.origin !== docsRoot.origin || !url.pathname.startsWith(docsRoot.pathname)) return null;
    const path = url.pathname.slice(docsRoot.pathname.length);
    return path.endsWith(".md") ? path : null;
}

export function docsUrl(value, current = "") {
    if (typeof value !== "string" || !value.trim() || value.startsWith("//")) return null;
    try {
        const url = value.startsWith("/")
            ? new URL(value.slice(1), docsRoot)
            : new URL(value, new URL(current, docsRoot));
        return url.protocol === "https:" ? url : null;
    } catch {
        return null;
    }
}

export function loadArticle(path) {
    const url = docsUrl(path);
    if (!url || articlePath(url) !== path) throw new Error("Статья не найдена.");
    if (!files.has(path)) files.set(path, request(url).catch(error => {
        files.delete(path);
        throw error;
    }));
    return files.get(path);
}

let indexRequest;
export function loadHelpIndex() {
    indexRequest ??= request(new URL("navigation.json", docsRoot)).then(text => {
        const index = JSON.parse(text);
        if (!Array.isArray(index.pages)) throw new Error("Не удалось прочитать оглавление.");
        const pages = index.pages.filter(page => {
            const url = docsUrl(page?.path);
            return !page?.requiresModule && url && articlePath(url) === page.path && typeof page.title === "string" && page.title.trim();
        });
        if (!pages.length) throw new Error("В справке нет статей.");
        return { pages, home: pages.some(page => page.path === index.home) ? index.home : pages[0].path };
    }).catch(error => {
        indexRequest = undefined;
        throw error;
    });
    return indexRequest;
}
