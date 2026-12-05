import { playMessageSound, setNotificationAccount } from './notifications.js';

let userId = '';

export function setBrowserPushUser(id) {
  userId = id;
  setNotificationAccount(id);
}

export async function browserPushSubscription(publicKey, subscribe) {
  if (!globalThis.isSecureContext || !('serviceWorker' in navigator) ||
      !('PushManager' in globalThis) || !('Notification' in globalThis)) return '';
  try {
    if (Notification.permission === 'default' && subscribe) await Notification.requestPermission();
    if (Notification.permission !== 'granted') return '';
    const workerUrl = new URL('./push-worker.js', import.meta.url);
    const registration = subscribe
      ? await navigator.serviceWorker.register(workerUrl)
      : await navigator.serviceWorker.getRegistration(workerUrl);
    if (!registration) return '';
    const active = await navigator.serviceWorker.ready;
    let subscription = await active.pushManager.getSubscription();
    if (!subscription && subscribe) {
      subscription = await active.pushManager.subscribe({
        userVisibleOnly: true,
        applicationServerKey: publicKey,
      });
    }
    return subscription ? JSON.stringify(subscription.toJSON()) : '';
  } catch {
    return '';
  }
}

export function observePushNavigation(open) {
  if ('serviceWorker' in navigator) {
    navigator.serviceWorker.addEventListener('message', event => {
      if (event.data?.type === 'qsock-push-user') event.ports[0]?.postMessage(userId);
      if (event.data?.type === 'qsock-push-sound' && event.ports[0]) {
        const port = event.ports[0];
        const sameUser = userId && event.data.userId === userId;
        void (sameUser ? playMessageSound() : Promise.resolve(false))
          .then(played => port.postMessage(played), () => port.postMessage(false));
      }
      if (event.data?.type === 'qsock-push-navigation')
        open(event.data.chatId, event.data.userId);
    });
  }
  const fragment = new URLSearchParams(location.hash.slice(1));
  const chatId = fragment.get('push-chat');
  const userId = fragment.get('push-user');
  if (chatId && userId) {
    history.replaceState(null, '', location.pathname + location.search);
    open(chatId, userId);
  }
}
