const guid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

function readUser(window) {
  return new Promise(resolve => {
    const channel = new MessageChannel();
    const finish = userId => {
      clearTimeout(timeout);
      channel.port1.close();
      resolve(userId);
    };
    const timeout = setTimeout(() => finish(null), 300);
    channel.port1.onmessage = event => finish(event.data);
    window.postMessage({ type: 'qsock-push-user' }, [channel.port2]);
  });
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
    const focused = windows.filter(client => client.focused && client.url.startsWith(self.registration.scope));
    if ((await Promise.all(focused.map(readUser))).includes(payload.userId)) return;

    await self.registration.showNotification('Q.Sock', {
      body: 'Новое сообщение',
      tag: payload.messageId,
      icon: new URL('favicon.svg', self.registration.scope).href,
      data: { chatId: payload.chatId, userId: payload.userId },
    });
  })());
});

self.addEventListener('notificationclick', event => {
  event.notification.close();
  event.waitUntil((async () => {
    const { chatId, userId } = event.notification.data ?? {};
    if (!guid.test(chatId) || !guid.test(userId)) return;
    const windows = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const candidates = windows.filter(client => client.url.startsWith(self.registration.scope));
    const users = await Promise.all(candidates.map(readUser));
    const window = candidates[users.indexOf(userId)];
    if (window) {
      await window.focus();
      window.postMessage({ type: 'qsock-push-navigation', chatId, userId });
    } else {
      const url = new URL('index.html', self.registration.scope);
      url.hash = new URLSearchParams({ 'push-chat': chatId, 'push-user': userId }).toString();
      await self.clients.openWindow(url);
    }
  })());
});
