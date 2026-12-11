const timeFormat = new Intl.DateTimeFormat("ru", { hour: "2-digit", minute: "2-digit" });
const dayFormat = new Intl.DateTimeFormat("ru", { day: "numeric", month: "long", year: "numeric" });
const monthDayFormat = new Intl.DateTimeFormat("ru", { day: "2-digit", month: "2-digit" });
const fullDateFormat = new Intl.DateTimeFormat("ru", { day: "2-digit", month: "2-digit", year: "numeric" });

export const timeLabel = date => timeFormat.format(new Date(date));
export const dayLabel = date => dayFormat.format(new Date(date));

export function shortDate(value, { includeTime = false, now = new Date() } = {}) {
    if (!value) return "";
    const date = new Date(value);
    if (!Number.isFinite(date.getTime())) return "";
    if (date.toDateString() === now.toDateString()) return timeLabel(date);

    const yesterday = new Date(now);
    yesterday.setDate(yesterday.getDate() - 1);
    const label = date.toDateString() === yesterday.toDateString()
        ? "Вчера"
        : (includeTime && date.getFullYear() !== now.getFullYear() ? fullDateFormat : monthDayFormat).format(date);
    return includeTime ? label + " " + timeLabel(date) : label;
}

export function presenceLabel(presence) {
    if (presence?.isOnline) return "В сети";
    return shortDate(presence?.lastSeenUtc, { includeTime: true }) || "Не в сети";
}
