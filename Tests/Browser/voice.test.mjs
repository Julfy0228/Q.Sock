import assert from 'node:assert/strict';
import { afterEach, beforeEach, test } from 'node:test';
import { VoiceSession } from '../../Q.Sock.Browser/wwwroot/engine.js';

class Track extends EventTarget {
  enabled = true;
  readyState = 'live';
  #ended;

  constructor(kind) {
    super();
    this.kind = kind;
  }

  stop() {
    this.readyState = 'ended';
  }

  set onended(handler) {
    if (this.#ended) this.removeEventListener('ended', this.#ended);
    this.#ended = handler;
    if (handler) this.addEventListener('ended', handler);
  }
}

class Stream {
  constructor(tracks = []) {
    this.tracks = [...tracks];
  }

  getTracks() { return [...this.tracks]; }
  getAudioTracks() { return this.tracks.filter(track => track.kind === 'audio'); }
  getVideoTracks() { return this.tracks.filter(track => track.kind === 'video'); }
  addTrack(track) { this.tracks.push(track); }
  removeTrack(track) { this.tracks = this.tracks.filter(item => item !== track); }
}

globalThis.MediaStream = Stream;

beforeEach(() => {
  globalThis.window = { isSecureContext: true };
  globalThis.document = {};
});

afterEach(() => {
  delete globalThis.window;
  delete globalThis.document;
  delete globalThis.Image;
});

async function join(devices, changed = () => {}, notice = message => assert.fail(message)) {
  const calls = [];
  const handlers = new Map();
  const hub = {
    on(name, handler) { handlers.set(name, handler); },
    off(name) { handlers.delete(name); },
    async invoke(name) {
      calls.push(name);
      if (name === 'JoinCall') return { peers: [], muted: false, canShare: true };
    },
  };
  const session = new VoiceSession(hub, changed, notice, devices);
  await session.join({ id: 'test-call' }, { iceServers: [] });
  return { session, calls, handlers };
}

test('changing active screen quality keeps the same video and audio tracks', async () => {
  const screen = new Track('video');
  const audio = new Track('audio');
  let constraints;
  let captures = 0;
  screen.applyConstraints = async update => { constraints = update; };
  const { session } = await join({
    async getDisplayMedia() {
      captures++;
      return new Stream([screen, audio]);
    },
  });
  await session.share({ maxSide: 1080, framesPerSecond: 60, includeAudio: true });
  await session.share({ maxSide: 480, framesPerSecond: 15, includeAudio: true });
  assert.equal(captures, 1);
  assert.deepEqual(constraints, { width: { max: 480 }, height: { max: 480 }, frameRate: { ideal: 15, max: 15 } });
  assert.deepEqual(session.screen.getTracks(), [screen, audio]);
  await session.share();
  assert.equal(screen.readyState, 'ended');
  assert.equal(audio.readyState, 'ended');
  await session.leave();
});

test('microphone has an independent permission request and camera stops on leave', async () => {
  const audio = new Track('audio');
  const video = new Track('video');
  const requests = [];
  const {session, calls, handlers} = await join({
    async getUserMedia(constraints) {
      requests.push(constraints);
      return new Stream([constraints.audio ? audio : video]);
    },
  });

  await session.mic();
  const microphone = { audio: { noiseSuppression: true, echoCancellation: true } };
  assert.deepEqual(requests, [microphone]);
  assert.deepEqual(session.local.getTracks(), [audio]);
  await session.mic();
  assert.equal(audio.readyState, 'ended');
  assert.deepEqual(session.local.getTracks(), []);
  await session.camera();
  assert.deepEqual(requests, [microphone, { video: { facingMode: { ideal: 'user' } } }]);

  await session.dispose();
  assert.equal(audio.readyState, 'ended');
  assert.equal(video.readyState, 'ended');
  assert.equal(handlers.size, 0);
  assert.deepEqual(calls, ['JoinCall', 'LeaveCall']);
});

test('a blocked microphone does not request capture and a denied camera can retry', async () => {
  const requests = [];
  const notices = [];
  let denied = true;
  const { session } = await join({
    async getUserMedia(constraints) {
      requests.push(constraints);
      if (denied) throw new DOMException('Denied', 'NotAllowedError');
      return new Stream([new Track('video')]);
    },
  }, () => {}, message => notices.push(message));
  document.permissionsPolicy = { allowsFeature: feature => feature !== 'microphone' };

  await session.mic();
  assert.equal(requests.length, 0);
  assert.match(notices[0], /Откройте страницу Q\.Sock отдельно/);
  await session.camera();
  assert.equal(session.local.getTracks().length, 0);
  assert.match(notices[1], /Разрешите камеру/);
  denied = false;
  await session.camera();
  assert.equal(session.local.getVideoTracks().length, 1);
  assert.equal(requests.length, 2);
  await session.dispose();
});

test('a candidate waits until the preceding description finishes', async () => {
  const { session } = await join({});
  const peer = { signalQueue: Promise.resolve() };
  session.peers.set('remote', peer);
  let release;
  const pending = new Promise(resolve => { release = resolve; });
  const handled = [];
  session.applySignal = async (_, __, type) => {
    if (type === 'description') await pending;
    handled.push(type);
  };
  const remote = { from: 'remote', callId: 'test-call' };
  const description = session.receive({ ...remote, type: 'description' });
  const candidate = session.receive({ ...remote, type: 'candidate' });
  await Promise.resolve();
  assert.deepEqual(handled, []);
  release();
  await Promise.all([description, candidate]);
  assert.deepEqual(handled, ['description', 'candidate']);
  session.peers.delete('remote');
  await session.dispose();
});

test('remote camera-off is reported even while the old video track remains live', async () => {
  const states = [];
  const { session } = await join({}, state => states.push(state));
  const oldTrack = new Track('video');
  const peer = { signalQueue: Promise.resolve(), stream: new Stream([oldTrack]) };
  session.peers.set('remote', peer);
  const remote = { from: 'remote', callId: 'test-call', type: 'media' };
  await session.receive({ ...remote, data: { camera: true, screen: true } });
  await session.receive({ ...remote, data: { camera: false, screen: true } });
  assert.equal(oldTrack.readyState, 'live');
  assert.equal(states.at(-1).peers[0].cameraActive, false);
  assert.equal(states.at(-1).peers[0].screenActive, true);
  session.peers.delete('remote');
  await session.dispose();
});

test('camera toggles announce their state to an already negotiated peer', async () => {
  const track = new Track('video');
  const { session } = await join({ async getUserMedia() { return new Stream([track]); } });
  session.ice.mediaState = true;
  const sent = [];
  session.hub.invoke = async (...args) => { if (args[0] === 'Signal') sent.push(args); };
  const peer = { id: 'remote', announced: true };
  session.peers.set(peer.id, peer);
  session.replaceTrack = async () => {};
  await session.camera();
  await session.camera();
  assert.deepEqual(sent, [
    ['Signal', 'remote', 'media', { camera: true, screen: false }],
    ['Signal', 'remote', 'media', { camera: false, screen: false }],
  ]);
  session.peers.delete(peer.id);
  await session.dispose();
});

test('a screen that becomes available after leaving is immediately released', async () => {
  globalThis.window = {};
  const screen = new Track('video');
  let release;
  const pending = new Promise(resolve => { release = resolve; });
  const {session} = await join({ getDisplayMedia: () => pending });

  const sharing = session.share();
  await session.leave();
  release(new Stream([screen]));
  await sharing;

  assert.equal(session.screen, null);
  assert.equal(screen.readyState, 'ended');
  await session.dispose();
});

test('Android screen capture uses the native bridge and stops with the call', async () => {
  const {session, prompts, track, frames} = await androidCall();
  const sharing = session.share();
  window.qsockAndroidProjection.frame('fixture-image');
  await sharing;
  assert.equal(frames.length, 1);
  assert.deepEqual(session.screen.getVideoTracks(), [track]);

  await session.dispose();
  assert.deepEqual(prompts, ['qsock-screen-start', 'qsock-screen-stop']);
  assert.equal(track.readyState, 'ended');
  assert.equal(window.qsockAndroidProjection, undefined);
});

test('leaving cancels Android screen capture before permission is granted', async () => {
  const {session, prompts, frames} = await androidCall();
  const sharing = session.share();
  const request = window.qsockAndroidProjection;

  await session.dispose();
  await sharing;
  request.frame('fixture-image');

  assert.deepEqual(prompts, ['qsock-screen-start', 'qsock-screen-stop']);
  assert.equal(session.screen, null);
  assert.equal(window.qsockAndroidProjection, undefined);
  assert.equal(frames.length, 0);
});

test('Android denial and system stop return the controls to the idle state', async () => {
  const states = [];
  const {session, prompts, track} = await androidCall(state => states.push(state.sharing));
  const denied = session.share();
  window.qsockAndroidProjection.failed();
  await assert.rejects(denied, /Демонстрация экрана не запущена/);
  assert.equal(window.qsockAndroidProjection, undefined);

  const sharing = session.share();
  window.qsockAndroidProjection.frame('fixture-image');
  await sharing;
  assert.equal(states.at(-1), true);
  window.qsockAndroidProjection.ended();
  assert.equal(states.at(-1), false);
  assert.equal(track.readyState, 'ended');
  assert.deepEqual(prompts, ['qsock-screen-start', 'qsock-screen-start']);
  await session.dispose();
});

async function androidCall(changed) {
  const prompts = [];
  const frames = [];
  const track = new Track('video');
  globalThis.window = {
    qsockAndroidCall: true,
    prompt(command) {
      prompts.push(command);
      return 'ok';
    },
  };
  globalThis.document = {
    createElement(tag) {
      assert.equal(tag, 'canvas');
      return {
        getContext: () => ({drawImage: image => frames.push(image)}),
        captureStream: () => new Stream([track]),
      };
    },
  };
  globalThis.Image = class {
    width = 320;
    height = 180;
    set src(value) {
      assert.equal(value, 'data:image/jpeg;base64,fixture-image');
      queueMicrotask(() => this.onload());
    }
  };
  const {session} = await join({}, changed);
  return {session, prompts, track, frames};
}
