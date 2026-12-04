import assert from 'node:assert/strict';
import { test } from 'node:test';
import { browserAccounts } from '../../Q.Sock.Browser/wwwroot/accounts.js';

const key = 'qsock.avalonia.accounts';
const origin = 'https://server.example/';
const record = {
  userName: 'student', serverUrl: origin, sessionId: 'session',
  accessToken: 'access', refreshToken: 'refresh', expiresAtUtc: '2000-01-01T00:00:00Z',
};

function storage() {
  const values = new Map();
  return {
    getItem: name => values.get(name) ?? null,
    setItem: (name, value) => values.set(name, value),
    removeItem: name => values.delete(name),
  };
}

test('migrates old sessions and keeps them after the tab is closed', () => {
  const local = storage();
  const session = storage();
  const wrongServer = { ...record, serverUrl: 'https://elsewhere.example/' };
  session.setItem(key, JSON.stringify([record, wrongServer]));
  const first = browserAccounts({ local: () => local, session: () => session, origin });
  assert.deepEqual(JSON.parse(first.read()), [record]);
  assert.equal(session.getItem(key), null);

  const newTab = browserAccounts({ local: () => local, session: storage, origin });
  assert.deepEqual(JSON.parse(newTab.read()), [record]);
  first.write('[]');
  newTab.write(JSON.stringify([record]));
  assert.deepEqual(JSON.parse(newTab.read()), []);
});

test('one refresh rotates a session shared by two tabs', async () => {
  const local = storage();
  let requests = 0;
  let queue = Promise.resolve();
  const options = {
    local: () => local, session: storage, origin,
    locks: { request(_name, run) { queue = queue.then(run); return queue; } },
    async fetch(_url, request) {
      requests++;
      assert.equal(JSON.parse(request.body).refreshToken, record.refreshToken);
      return { ok: true, json: async () => ({
        sessionId: record.sessionId, accessToken: 'new-access', refreshToken: 'new-refresh',
        expiresAtUtc: new Date(Date.now() + 120_000).toISOString(),
      }) };
    },
  };
  const first = browserAccounts(options);
  const second = browserAccounts(options);
  first.write(JSON.stringify([record]));
  second.read();
  const result = await Promise.all([first, second].map(tab => tab.refresh(record.sessionId, record.refreshToken)));
  assert.equal(requests, 1);
  assert.deepEqual(result.map(value => JSON.parse(value).session.refreshToken), ['new-refresh', 'new-refresh']);
  second.write(JSON.stringify([record]));
  assert.equal(JSON.parse(first.read())[0].refreshToken, 'new-refresh');
});

test('embedded and restricted tabs can keep a temporary account', () => {
  const local = storage();
  const session = storage();
  const hosted = browserAccounts({ local: () => local, session: () => session, origin, transient: true });
  hosted.write(JSON.stringify([record]));
  assert.deepEqual(JSON.parse(hosted.read()), [record]);
  assert.equal(local.getItem(key), null);
  const restricted = browserAccounts({ local: () => { throw Error('blocked'); }, session: () => session, origin });
  assert.deepEqual(JSON.parse(restricted.read()), [record]);
});
