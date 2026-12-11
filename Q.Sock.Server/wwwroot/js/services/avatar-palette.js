export const avatarPaletteKey = Symbol("avatar-palette");
const activePalette = Vue.shallowRef(window.qsockThemes?.avatarColors ?? []);

window.addEventListener("qsock:avatar-palette", () => {
    activePalette.value = window.qsockThemes.avatarColors;
});

export function useAvatarPalette() {
    return Vue.inject(avatarPaletteKey, activePalette);
}

