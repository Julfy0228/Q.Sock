import { app } from "../js/app.js";

const loginRoute = "/login";
const registerRoute = "/register";

function isRegistrationRoute() {
    return location.pathname.replace(/\/$/, "").toLowerCase() === registerRoute;
}

const browserHeader = "X-QSock-Browser-Session";
const deviceKey = "qsock.browser.device";

function browserDeviceId() {
    try {
        const saved = localStorage.getItem(deviceKey);
        if (saved) return saved;
    } catch {
        // Device identification still works for the current page with storage disabled.
    }

    const bytes = crypto.getRandomValues(new Uint8Array(16));
    const id = "web-" + Array.from(bytes, byte => byte.toString(16).padStart(2, "0")).join("");
    try {
        localStorage.setItem(deviceKey, id);
    } catch {
        // An unavailable storage area must not prevent sign-in.
    }
    return id;
}

function browserSession(operation, signal) {
    return navigator.locks
        ? navigator.locks.request("qsock.browser.session", signal ? { signal } : {}, operation)
        : operation();
}

function post(path, body, mode = "session", signal) {
    const headers = { [browserHeader]: mode };
    if (body) headers["Content-Type"] = "application/json";

    return fetch("/api/auth/" + path, {
        method: "POST",
        headers, signal,
        body: body ? JSON.stringify(body) : undefined
    });
}

async function errorMessage(response, fallback) {
    if (response.status === 429) return "Слишком много попыток. Попробуйте чуть позже.";
    if (response.status === 401) return "Неверный логин или пароль.";

    const problem = await response.json().catch(() => null);
    return problem?.error || Object.values(problem?.errors ?? {}).flat().join(" ") || fallback;
}

function createAuth({ loginRules, registrationRules }) {
    const deviceId = browserDeviceId();
    // Prefer fragment links: the secret is not sent in the initial HTTP request.
    const url = new URL(location.href);
    const fragment = new URLSearchParams(url.hash.slice(1));
    const inviteCode = isRegistrationRoute()
        ? (fragment.get("invite") ?? url.searchParams.get("invite") ?? "").slice(0,128)
        : "";
    if (isRegistrationRoute() && (fragment.has("invite") || url.searchParams.has("invite"))) {
        url.searchParams.delete("invite");
        if (fragment.has("invite")) {
            fragment.delete("invite");
            url.hash = fragment.toString();
        }
        history.replaceState(null, "", url.pathname + url.search + url.hash);
    }
    function resetPasswords(auth) {
        auth.password = "";
        auth.confirmPassword = "";
        auth.showPassword = false;
    }

    return Vue.reactive({
        isRegister: isRegistrationRoute(),
        displayName: "",
        nameTouched: false,
        get rules() {
            return this.isRegister ? registrationRules : loginRules;
        },
        showPassword: false,
        rememberMe: false,
        registrationMode: 0,
        policyKnown: false,
        inviteCode,
        get canRegister() { return this.registrationMode === 1 || this.registrationMode === 2; },
        get needsInvite() { return this.registrationMode === 2; },
        ready: false,
        busy: false,
        login: "",
        password: "",
        confirmPassword: "",
        message: null,

        showMessage(text, kind = "error", invalidCredentials = false) {
            this.message = { text, kind, invalidCredentials };
        },

        clearCredentialError() {
            if (this.message?.invalidCredentials) this.message = null;
        },

        async initialize() {
            try {
                localStorage.removeItem("qsock.browser.accounts");
            } catch {
                // Storage may be disabled.
            }

            const policy = fetch("/api/server", { signal: AbortSignal.timeout(8000) }).then(response => { if (!response.ok) throw new Error("policy"); return response.json(); })
                .then(info => {
                    this.policyKnown = !!info?.policy;
                    this.registrationMode = info?.policy?.registrationMode
                        ?? (info?.policy?.allowRegistration === true ? 1 : 0);
                })
                .catch(() => { this.policyKnown = false; });
            try {
                const signal = AbortSignal.timeout(8000);
                const session = await browserSession(() => post("web/refresh", undefined, "session", signal), signal);
                if (session.ok) {
                    location.replace(location.pathname.toLowerCase() === "/profile" ? "/chats?profile=me" : "/chats");
                    return;
                }
                if (session.status !== 401) this.showMessage("Не удалось восстановить сеанс.");
            } catch {
                this.showMessage("Не удалось подключиться к серверу.");
            }

            await policy;
            if (this.isRegister && !this.policyKnown) {
                this.showMessage("Не удалось проверить режим регистрации. Повторите подключение.", "warning");
            } else if (this.isRegister && !this.canRegister) {
                history.replaceState(null, "", loginRoute);
                this.isRegister = false;
                if (!this.message)
                    this.showMessage("Регистрация на этом сервере закрыта.", "warning");
            } else if (location.pathname.toLowerCase() === "/" || location.pathname.toLowerCase() === "/auth") {
                history.replaceState(null, "", loginRoute + location.search + location.hash);
            }
            this.ready = true;
        },

        syncRoute() {
            document.title = isRegistrationRoute() ? "Регистрация" : "Вход";
            this.isRegister = isRegistrationRoute() && this.canRegister;
            if (this.isRegister && !this.nameTouched) this.displayName = this.login;
            resetPasswords(this);
            this.message = null;
        },

        switchMode(event) {
            if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
            event.preventDefault();
            if (this.busy || !this.canRegister) return;
            history.pushState(null, "", this.isRegister ? loginRoute : registerRoute);
            this.syncRoute();
        },

        async submit() {
            if (this.busy || this.isRegister && !this.policyKnown) return;
            this.message = null;
            const userName = this.login.trim();
            if (!userName) {
                this.showMessage("Введите логин.");
                return;
            }
            if (this.isRegister && this.password !== this.confirmPassword) {
                this.showMessage("Пароли не совпадают.");
                return;
            }

            if (this.isRegister && this.needsInvite && !/^[0-9a-f]{48}$/i.test(this.inviteCode.trim())) {
                this.showMessage("Введите действительный код приглашения.");
                return;
            }

            this.busy = true;
            try {
                const path = this.isRegister ? "register" : "login";
                const persistent = !this.isRegister && this.rememberMe;
                const request = { userName, password: this.password, deviceId, deviceName: "Веб-браузер" };
                if (this.isRegister) {
                    request.displayName = this.displayName;
                    if (this.needsInvite) request.inviteCode = this.inviteCode.trim();
                }
                const response = await browserSession(() => post(path, request, persistent ? "persistent" : "session"));
                if (!response.ok) {
                    const text = await errorMessage(response, "Не удалось выполнить вход.");
                    this.showMessage(text, response.status === 429 ? "warning" : "error",
                        path === "login" && response.status === 401);
                    return;
                }
                this.inviteCode = "";
                location.replace("/chats");
            } catch {
                this.showMessage("Не удалось завершить вход. Попробуйте ещё раз.");
            } finally {
                this.busy = false;
            }
        },

    });
}

const { loginRules, registrationRules } = document.querySelector(".auth-page").dataset;
const auth = createAuth({
    loginRules: JSON.parse(loginRules),
    registrationRules: JSON.parse(registrationRules)
});
app.config.globalProperties.$auth = auth;
document.title = isRegistrationRoute() ? "Регистрация" : "Вход";
window.addEventListener("popstate", () => auth.syncRoute());
void auth.initialize();
