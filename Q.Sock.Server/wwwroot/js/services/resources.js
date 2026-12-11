const requests = new Map();

export const themeLoadError = "Не удалось загрузить тему.";
const presetColors = ["background", "panel", "surface", "text", "muted", "accent"];

function loadJson(path, message, parse = value => value) {
    if (!requests.has(path)) {
        requests.set(path, fetch(path)
            .then(response => {
                if (!response.ok) throw new Error(`HTTP ${response.status}`);
                return response.json();
            })
            .then(parse)
            .catch(error => {
                requests.delete(path);
                console.error(message, path, error);
                return null;
            }));
    }

    return requests.get(path);
}

export function loadMaterialIcons() {
    return loadJson("/resources/material-icons.json", "Не удалось загрузить значки.");
}

export function loadTheme(mode) {
    return loadJson(`/resources/themes/${mode}.json`, themeLoadError, theme => {
        const isColor = value => typeof value === "string" && /^#[0-9a-f]{6}$/i.test(value);
        if (!presetColors.every(key => isColor(theme?.colors?.[key])) ||
            theme?.avatarColors?.length !== 32 || !theme.avatarColors.every(isColor))
            throw new Error("В JSON темы нет корректной палитры.");
        const name = typeof theme.name === "string" ? theme.name.trim() : "";
        return { name, colors: theme.colors, avatarColors: theme.avatarColors };
    });
}
