export function getSelection(input) {
    return { start: input.selectionStart, end: input.selectionEnd, value: input.value };
}

export function replaceSelection(input, { start, end }, text, selectStart = text.length, selectEnd = selectStart) {
    if (input.disabled || input.readOnly) return false;
    const maxLength = input.maxLength;
    if (maxLength >= 0 && input.value.length - (end - start) + text.length > maxLength) return false;
    input.focus({ preventScroll: true });
    input.setSelectionRange(start, end);
    if (!document.execCommand("insertText", false, text)) {
        input.setRangeText(text, start, end, "end");
        input.dispatchEvent(new Event("input", { bubbles: true }));
    }
    input.setSelectionRange(start + selectStart, start + selectEnd);
    return true;
}
