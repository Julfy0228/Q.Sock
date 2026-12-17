const scripts = new Map();
let accessToken;
let refreshTask;

export async function refreshSession() {
    if (!refreshTask) {
        const refresh = async () => {
            const response = await fetch("/api/auth/web/refresh", {
                method: "POST",
                headers: { "X-QSock-Browser-Session": "session" }
            });
            if (response.status === 401) {
                location.replace("/login");
                throw new Error("Сеанс завершён.");
            }
            if (!response.ok) throw new Error("Не удалось восстановить сеанс.");
            accessToken = (await response.json()).accessToken;
            return accessToken;
        };
        refreshTask = (navigator.locks ? navigator.locks.request("qsock.browser.session", refresh) : refresh())
            .finally(() => { refreshTask = undefined; });
    }
    return refreshTask;
}

export async function token() {
    if (accessToken) {
        try {
            const data = accessToken.split(".")[1].replace(/-/g, "+").replace(/_/g, "/");
            if (JSON.parse(atob(data)).exp - Date.now() / 1000 > 30) return accessToken;
        } catch { }
    }
    return refreshSession();
}

export async function api(path, { method = "GET", data, blob, signal, redirect } = {}) {
    const body = data instanceof FormData ? data : data == null ? undefined : JSON.stringify(data);
    async function send(key) {
        const headers = { Authorization: "Bearer " + key };
        if (typeof body === "string") headers["Content-Type"] = "application/json";
        return fetch("/api/" + path, { method, headers, body, signal, redirect });
    }
    const key = await token();
    let response = await send(key);
    if (response.status === 401) response = await send(accessToken !== key ? await token() : await refreshSession());
    if (!response.ok) {
        const error = await response.json().catch(() => null);
        const failure = new Error(error?.error || Object.values(error?.errors ?? {}).flat().join(" ") || "Не удалось выполнить запрос.");
        failure.status = response.status;
        throw failure;
    }
    if (blob) return response.blob();
    if (response.status !== 204) return response.json();
}

export async function forwardMessages(messages, chatId, operations) {
    let result;
    for (const message of messages) {
        const key = chatId + "/" + message.id;
        if (!operations.has(key)) operations.set(key, operationId());
        result = await api("messages/" + message.id + "/forward", {
            method: "POST", data: { chatId, clientOperationId: operations.get(key) }
        });
    }
    return result;
}

export function loadScript(name, globalName) {
    if (!scripts.has(name)) {
        scripts.set(name, new Promise((resolve, reject) => {
            const script = document.createElement("script");
            script.src = "/lib/chat/" + name;
            script.onload = () => window[globalName] ? resolve(window[globalName]) : reject(new Error("Библиотека недоступна."));
            script.onerror = () => reject(new Error("Не удалось загрузить " + name + "."));
            document.head.append(script);
        }).catch(error => {
            scripts.delete(name);
            throw error;
        }));
    }
    return scripts.get(name);
}

export function operationId() {
    const bytes = crypto.getRandomValues(new Uint8Array(16));
    bytes[6] = (bytes[6] & 15) | 64;
    bytes[8] = (bytes[8] & 63) | 128;
    const hex = Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    return hex.replace(/^(........)(....)(....)(....)/, "$1-$2-$3-$4-");
}

export function attach(file, chatId, kind) {
    const data = new FormData();
    data.append("file", file);
    if (kind) data.append("kind", kind);
    return api("chats/" + chatId + "/files", { method: "POST", data });
}

const avatarUrls = new Map();

export function avatarUrl(id, version, kind = "user") {
    if (!id || !version) return Promise.resolve(null);
    const route = "avatars/" + (kind === "space" ? "space/" : "") + id + "/" + version;
    if (!avatarUrls.has(route)) {
        avatarUrls.set(route, api(route, { blob: true }).then(URL.createObjectURL).catch(() => {
            avatarUrls.delete(route);
            return null;
        }));
    }
    return avatarUrls.get(route);
}

export { timeLabel, dayLabel, shortDate } from "../services/date-labels.js";
