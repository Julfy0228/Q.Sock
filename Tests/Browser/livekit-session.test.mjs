import assert from 'node:assert/strict';
import { afterEach, beforeEach, test } from 'node:test';
import { LiveKitSession } from '../../Q.Sock.Browser/wwwroot/livekit-session.js';

class Stream {
  constructor(tracks = []) { this.tracks = [...tracks]; }
  getTracks() { return [...this.tracks]; }
  getAudioTracks() { return this.tracks.filter(track => track.kind === 'audio'); }
  getVideoTracks() { return this.tracks.filter(track => track.kind === 'video'); }
  addTrack(track) { this.tracks.push(track); }
  removeTrack(track) { this.tracks = this.tracks.filter(item => item !== track); }
}

class Room {
  static current;
  constructor() {
    Room.current = this;
    this.handlers = new Map();
    this.remoteParticipants = new Map();
    this.publications = [];
    this.localParticipant = {
      publishTrack: async (mediaStreamTrack, options) => {
        const track = { mediaStreamTrack, source: options.source };
        this.publications.push(track);
        return { track };
      },
      unpublishTrack: async track => { this.publications = this.publications.filter(item => item !== track); },
    };
  }
  on(event, handler) { this.handlers.set(event, handler); }
  async connect(url, token) { this.url = url; this.token = token; }
  async disconnect() { this.handlers.get('disconnected')?.(); }
  emit(event) { this.handlers.get(event)?.(); }
}

const sdk = {
  Room,
  RoomEvent: { ParticipantConnected: 'connected', TrackSubscribed: 'subscribed', Disconnected: 'disconnected' },
  Track: { Source: { Microphone: 'microphone', Camera: 'camera', ScreenShare: 'screen_share', ScreenShareAudio: 'screen_share_audio' } },
};

beforeEach(() => {
  globalThis.MediaStream = Stream;
  globalThis.window = { isSecureContext: true };
  globalThis.document = {};
});

afterEach(() => {
  delete globalThis.MediaStream;
  delete globalThis.window;
  delete globalThis.document;
});

test('joins the SFU, publishes media once and maps remote tracks into call tiles', async () => {
  const calls = [];
  const hub = {
    on() {}, off() {},
    async invoke(method) {
      calls.push(method);
      if (method === 'JoinCall') return { peers: [], muted: false, canShare: true };
      if (method === 'MediaToken') return { url: 'wss://media.example.test', token: 'fixture' };
    },
  };
  let state, renders = 0;
  const microphone = { kind: 'audio', enabled: true, readyState: 'live', stop() { this.readyState = 'ended'; } };
  const session = new LiveKitSession(hub, value => { state = value; renders++; }, assert.fail,
    { getUserMedia: async () => new Stream([microphone]) }, async () => sdk);
  await session.join({ id: 'call' }, {});
  const room = Room.current;
  assert.equal(room.url, 'wss://media.example.test');
  assert.deepEqual(calls, ['JoinCall', 'MediaToken']);
  await session.mic();
  assert.equal(room.publications.length, 1);
  assert.equal(room.publications[0].source, 'microphone');

  const remoteTrack = Object.assign(new EventTarget(), { kind: 'video', readyState: 'live', muted: true });
  room.remoteParticipants.set('peer', {
    identity: '813a2a1218474419a49cfe170f059026:09a8ff2b08b144479de9feeb5d3b5679',
    trackPublications: new Map([['camera', { source: 'camera', track: { mediaStreamTrack: remoteTrack } }]]),
  });
  room.emit('subscribed');
  assert.equal(state.peers[0].userId, '813a2a12-1847-4419-a49c-fe170f059026');
  assert.deepEqual(state.peers[0].stream.getVideoTracks(), [remoteTrack]);
  const rendersBeforeFrame = renders;
  remoteTrack.muted = false;
  remoteTrack.dispatchEvent(new Event('unmute'));
  assert.equal(renders, rendersBeforeFrame + 1);
  await session.mic();
  assert.equal(room.publications.length, 0);
  await session.leave();
  const rendersAfterLeave = renders;
  remoteTrack.dispatchEvent(new Event('mute'));
  assert.equal(renders, rendersAfterLeave);
  assert.equal(state.call, null);
  assert.equal(calls.at(-1), 'LeaveCall');
});

test('leaving during the join cleans up the late SignalR membership', async () => {
  let resolveJoin;
  const methods = [];
  const hub = {
    on() {}, off() {},
    invoke(method) {
      methods.push(method);
      if (method === 'JoinCall') return new Promise(resolve => { resolveJoin = resolve; });
      return Promise.resolve();
    },
  };
  const session = new LiveKitSession(hub, () => {}, assert.fail, {}, async () => sdk);
  const pending = session.join({ id: 'call' }, {});
  while (!resolveJoin) await Promise.resolve();
  await session.leave();
  resolveJoin({ peers: [], muted: false, canShare: true });
  await pending;
  assert.deepEqual(methods, ['JoinCall', 'LeaveCall', 'LeaveCall']);
  assert.equal(session.call, null);
});

test('SFU sessions do not accept legacy peer-to-peer signaling', async () => {
  const handlers = new Map();
  const hub = {
    on(name, handler) { handlers.set(name, handler); },
    off(name, handler) { if (handlers.get(name) === handler) handlers.delete(name); },
    async invoke(method) {
      if (method === 'JoinCall') return { peers: [], muted: false, canShare: true };
      if (method === 'MediaToken') return { url: 'wss://media.example.test', token: 'fixture' };
    },
  };
  const session = new LiveKitSession(hub, () => {}, assert.fail, {}, async () => sdk);
  await session.join({ id: 'call' }, {});
  assert.equal(handlers.has('RtcSignal'), false);
  assert.equal(handlers.has('CallModerated'), true);
  await session.dispose();
  assert.equal(handlers.size, 0);
});
