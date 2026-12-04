let pendingLaunch;
let consumed = false;
let temporaryDeviceId;

export function browserDeviceId() {
  try {
    const stored = localStorage.getItem('qsock.device');
    if (stored) return stored;
  } catch {}
  temporaryDeviceId ??= Array.from(crypto.getRandomValues(new Uint8Array(16)),
    byte => byte.toString(16).padStart(2, '0')).join('');
  try { localStorage.setItem('qsock.device', temporaryDeviceId); } catch {}
  return temporaryDeviceId;
}

export function prepareLaunch() {
  if (pendingLaunch) return pendingLaunch;
  const code = new URLSearchParams(location.hash.slice(1)).get('launch');
  if (!code) return pendingLaunch = Promise.resolve('');
  history.replaceState(null, '', location.pathname + location.search);
  pendingLaunch = exchangeLaunch(code).catch(error => {
    console.error('Q.Sock launch exchange failed', error);
    return 'failed';
  });
  return pendingLaunch;
}

export async function receiveLaunch() {
  if (consumed) return '';
  consumed = true;
  try {
    return await prepareLaunch();
  } finally {
    pendingLaunch = undefined;
  }
}

async function exchangeLaunch(code) {
  const controller = new AbortController();
  const timeout = setTimeout(() => controller.abort(), 15000);
  try {
    const response = await fetch('/api/auth/launch', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      cache: 'no-store',
      signal: controller.signal,
      body: JSON.stringify({ code, deviceId: browserDeviceId(), deviceName: 'Браузер · Q.Sock' }),
    });
    if (!response.ok) throw new Error(`HTTP ${response.status}`);
    return await response.text();
  } finally {
    clearTimeout(timeout);
  }
}
