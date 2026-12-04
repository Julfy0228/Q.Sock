const key = 'qsock.avalonia.accounts';

export function browserAccounts({ local, session, origin, transient, fetch, locks }) {
  let known = new Map();
  let memory;
  const get = storage => {
    try { return storage()?.getItem(key); }
    catch { return null; }
  };
  const set = (storage, value) => {
    try {
      const area = storage();
      if (!area) return false;
      area.setItem(key, value);
      return true;
    } catch { return false; }
  };
  const parse = value => {
    try {
      const records = JSON.parse(value ?? '[]');
      return Array.isArray(records)
        ? records.filter(record => record?.serverUrl === origin && record.sessionId && record.userName)
        : [];
    } catch { return []; }
  };
  const write = records => {
    const value = JSON.stringify(records);
    memory = value;
    if (!transient && set(local, value)) {
      try { session()?.removeItem(key); } catch {}
    } else {
      set(session, value);
    }
  };
  const snapshot = () => {
    if (transient) return parse(get(session) ?? memory);
    const persisted = get(local);
    const legacy = get(session);
    if (!legacy) return parse(persisted ?? memory);

    const migrated = new Map(parse(legacy).map(record => [record.userName, record]));
    for (const record of parse(persisted)) migrated.set(record.userName, record);
    const records = [...migrated.values()];
    write(records);
    return records;
  };
  const bookmark = records => new Map(records.map(record => [record.userName, record.sessionId]));

  return {
    read() {
      const records = snapshot();
      known = bookmark(records);
      return JSON.stringify(records);
    },
    write(value) {
      const records = parse(value);
      const next = new Map(snapshot().map(record => [record.userName, record]));
      const incoming = bookmark(records);
      for (const [user, id] of known) {
        if (!incoming.has(user) && next.get(user)?.sessionId === id) next.delete(user);
      }
      for (const record of records) {
        const previous = known.get(record.userName);
        const latest = next.get(record.userName);
        if (previous === record.sessionId && latest?.sessionId !== record.sessionId) continue;
        if (latest?.sessionId === record.sessionId &&
            Date.parse(latest.expiresAtUtc) >= Date.parse(record.expiresAtUtc)) {
          Object.assign(record, {
            expiresAtUtc: latest.expiresAtUtc,
            accessToken: latest.accessToken,
            refreshToken: latest.refreshToken,
          });
        }
        next.delete(record.userName);
        next.set(record.userName, record);
      }
      write([...next.values()]);
      known = incoming;
    },
    async refresh(id, token) {
      const rotate = async () => {
        const find = () => snapshot().find(record => record.sessionId === id);
        const latest = find();
        if (latest?.refreshToken && latest.refreshToken !== token &&
            Date.parse(latest.expiresAtUtc) > Date.now() + 60_000)
          return JSON.stringify({ status: 200, session: latest });
        try {
          const response = await fetch(new URL('api/auth/refresh', origin), {
            method: 'POST',
            headers: { 'Content-Type': 'application/json' },
            body: JSON.stringify({ sessionId: id, refreshToken: latest?.refreshToken || token }),
            cache: 'no-store',
          });
          if (!response.ok) {
            const updated = find();
            if (response.status === 401 && updated?.refreshToken && updated.refreshToken !== (latest?.refreshToken || token))
              return JSON.stringify({ status: 200, session: updated });
            return JSON.stringify({ status: response.status });
          }
          const result = await response.json();
          const records = snapshot();
          const active = records.find(record => record.sessionId === id);
          if (active) {
            Object.assign(active, result);
            write(records);
          }
          return JSON.stringify({ status: 200, session: result });
        } catch { return JSON.stringify({ status: 0 }); }
      };
      return !transient && locks?.request
        ? locks.request('qsock.refresh.' + id, rotate)
        : rotate();
    },
  };
}
