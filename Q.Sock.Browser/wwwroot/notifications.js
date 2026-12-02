let openChat;
const calls = new Map();

export function dismissCallNotification(callId) {
  calls.get(callId)?.close();
  calls.delete(callId);
}

export function configureNotifications(callback) {
  openChat = callback;
}

export function notificationPageActive() {
  return document.visibilityState === 'visible' && document.hasFocus();
}

export async function requestMessageNotifications() {
  if (!globalThis.isSecureContext || !('Notification' in globalThis)) return false;
  if (Notification.permission === 'default') return await Notification.requestPermission() === 'granted';
  return Notification.permission === 'granted';
}

export function showMessageNotification(title, body, chatId, callId = '') {
  if (notificationPageActive() || !('Notification' in globalThis) || Notification.permission !== 'granted') return;
  try {
    const notification = new Notification(title, { body, icon: './favicon.svg' });
    if (callId) {
      dismissCallNotification(callId);
      calls.set(callId, notification);
      notification.onclose = () => {
        if (calls.get(callId) === notification) calls.delete(callId);
      };
    }
    notification.onclick = () => {
      window.focus();
      openChat?.(callId ? 'call:' + callId : chatId);
      notification.close();
    };
  } catch {
    // Some mobile browsers only support creating notifications from a service worker.
  }
}
