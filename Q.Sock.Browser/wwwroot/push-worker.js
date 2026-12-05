const guid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

function requestFromWindow(window, message, timeoutMs = 300) {
  return new Promise(resolve => {
    const channel = new MessageChannel();
    const finish = userId => {
      clearTimeout(timeout);
      channel.port1.close();
      resolve(userId);
    };
    const timeout = setTimeout(() => finish(null), timeoutMs);
    channel.port1.onmessage = event => finish(event.data);
    try {
      window.postMessage(message, [channel.port2]);
    } catch {
      finish(null);
    }
  });
}

function readUser(window) {
  return requestFromWindow(window, { type: 'qsock-push-user' });
}

self.addEventListener('push', event => {
  event.waitUntil((async () => {
    let payload;
    try {
      payload = event.data?.json();
    } catch {
      return;
    }
    if (!payload || !guid.test(payload.chatId) || !guid.test(payload.userId) ||
        !guid.test(payload.messageId)) return;
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const candidates = windows.filter(client => client.url.startsWith(self.registration.scope));
    const users = await Promise.all(candidates.map(readUser));
    if (candidates.some((client, index) => client.focused && users[index] === payload.userId)) return;
    const window = candidates[users.indexOf(payload.userId)];
    const silent = window && await requestFromWindow(window, {
      type: 'qsock-push-sound', userId: payload.userId,
    }, 750) === true;

    await self.registration.showNotification('Q.Sock', {
      body: 'Новое сообщение',
      tag: payload.messageId,
      ...(silent ? { silent: true } : {}),
      icon: new URL('favicon.svg', self.registration.scope).href,
      data: { chatId: payload.chatId, userId: payload.userId },
    });
  })());
});

self.addEventListener('notificationclick', event => {
  event.notification.close();
  event.waitUntil((async () => {
    const { chatId, userId, callId, fromPage } = event.notification.data ?? {};
    if (!guid.test(chatId) || !guid.test(userId)) return;
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const candidates = windows.filter(client => client.url.startsWith(self.registration.scope));
    const users = await Promise.all(candidates.map(readUser));
    const window = candidates[users.indexOf(userId)];
    if (window) {
      await window.focus();
      window.postMessage(fromPage
        ? { type: 'qsock-page-navigation', chatId, callId, userId }
        : { type: 'qsock-push-navigation', chatId, userId });
    } else if (!fromPage) {
      const url = new URL('index.html', self.registration.scope);
      url.hash = new URLSearchParams({ 'push-chat': chatId, 'push-user': userId }).toString();
      await self.clients.openWindow(url);
    }
  })());
});
