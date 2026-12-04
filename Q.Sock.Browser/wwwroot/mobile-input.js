const enabled = navigator.maxTouchPoints > 0 && matchMedia('(pointer: coarse)').matches;
const root = document.querySelector('#out');
let managed;
let target = 0;
let bounds;
let editor;
let composing = false;
let frameworkInput;
let replacing = false;

export const mobileInputEnabled = () => enabled;

export function configureMobileInput(exports) {
  if (!enabled) return;
  managed = exports;
  const viewport = window.visualViewport;
  const resize = () => {
    if (viewport && viewport.scale === 1) {
      root.style.setProperty('--viewport-height', viewport.height + 'px');
      root.style.setProperty('--viewport-top', viewport.offsetTop + 'px');
    } else {
      root.style.removeProperty('--viewport-height');
      root.style.removeProperty('--viewport-top');
    }
    reposition();
  };
  window.addEventListener('resize', resize);
  viewport?.addEventListener('resize', resize);
  viewport?.addEventListener('scroll', resize);
  resize();

  // Avalonia can focus its IME input again when the logical field changes.
  root.addEventListener('focusin', event => {
    if (!event.target.classList.contains('avalonia-input-element')) return;
    frameworkInput = event.target;
    activateEditor();
  });

  // A second tap can reopen a keyboard dismissed with the system Back gesture.
  root.addEventListener('pointerup', event => {
    if (!target || !bounds || event.pointerType !== 'touch') return;
    const rect = root.getBoundingClientRect();
    const x = event.clientX - rect.left;
    const y = event.clientY - rect.top;
    if (x >= bounds.x && x <= bounds.x + bounds.width && y >= bounds.y && y <= bounds.y + bounds.height)
      activateEditor();
  });
}

function activateEditor() {
  if (editor && document.activeElement !== editor) editor.focus({ preventScroll: true });
}

function reposition() {
  if (!editor || !bounds) return;
  const rootRect = root.getBoundingClientRect();
  const top = Math.max(0, Math.min(rootRect.height - 18, bounds.y + bounds.height / 2));
  editor.style.left = Math.max(0, Math.min(rootRect.width - 2, bounds.x + 12)) + 'px';
  editor.style.top = top + 'px';
}

export function positionMobileInput(id, x, y, width, height) {
  if (id !== target) return;
  bounds = { x, y, width, height };
  reposition();
}

function createEditor(id, multiline) {
  const input = document.createElement(multiline ? 'textarea' : 'input');
  input.className = 'mobile-ime';
  input.tabIndex = -1;
  input.autocomplete = 'off';
  input.autocapitalize = 'off';
  input.setAttribute('aria-label', 'Ввод текста Q.Sock');
  const apply = () => {
    if (target !== id || editor !== input || replacing) return;
    managed.Apply(id, input.value, input.selectionStart, input.selectionEnd, input.selectionDirection === 'backward');
  };
  input.addEventListener('compositionstart', () => { composing = true; });
  input.addEventListener('compositionend', () => { composing = false; apply(); });
  input.addEventListener('input', apply);
  input.addEventListener('select', () => {
    if (document.activeElement === input && !composing) apply();
  });
  input.addEventListener('keydown', event => {
    if (event.key !== 'Enter' || event.isComposing || multiline || !frameworkInput) return;
    event.preventDefault();
    frameworkInput.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter', code: 'Enter', bubbles: true }));
  });
  root.append(input);
  return input;
}

export function updateMobileInput(id, value, start, end, hidden, multiline, maxLength, x, y, width, height, activate) {
  if (!enabled) return;
  if (target !== id) {
    closeMobileInput(target);
    target = id;
    editor = createEditor(id, multiline);
  }
  positionMobileInput(id, x, y, width, height);
  if (!composing) {
    replacing = true;
    try {
      if (!multiline && editor.type !== (hidden ? 'password' : 'text')) {
        editor.type = hidden ? 'password' : 'text';
        editor.spellcheck = !hidden;
      }
      if (maxLength > 0) editor.maxLength = maxLength;
      else editor.removeAttribute('maxlength');
      if (editor.value !== value) editor.value = value;
      const left = Math.min(start, end);
      const right = Math.max(start, end);
      const direction = start > end ? 'backward' : 'forward';
      const selectionChanged = editor.selectionStart !== left || editor.selectionEnd !== right ||
        (left !== right && editor.selectionDirection !== direction);
      if (selectionChanged) editor.setSelectionRange(left, right, direction);
    } finally {
      replacing = false;
    }
  }
  if (activate || document.activeElement?.classList.contains('avalonia-input-element')) activateEditor();
}

export function closeMobileInput(id) {
  if (id !== target) return;
  target = 0;
  bounds = undefined;
  composing = false;
  if (editor) {
    editor.value = '';
    editor.remove();
    editor = undefined;
  }
}
