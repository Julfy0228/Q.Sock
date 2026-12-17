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
    const label = String(Math.min(999, Math.max(0, unreadCount)));
    const height = 39;
    const width = label.length === 1 ? height : label.length === 2 ? 64 : 89;
    const badge = unreadCount > 0
        ? `<rect x="${100 - width}" y="61" width="${width}" height="${height}" rx="${height / 2}" fill="#C31434"/><text x="${100 - width / 2}" y="81"
            fill="#FFFFFF" font-family="sans-serif" font-size="35" font-weight="700"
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
