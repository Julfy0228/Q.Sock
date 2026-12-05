import assert from 'node:assert/strict';
import { test } from 'node:test';
import { configureClipboard } from '../../Q.Sock.Browser/wwwroot/clipboard.js';

test('file paste and drag-and-drop use the active composer and show a drop target', async () => {
  const hint = {};
  globalThis.document = new EventTarget();
  globalThis.document.createElement = () => hint;
  globalThis.document.body = { append(value) { assert.equal(value, hint); } };
  globalThis.window = new EventTarget();

  let composer = 'conversation';
  let onAttachment;
  configureClipboard({
    CanAttach: () => !!composer,
    CanPasteAttachment: () => !!composer,
    AttachmentContext: () => composer,
    MaximumAttachmentBytes: () => 100,
    PasteText: () => false,
    AttachFile: (...attachment) => onAttachment(attachment),
  });
  assert.equal(hint.hidden, true);

  const file = new File([new Uint8Array([19, 26])], 'material.png');
  const transfer = { types: ['Files'], files: [file], dropEffect: 'none' };
  function dispatch(target, name, property, data = transfer) {
    const event = new Event(name, { cancelable: true });
    Object.defineProperty(event, property, { value: data });
    target.dispatchEvent(event);
    return event;
  }

  const paste = new Promise(resolve => { onAttachment = resolve; });
  assert.equal(dispatch(document, 'paste', 'clipboardData').defaultPrevented, true);
  assert.deepEqual(await paste, ['conversation', 'material.png', new Uint8Array([19, 26])]);

  composer = 'call-discussion';
  const screenshot = new File([new Uint8Array([5, 6])], '', { type: 'image/png' });
  const screenshotPaste = new Promise(resolve => { onAttachment = resolve; });
  const items = [{ kind: 'file', getAsFile: () => screenshot }];
  assert.equal(dispatch(document, 'paste', 'clipboardData', { files: [], items }).defaultPrevented, true);
  assert.deepEqual(await screenshotPaste, ['call-discussion', 'Скриншот.png', new Uint8Array([5, 6])]);
  assert.equal(dispatch(window, 'dragover', 'dataTransfer').defaultPrevented, true);
  assert.equal(hint.hidden, false);
  assert.equal(transfer.dropEffect, 'copy');
  const drop = new Promise(resolve => { onAttachment = resolve; });
  assert.equal(dispatch(window, 'drop', 'dataTransfer').defaultPrevented, true);
  assert.equal(hint.hidden, true);
  assert.deepEqual(await drop, ['call-discussion', 'material.png', new Uint8Array([19, 26])]);

  composer = '';
  dispatch(window, 'dragover', 'dataTransfer');
  assert.equal(hint.hidden, true);
  assert.equal(transfer.dropEffect, 'none');
});
