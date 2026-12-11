import { loadTheme, themeLoadError } from "./resources.js";

const presets = [
    { id: "system", name: "Системная" },
    { id: "light", name: "Светлая" },
    { id: "dark", name: "Тёмная" },
    { id: "midnight", name: "Midnight" }
];

export function createThemePicker() {
    const preferences = window.qsockThemes;
    const system = matchMedia("(prefers-color-scheme: dark)");
    const settings = Vue.reactive({
        mode: preferences.initial,
        presets: presets.map(preset => ({ ...preset })),
        custom: preferences.choices,
        error: ""
    });

    for (const preset of settings.presets) {
        if (preset.id === "system") continue;
        void loadTheme(preset.id).then(theme => {
            if (theme?.name) preset.name = theme.name;
        });
    }

    function showResult(applied) {
        if (applied !== null) settings.error = applied ? "" : themeLoadError;
    }

    void preferences.ready.then(showResult);
    Vue.watch(() => settings.mode, async mode => {
        const applied = await preferences.apply(mode);
        showResult(applied);
        if (applied) preferences.save(mode);
    });
    system.addEventListener("change", () => {
        if (settings.mode === "system") void preferences.apply("system").then(showResult);
    });
    return settings;
}
