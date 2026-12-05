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
    const files = Array.from(event.clipboardData.files ?? []);
    if (!files.length) {
      for (const item of event.clipboardData.items ?? []) {
        if (item.kind !== 'file') continue;
        const file = item.getAsFile();
        if (file) files.push(file);
      }
    }
    if (files.length && managed.CanPasteAttachment()) {
      event.preventDefault();
      event.stopImmediatePropagation();
      attach(files);
      return;
    }
    if (event.target.closest?.('.mobile-ime')) return;
    if (!managed.PasteText(event.clipboardData.getData('text/plain'))) return;
    event.preventDefault();
    event.stopImmediatePropagation();
  }, true);

  const dropHint = document.createElement('div');
  dropHint.className = 'file-drop-hint';
  dropHint.textContent = 'Перетащите файл сюда';
  dropHint.hidden = true;
  document.body.append(dropHint);
  window.addEventListener('dragover', event => {
    if (!event.dataTransfer?.types.includes('Files')) return;
    event.preventDefault();
    dropHint.hidden = !managed.CanAttach();
    event.dataTransfer.dropEffect = dropHint.hidden ? 'none' : 'copy';
  });
  window.addEventListener('dragleave', event => {
    if (!event.relatedTarget) dropHint.hidden = true;
  });
  window.addEventListener('drop', event => {
    dropHint.hidden = true;
    if (!event.dataTransfer?.types.includes('Files')) return;
    event.preventDefault();
    if (managed.CanAttach()) attach(event.dataTransfer.files);
  });

  async function attach(fileList) {
    try {
      const context = managed.AttachmentContext();
      for (const file of Array.from(fileList)) {
        if (!context || managed.AttachmentContext() !== context) return;
        if (file.size > managed.MaximumAttachmentBytes()) {
          dropHint.textContent = 'Файл превышает лимит сервера';
          dropHint.hidden = false;
          setTimeout(() => {
            dropHint.hidden = true;
            dropHint.textContent = 'Перетащите файл сюда';
          }, 2000);
          continue;
        }
        const name = file.name || (file.type.startsWith('image/') ? 'Скриншот.' + file.type.slice(6) : 'Вложение');
        await managed.AttachFile(context, name, new Uint8Array(await file.arrayBuffer()));
      }
    } catch (error) {
      console.error('Q.Sock attachment failed', error);
    }
  }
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
