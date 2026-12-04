let openChat;
const calls = new Map();
let messageSound;
let startingSound;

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

export async function playMessageSound() {
  if (typeof Audio !== 'function' || globalThis.Notification?.permission !== 'granted') return false;
  if (startingSound) return startingSound;
  messageSound ??= new Audio(new URL('./media/message.wav', document.baseURI).href);
  if (!messageSound.paused) return true;

  startingSound = new Promise(resolve => {
    const timeout = setTimeout(() => {
      messageSound.pause();
      resolve(false);
    }, 250);
    const finish = played => {
      clearTimeout(timeout);
      resolve(played);
    };
    messageSound.play().then(() => finish(true), () => finish(false));
  }).finally(() => { startingSound = undefined; });
  return startingSound;
}

export async function showIncomingMessage(title, body, chatId) {
  if (!('Notification' in globalThis) || Notification.permission !== 'granted') return;
  const wasActive = notificationPageActive();
  const silent = await playMessageSound().catch(() => false);
  if (!wasActive) showMessageNotification(title, body, chatId, '', silent);
}

export function showMessageNotification(title, body, chatId, callId = '', silent = false) {
  if (notificationPageActive() || !('Notification' in globalThis) || Notification.permission !== 'granted') return;
  try {
    const notification = new Notification(title, { body, icon: './favicon.svg', ...(silent ? { silent: true } : {}) });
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
