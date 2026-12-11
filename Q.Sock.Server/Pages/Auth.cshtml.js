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

function browserSession(operation) {
    return navigator.locks
        ? navigator.locks.request("qsock.browser.session", operation)
        : operation();
}

function post(path, body, mode = "session") {
    const headers = { [browserHeader]: mode };
    if (body) headers["Content-Type"] = "application/json";

    return fetch("/api/auth/" + path, {
        method: "POST",
        headers,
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
        canRegister: false,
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

            const policy = fetch("/api/server").then(response => response.ok ? response.json() : null)
                .then(info => { this.canRegister = info?.policy?.allowRegistration === true; })
                .catch(() => {});
            try {
                const session = await browserSession(() => post("web/refresh"));
                if (session.ok) {
                    location.replace(location.pathname.toLowerCase() === "/profile" ? "/chats?profile=me" : "/chats");
                    return;
                }
                if (session.status !== 401) this.showMessage("Не удалось восстановить сеанс.");
            } catch {
                this.showMessage("Не удалось подключиться к серверу.");
            }

            await policy;
            if (this.isRegister && !this.canRegister) {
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
            if (this.busy) return;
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

            this.busy = true;
            try {
                const path = this.isRegister ? "register" : "login";
                const persistent = !this.isRegister && this.rememberMe;
                const request = { userName, password: this.password, deviceId, deviceName: "Веб-браузер" };
                if (this.isRegister) request.displayName = this.displayName;
                const response = await browserSession(() => post(path, request, persistent ? "persistent" : "session"));
                if (!response.ok) {
                    const text = await errorMessage(response, "Не удалось выполнить вход.");
                    this.showMessage(text, response.status === 429 ? "warning" : "error",
                        path === "login" && response.status === 401);
                    return;
                }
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
window.addEventListener("popstate", () => auth.syncRoute());
void auth.initialize();
