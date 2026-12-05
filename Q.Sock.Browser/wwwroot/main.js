import { browserPushSubscription, observePushNavigation, setBrowserPushUser } from './web-push.js';
import { dotnet } from './_framework/dotnet.js';
import { media, configureMedia } from './bridge.js';
import { scanQr } from './qr.js';
import { pluginCache, verifyPluginSignature } from './plugin-cache.js';
import { configureClipboard, readClipboardText } from './clipboard.js';
import { configureNotifications, notificationPageActive, requestMessageNotifications, showMessageNotification, showIncomingMessage, dismissCallNotification } from './notifications.js';
import { browserDeviceId, receiveLaunch } from './launch.js';
import { browserAccounts } from './accounts.js';
import { configureMobileInput, mobileInputEnabled, updateMobileInput, positionMobileInput, closeMobileInput } from './mobile-input.js';

const loading = document.querySelector('#out > .loading');
const temporaryPreferences = new Map();
function readPreference(key) {
  if (temporaryPreferences.has(key)) return temporaryPreferences.get(key);
  try { return localStorage.getItem('qsock.preference.' + key) || ''; }
  catch { return ''; }
}
function writePreference(key, value) {
  try {
    localStorage.setItem('qsock.preference.' + key, value);
    temporaryPreferences.delete(key);
  } catch {
    temporaryPreferences.set(key, value);
  }
}
const isEmbeddedCall = () => new URLSearchParams(location.search).get('embeddedCall') === '1' && !!window.chrome?.webview;
const accounts = browserAccounts({
  local: () => localStorage,
  session: () => sessionStorage,
  origin: location.origin + '/',
  transient: isEmbeddedCall(),
  fetch: (url, options) => fetch(url, options),
  locks: navigator.locks,
});

function showStartupError(error) {
  console.error('Q.Sock browser startup failed', error);
  if (!loading) return;
  loading.textContent = 'Не удалось запустить Q.Sock. Обновите страницу.';
  loading.classList.add('startup-error');
  document.querySelector('#out')?.replaceChildren(loading);
}

try {
const { setModuleImports, runMain, getConfig, getAssemblyExports } = await dotnet.withModuleConfig({
  onDownloadResourceProgress(loaded, total) {
    if (!loading || !total) return;
    const bar = loading.querySelector('progress');
    const label = loading.querySelector('label');
    if (!bar || !label) return;
    bar.max = total;
    bar.value = loaded;
    label.textContent = loaded < total
      ? `Загрузка WebAssembly и ресурсов · ${loaded} из ${total}`
      : 'Запуск Q.Sock…';
  },
}).create();

setModuleImports('qsock', {
  media,
  scanQr,
  pluginCache,
  readClipboardText,
  mobileInputEnabled,
  updateMobileInput,
  positionMobileInput,
  closeMobileInput,
  notificationPageActive,
  requestMessageNotifications,
  showMessageNotification,
  showIncomingMessage,
  dismissCallNotification,
  browserPushSubscription,
  setBrowserPushUser,
  verifyPluginSignature,
  readPreference,
  writePreference,
  origin: () => location.origin + '/',
  isEmbeddedCall,
  receiveLaunch,
  setHostedCallExpanded: expanded => {
    if (isEmbeddedCall()) window.chrome.webview.postMessage(expanded ? 'qsock-call-expanded' : 'qsock-call-restored');
  },
  closeHostedCall: () => {
    if (window.qsockAndroidCallHostCanClose) window.prompt('qsock-call-ended');
    window.chrome?.webview?.postMessage('qsock-call-ended');
  },
  readAccounts: accounts.read,
  writeAccounts: accounts.write,
  refreshAccount: accounts.refresh,
  deviceId: browserDeviceId,
});

const browser = (await getAssemblyExports('Q.Sock.Browser.dll')).Q.Sock.Browser;
configureMedia(browser.BrowserMediaExports);
configureClipboard(browser.BrowserTextClipboard);
configureMobileInput(browser.BrowserMobileInput);
configureNotifications(browser.BrowserMessageNotifications.Open);
const mainTask = runMain(getConfig().mainAssemblyName, []);
loading?.remove();
observePushNavigation(browser.BrowserMessageNotifications.OpenPushMessage);
await mainTask;
} catch (error) {
  showStartupError(error);
}
