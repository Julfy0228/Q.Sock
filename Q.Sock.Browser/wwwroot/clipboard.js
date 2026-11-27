export function configureClipboard(managed) {
  document.addEventListener('keydown', event => {
    if (event.target.closest?.('.clipboard-dialog') || event.isComposing) return;
    const key = event.key.toLowerCase();
    const shortcut = !event.altKey && (
      (key === 'v' && event.ctrlKey !== event.metaKey) ||
      (key === 'insert' && event.shiftKey && !event.ctrlKey && !event.metaKey)
    );
    if (shortcut && managed.HasInput()) event.stopImmediatePropagation();
  }, true);

  document.addEventListener('paste', event => {
    if (event.target.closest?.('.clipboard-dialog') || !event.clipboardData) return;
    if (!managed.PasteText(event.clipboardData.getData('text/plain'))) return;
    event.preventDefault();
    event.stopImmediatePropagation();
  }, true);
}

export async function readClipboardText(sensitive) {
  try {
    if (navigator.clipboard?.readText) return await navigator.clipboard.readText();
  } catch {}
  return new Promise(resolve => {
    const dialog = document.createElement('dialog');
    dialog.className = 'clipboard-dialog';
    const form = document.createElement('form');
    form.method = 'dialog';
    const label = document.createElement('label');
    label.textContent = 'Вставьте текст из буфера обмена';
    const input = document.createElement(sensitive ? 'input' : 'textarea');
    if (sensitive) input.type = 'password';
    input.autocomplete = 'off';
    label.append(input);
    const actions = document.createElement('div');
    const cancel = document.createElement('button');
    cancel.type = 'button';
    cancel.textContent = 'Отмена';
    cancel.addEventListener('click', () => dialog.close());
    const paste = document.createElement('button');
    paste.value = 'paste';
    paste.textContent = 'Вставить';
    actions.append(cancel, paste);
    form.append(label, actions);
    dialog.append(form);
    dialog.addEventListener('close', () => {
      const text = dialog.returnValue === 'paste' ? input.value : null;
      input.value = '';
      dialog.remove();
      resolve(text);
    }, { once: true });
    document.body.append(dialog);
    dialog.showModal();
    input.focus();
  });
}
