import assert from 'node:assert/strict';
import test from 'node:test';
import { readFile } from 'node:fs/promises';
import { MessageChannel } from 'node:worker_threads';
import vm from 'node:vm';

const script = await readFile(new URL('../../Q.Sock.Browser/wwwroot/push-worker.js', import.meta.url), 'utf8');
const chatId = 'c0d84f2d-3833-4230-b08f-535373c95eea';
const userId = '522c114a-d873-482e-8e3b-55c0bae3b230';
const messageId = 'eb55dbe7-d3d2-48d3-8c3d-b4b2b381f9b9';

test('closed-tab push displays an alert and opens the correct account route', async () => {
    const listeners = new Map();
    const seen = [];
    const scope = 'https://test.example/avalonia/';
    let candidates = [];
    let opened, forwarded;
    let soundRequests = 0;
    const self = {
        addEventListener(name, callback) { listeners.set(name, callback); },
        registration: {
            scope,
            showNotification(title, options) { seen.push({title, options}); },
        },
        clients: {
            matchAll() { return candidates; },
            openWindow(url) { opened = url; },
        },
    };
    vm.runInNewContext(script, {self, URL, URLSearchParams, MessageChannel, setTimeout, clearTimeout});
    const invoke = async (name, args) => {
        let task;
        listeners.get(name)({ ...args, waitUntil(promise) { task = promise; } });
        await task;
    };
    const push = value => invoke('push', { data: { json: () => value } });
    await push({ chatId: 'https://unrelated.example', userId, messageId });
    assert.equal(seen.length, 0);
    await push({chatId, userId, messageId});
    assert.equal(seen[0].options.tag, messageId);
    assert.equal(seen[0].options.silent, undefined);
    let closed = false;
    const click = () => invoke('notificationclick', { notification: {
        data: seen[0].options.data,
        close() { closed = true; },
    } });
    await click();
    assert.equal(closed, true);
    assert.equal(opened.origin, 'https://test.example');
    assert.equal(new URLSearchParams(opened.hash.slice(1)).get('push-user'), userId);

    candidates = [{
        focused: true,
        url: scope + 'index.html',
        focus() {},
        postMessage(message, ports) {
            if (message.type === 'qsock-push-user') {
                ports[0].postMessage(userId);
                ports[0].close();
            } else if (message.type === 'qsock-push-sound') {
                assert.equal(message.userId, userId);
                soundRequests++;
                ports[0].postMessage(true);
                ports[0].close();
            } else forwarded = message;
        },
    }];
    await push({chatId, userId, messageId});
    assert.equal(seen.length, 1);
    await click();
    assert.equal(forwarded.chatId, chatId);
    assert.equal(forwarded.userId, userId);
    assert.equal(soundRequests, 0);
    candidates[0].focused = false;
    await push({chatId, userId, messageId});
    assert.equal(soundRequests, 1);
    assert.equal(seen[1].options.silent, true);
});
