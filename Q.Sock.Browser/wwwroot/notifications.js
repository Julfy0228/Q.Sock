let openChat;
const calls = new Map();
let messageSound;
let startingSound;
let notificationAccount;

export function setNotificationAccount(userId) {
  notificationAccount = userId;
}

export function dismissCallNotification(callId) {
  calls.get(callId)?.close();
  calls.delete(callId);
  void globalThis.navigator?.serviceWorker?.getRegistration()
    .then(registration => registration?.getNotifications({ tag: 'call:' + callId }))
    .then(notifications => notifications?.forEach(notification => notification.close()))
    .catch(() => {});
}

async function showWorkerNotification(title, body, chatId, callId, silent) {
  try {
    const registration = await globalThis.navigator?.serviceWorker?.getRegistration();
    if (registration?.active && notificationAccount) await registration.showNotification(title, {
      body, icon: './favicon.svg', ...(silent ? { silent: true } : {}),
      ...(callId ? { tag: 'call:' + callId } : {}),
      data: { chatId, callId, userId: notificationAccount, fromPage: true },
    });
  } catch { }
}

export function configureNotifications(callback) {
  openChat = callback;
  if (globalThis.Notification?.permission === 'granted') prepareMessageSound();
  globalThis.navigator?.serviceWorker?.addEventListener('message', event => {
    if (event.data?.type !== 'qsock-page-navigation' || event.data.userId !== notificationAccount) return;
    const { callId, chatId } = event.data;
    openChat?.(callId ? 'call:' + callId : chatId);
  });
}

export function notificationPageActive() {
  return document.visibilityState === 'visible' && document.hasFocus();
}

export async function requestMessageNotifications() {
  if (!globalThis.isSecureContext || !('Notification' in globalThis)) return false;
  const permission = Notification.permission === 'default' ? await Notification.requestPermission() : Notification.permission;
  if (permission !== 'granted') return false;
  prepareMessageSound();
  return true;
}

function prepareMessageSound() {
  if (typeof Audio !== 'function' || messageSound) return;
  messageSound = new Audio(new URL('./media/message.wav', document.baseURI).href);
  messageSound.preload = 'auto';
}

export async function playMessageSound() {
  if (globalThis.Notification?.permission !== 'granted') return false;
  if (startingSound) return startingSound;
  prepareMessageSound();
  if (!messageSound) return false;
  if (!messageSound.paused) return true;

  startingSound = new Promise(resolve => {
    const timeout = setTimeout(() => {
      messageSound.pause();
      resolve(false);
    }, 450);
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
  if (!wasActive) await showMessageNotification(title, body, chatId, '', silent);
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
    return showWorkerNotification(title, body, chatId, callId, silent);
  }
}
