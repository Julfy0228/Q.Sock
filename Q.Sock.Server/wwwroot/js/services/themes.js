(() => {
    const root = document.documentElement;
    const builtIn = new Set(["system", "light", "dark", "midnight"]);
    const requiredKeys = ["background", "panel", "surface", "text", "muted", "accent"];
    const messageKeys = ["error", "warning", "success"];
    const keys = [...requiredKeys, "on-accent", ...messageKeys, "status-online", "status-offline", "logo-bg", "logo-mark"];
    const hex = /^#[0-9a-f]{6}$/i;
    const library = new Map();

    function read(key) {
        try {
            return localStorage.getItem(key);
        } catch {
            return null;
        }
    }

    function readJson(key) {
        try {
            return JSON.parse(read(key));
        } catch {
            return null;
        }
    }

    function luminance(color) {
        const channels = [1, 3, 5].map(offset => {
            const value = Number.parseInt(color.slice(offset, offset + 2), 16) / 255;
            return value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4;
        });
        return 0.2126 * channels[0] + 0.7152 * channels[1] + 0.0722 * channels[2];
    }

    function normalizedTheme(source) {
        const name = source?.name ?? source?.Name;
        const colors = source?.colors ?? source?.Colors;
        if (typeof name !== "string" || !name.trim() || name.trim().length > 60 || !colors) return null;
        const avatarColors = source.avatarColors ?? source.AvatarColors ?? colors.avatarColors;
        if (avatarColors !== undefined &&
            (!Array.isArray(avatarColors) || avatarColors.length !== 32 || !avatarColors.every(value => typeof value === "string" && hex.test(value)))) return null;
        const palette = {};
        for (const key of keys) {
            const value = colors[key];
            if (typeof value === "string" && hex.test(value)) palette[key] = value;
            else if (requiredKeys.includes(key)) return null;
        }
        palette["on-accent"] ??= luminance(palette.accent) > 0.179 ? "#000000" : "#FFFFFF";
        palette["status-online"] ??= palette.accent;
        palette["status-offline"] ??= palette.muted;
        palette["logo-bg"] ??= palette.accent;
        palette["logo-mark"] ??= palette["on-accent"];
        if (avatarColors) palette.avatarColors = [...avatarColors];
        return { name: name.trim(), palette };
    }

    function addTheme(id, source) {
        if (typeof id !== "string" && typeof id !== "number") return;
        const theme = normalizedTheme(source);
        if (theme) library.set("custom:" + id, theme);
    }

    const appearance = readJson("qsock.preference.appearance");
    for (const [id, theme] of Object.entries(appearance?.Themes ?? {}))
        addTheme(id, theme);
    if (!appearance) addTheme("legacy", readJson("qsock.preference.theme"));

    const savedThemes = readJson("themes");
    for (const [id, theme] of Object.entries(savedThemes ?? {}))
        addTheme(theme?.id ?? id, theme);

    function legacySelection() {
        const mode = appearance?.Mode === 1 ? "light" : appearance?.Mode === 2 ? "dark" : "system";
        const dark = mode === "dark" || (mode === "system" && matchMedia("(prefers-color-scheme: dark)").matches);
        const id = "custom:" + (dark ? appearance?.DarkTheme : appearance?.LightTheme);
        if (library.has(id)) return id;
        return library.has("custom:legacy") ? "custom:legacy" : mode;
    }

    function initialSelection() {
        const saved = read("theme");
        if (builtIn.has(saved) || library.has(saved)) return saved;
        if (saved !== null && library.has("custom:" + saved)) return "custom:" + saved;
        return legacySelection();
    }

    const initial = initialSelection();

    const system = matchMedia("(prefers-color-scheme: dark)");
    let revision = 0;
    let avatarColors = [];

    function setPalette(mode, colors) {
        root.dataset.theme = mode;
        if (colors.avatarColors) {
            avatarColors = colors.avatarColors;
            window.dispatchEvent(new Event("qsock:avatar-palette"));
        }
        for (const key of keys) {
            const color = colors[key];
            if (typeof color === "string" && hex.test(color)) root.style.setProperty("--" + key, color);
            else root.style.removeProperty("--" + key);
        }
        window.dispatchEvent(new Event("qsock:theme"));
    }

    function paletteSettings(mode) {
        const custom = library.get(mode)?.palette;
        const base = custom
            ? (luminance(custom.background) > 0.179 ? "light" : "dark")
            : mode === "system" ? (system.matches ? "dark" : "light") : mode === "midnight" ? "dark" : mode;
        return { base, custom };
    }

    async function resolvePalette(mode) {
        const { base, custom } = paletteSettings(mode);
        if (custom?.avatarColors && messageKeys.every(key => custom[key])) return custom;

        const { loadTheme } = await import("./resources.js");
        const preset = await loadTheme(mode === "midnight" ? mode : base);
        return preset ? { ...preset.colors, avatarColors: preset.avatarColors, ...custom } : custom;
    }

    async function apply(mode) {
        const request = ++revision;
        const { base, custom } = paletteSettings(mode);
        if (custom) setPalette(base, custom);
        else if (!root.dataset.theme) root.dataset.theme = base;
        const palette = await resolvePalette(mode);
        if (request !== revision) return null;
        if (!palette) return false;
        setPalette(base, palette);
        return true;
    }

    function removePalette(mode) {
        if (!library.has(mode)) return;
        const id = mode.slice(7);
        const saved = readJson("themes") ?? {};
        for (const [key, theme] of Object.entries(saved)) {
            if (String(theme?.id ?? key) === id) delete saved[key];
        }
        localStorage.setItem("themes", JSON.stringify(saved));

        const previous = readJson("qsock.preference.appearance");
        if (previous?.Themes && Object.hasOwn(previous.Themes, id)) {
            delete previous.Themes[id];
            localStorage.setItem("qsock.preference.appearance", JSON.stringify(previous));
        }
        if (!previous && id === "legacy") localStorage.removeItem("qsock.preference.theme");
        library.delete(mode);
    }

    const ready = apply(initial);

    window.qsockThemes = {
        initial,
        get avatarColors() { return avatarColors; },
        get choices() { return Array.from(library, ([id, theme]) => ({ id, name: theme.name })); },
        storePalette(name, colors, mode) {
            const data = normalizedTheme({name, colors});
            if (!data) throw new Error("Укажите название и корректные цвета темы.");
            const saved = readJson("themes") || {};
            const id = mode.startsWith("custom:") && library.get(mode)?.name === name ? mode.slice(7) : (crypto.randomUUID?.() || Array.from(crypto.getRandomValues(new Uint8Array(16)), x => x.toString(16).padStart(2,"0")).join(""));
            const { avatarColors, ...palette } = data.palette;
            const entry = {id, name: data.name, colors: palette, avatarColors};
            localStorage.setItem("themes", JSON.stringify({...saved, [id]:entry}));
            addTheme(id,entry); return "custom:"+id;
        },
        removePalette,
        validateTheme: normalizedTheme,
        resolvePalette,
        ready,
        apply,
        save(mode) {
            try {
                localStorage.setItem("theme", mode);
            } catch {
                // Keep the theme active on this page even if storage is unavailable.
            }
        }
    };
})();
