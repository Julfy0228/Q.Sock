import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFile } from 'node:fs/promises';
import { runInNewContext } from 'node:vm';

const source = await readFile(new URL('../../Q.Sock.Browser/wwwroot/launch.js', import.meta.url), 'utf8');

function fixture(hash, fetch) {
  const calls = [];
  const context = {
    location: { hash, pathname: '/avalonia/index.html', search: '?case=1' },
    history: { replaceState: (...args) => calls.push(args) },
    localStorage: { getItem: () => 'saved-device' },
    fetch, console: { error() {} },
    URLSearchParams, AbortController, setTimeout, clearTimeout,
  };
  const launch = runInNewContext(
    source.replace(/^export /gm, '') + '\n({ prepareLaunch, receiveLaunch })', context
  );
  return { launch, calls };
}

test('exchanges a launch code before the client is ready and hands off only once', async () => {
  const code = 'a'.repeat(64);
  let requests = 0;
  const { launch, calls } = fixture('#launch=' + code, async (path, request) => {
    requests++;
    assert.equal(path, '/api/auth/launch');
    assert.equal(request.method, 'POST');
    assert.equal(request.cache, 'no-store');
    assert.deepEqual(JSON.parse(request.body), {
      code, deviceId: 'saved-device', deviceName: 'Браузер · Q.Sock',
    });
    return { ok: true, text: async () => '{"callId":"test"}' };
  });
  launch.prepareLaunch();
  assert.equal(requests, 1);
  assert.deepEqual(calls, [[null, '', '/avalonia/index.html?case=1']]);
  assert.equal(await launch.receiveLaunch(), '{"callId":"test"}');
  assert.equal(await launch.receiveLaunch(), '');
  assert.equal(requests, 1);
});

test('does not request a launch on ordinary pages and reports rejected links', async () => {
  const normal = fixture('#help', () => assert.fail('Unexpected request'));
  assert.equal(await normal.launch.receiveLaunch(), '');
  assert.equal(normal.calls.length, 0);

  const expired = fixture('#launch=expired', async () => ({ ok: false, status: 401 }));
  expired.launch.prepareLaunch();
  assert.equal(await expired.launch.receiveLaunch(), 'failed');
});
