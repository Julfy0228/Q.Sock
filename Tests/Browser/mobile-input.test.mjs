import assert from 'node:assert/strict';
import { test } from 'node:test';

class Surface extends EventTarget {
  style = { setProperty() {}, removeProperty() {} };
  classList = { contains: () => false };
  getBoundingClientRect() { return { left: 0, top: 0, width: 390, height: 700 }; }
  append(editor) { this.editor = editor; }
}

class Editor extends EventTarget {
  classList = { contains: () => false };
  type = 'text';
  value = '';
  style = {};
  selectionStart = 0;
  selectionEnd = 0;
  selectionDirection = 'none';
  setAttribute() {}
  removeAttribute() {}
  setSelectionRange(start, end, direction) {
    this.selectionStart = start;
    this.selectionEnd = end;
    this.selectionDirection = direction;
  }
  focus() { document.activeElement = this; }
  remove() { if (document.activeElement === this) document.activeElement = null; }
}

test('mobile editor preserves native text, composition and password isolation', async () => {
  const root = new Surface();
  Object.defineProperty(globalThis, 'navigator', { configurable: true, value: { maxTouchPoints: 1 } });
  globalThis.matchMedia = () => ({ matches: true });
  globalThis.window = new EventTarget();
  globalThis.document = {
    querySelector: () => root,
    createElement: () => new Editor(),
    activeElement: null,
  };
  const editorModule = await import('../../Q.Sock.Browser/wwwroot/mobile-input.js');
  const received = [];
  editorModule.configureMobileInput({ Apply: (...edit) => received.push(edit) });
  const position = [20, 350, 280, 40];
  editorModule.updateMobileInput(1, '', 0, 0, false, true, 0, ...position, true);
  const composer = root.editor;
  assert.equal(document.activeElement, composer);
  composer.value = 'Привет 42!@% мир';
  composer.setSelectionRange(9, 12, 'backward');
  composer.dispatchEvent(new Event('input'));
  assert.deepEqual(received.at(-1), [1, 'Привет 42!@% мир', 9, 12, true]);

  composer.dispatchEvent(new Event('compositionstart'));
  composer.value = 'Привет 42!@% мир ещё';
  editorModule.updateMobileInput(1, 'Привет 42!@% мир', 15, 15, false, true, 0, ...position, false);
  assert.equal(composer.value, 'Привет 42!@% мир ещё');
  composer.dispatchEvent(new Event('compositionend'));
  assert.equal(received.at(-1)[1], 'Привет 42!@% мир ещё');

  editorModule.updateMobileInput(2, 'Secret 42!', 10, 10, true, false, 32, ...position, true);
  assert.equal(composer.value, '');
  assert.equal(root.editor.type, 'password');
  assert.equal(root.editor.maxLength, 32);
  editorModule.closeMobileInput(1);
  assert.equal(root.editor.value, 'Secret 42!');
  editorModule.closeMobileInput(2);
  assert.equal(root.editor.value, '');
});
