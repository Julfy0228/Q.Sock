import { browserPushSubscription, observePushNavigation, setBrowserPushUser } from './web-push.js';
import { dotnet } from './_framework/dotnet.js';
import { media, configureMedia } from './bridge.js';
import { scanQr } from './qr.js';
import { pluginCache, verifyPluginSignature } from './plugin-cache.js';
import { configureClipboard, readClipboardText } from './clipboard.js';
import { configureNotifications, notificationPageActive, requestMessageNotifications, showMessageNotification, dismissCallNotification } from './notifications.js';
import { browserDeviceId, receiveLaunch } from './launch.js';

const loading = document.querySelector('#out > .loading');

function showStartupError(error) {
  console.error('Q.Sock browser startup failed', error);
  if (!loading) return;
  loading.textContent = 'Не удалось запустить Q.Sock. Обновите страницу.';
  loading.classList.add('startup-error');
  document.querySelector('#out')?.replaceChildren(loading);
}

try {
const { setModuleImports, runMain, getConfig, getAssemblyExports } = await dotnet.create();

setModuleImports('qsock', {
  media,
  scanQr,
  pluginCache,
  readClipboardText,
  notificationPageActive,
  requestMessageNotifications,
  showMessageNotification,
  dismissCallNotification,
  browserPushSubscription,
  setBrowserPushUser,
  verifyPluginSignature,
  readPreference: (key) => localStorage.getItem('qsock.preference.' + key) || '',
  writePreference: (key, value) => localStorage.setItem('qsock.preference.' + key, value),
  origin: () => location.origin + '/',
  receiveLaunch,
  closeHostedCall: () => {
    if (window.qsockAndroidCallHostCanClose) window.prompt('qsock-call-ended');
  },
  readAccounts: () => sessionStorage.getItem('qsock.avalonia.accounts') || '[]',
  writeAccounts: (value) => sessionStorage.setItem('qsock.avalonia.accounts', value),
  deviceId: browserDeviceId,
});

const browser = (await getAssemblyExports('Q.Sock.Browser.dll')).Q.Sock.Browser;
configureMedia(browser.BrowserMediaExports);
configureClipboard(browser.BrowserTextClipboard);
configureNotifications(browser.BrowserMessageNotifications.Open);
const mainTask = runMain(getConfig().mainAssemblyName, []);
loading?.remove();
observePushNavigation(browser.BrowserMessageNotifications.OpenPushMessage);
await mainTask;
} catch (error) {
  showStartupError(error);
}
