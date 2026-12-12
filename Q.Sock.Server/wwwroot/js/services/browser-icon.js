import { logoMark } from "../components/QSockLogo.js";

let unreadCount = 0;
const hexColor = /^#[0-9a-f]{6}$/i;

function color(style, property, fallback) {
    const value = style.getPropertyValue(property).trim();
    return hexColor.test(value) ? value : fallback;
}

export function setBrowserIcon(count = unreadCount) {
    unreadCount = count;
    const icon = document.querySelector('link[rel="icon"]');
    if (!icon) return;

    const style = getComputedStyle(document.documentElement);
    const background = color(style, "--logo-bg", "#007ACC");
    const mark = color(style, "--logo-mark", "#FFFFFF");
    const label = unreadCount > 99 ? "99+" : String(unreadCount);
    const badge = unreadCount > 0
        ? `<rect x="36" y="58" width="64" height="42" rx="13" fill="#C31434"/><text x="68" y="80"
            fill="#FFFFFF" font-family="sans-serif" font-size="${label.length > 2 ? 26 : 34}" font-weight="700"
            text-anchor="middle" dominant-baseline="central">${label}</text>`
        : "";
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100">
        <circle cx="50" cy="50" r="47" fill="${background}"/>
        <path d="${logoMark}" fill="none" stroke="${mark}" stroke-width="10.5" stroke-linecap="round"/>
        ${badge}</svg>`;
    const href = "data:image/svg+xml," + encodeURIComponent(svg);
    if (icon.getAttribute("href") === href) return;
    icon.type = "image/svg+xml";
    icon.setAttribute("sizes", "any");
    icon.setAttribute("href", href);
}
