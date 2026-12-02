import assert from 'node:assert/strict';
import test from 'node:test';
import { readFile } from 'node:fs/promises';

const script = await readFile(new URL('../../Q.Sock.Browser/wwwroot/notifications.js', import.meta.url));
const notifications = await import('data:text/javascript;base64,' + script.toString('base64'));

test('requests permission explicitly and opens the chat from a background notification', async () => {
    let count = 0;
    let shown;
    let focused = false;
    let opened;
    globalThis.document = { visibilityState: 'visible', hasFocus: () => true };
    globalThis.window = { focus() { focused = true; } };
    globalThis.isSecureContext = false;
    globalThis.Notification = class {
        static permission = 'default';
        static async requestPermission() {
            count++;
            return (this.permission = 'granted');
        }
        constructor(title, options) {
            shown = this;
            this.title = title;
            this.body = options.body;
        }
        close() { this.closed = true; }
    };
    notifications.configureNotifications(chatId => { opened = chatId; });
    assert.equal(await notifications.requestMessageNotifications(), false);
    assert.equal(count, 0);
    globalThis.isSecureContext = true;
    assert.equal(await notifications.requestMessageNotifications(), true);
    assert.equal(count, 1);
    notifications.showMessageNotification('Чат', 'Сообщение', 'chat-id');
    assert.equal(shown, undefined);
    document.visibilityState = 'hidden';
    notifications.showMessageNotification('Чат', 'Сообщение', 'chat-id');
    assert.equal(shown.body, 'Сообщение');
    shown.onclick();
    assert.equal(focused, true);
    assert.equal(shown.closed, true);
    assert.equal(opened, 'chat-id');
    notifications.showMessageNotification('Звонок', 'Входящий', 'chat-id', 'call-id');
    const call = shown;
    notifications.dismissCallNotification('unknown');
    assert.equal(call.closed, undefined);
    notifications.dismissCallNotification('call-id');
    assert.equal(call.closed, true);
    notifications.showMessageNotification('Звонок', 'Входящий', 'chat-id', 'next-call');
    shown.onclick();
    assert.equal(opened, 'call:next-call');
});
