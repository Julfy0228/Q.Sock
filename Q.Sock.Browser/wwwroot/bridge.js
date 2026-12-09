import { VoiceSession } from './engine.js';
import { LiveKitSession } from './livekit-session.js';

const sessions = new Map();
let managed;

window.addEventListener('pagehide', () => {
  for (const session of sessions.values()) session.engine.leave().catch(() => {});
});

export function configureMedia(exports) {
  managed = exports;
}

function playAudio(session, audio) {
  audio.play().catch((error) => {
    if (error.name === 'NotAllowedError' && audio.isConnected && audio.srcObject) {
      session.blockedAudio.add(audio);
      return;
    }
    if (error.name !== 'AbortError' && audio.isConnected) {
      console.error('Q.Sock call audio playback', error);
      managed.Notice(session.id, 'Не удалось воспроизвести звук звонка.');
    }
  });
}

function hasTrack(stream, kind) {
  return stream?.getTracks().some(track => track.kind === kind && track.readyState === 'live' && !track.muted) ?? false;
}

function updateVideo(video, stream) {
  const playable = hasTrack(stream, 'video') ? stream : null;
  video.hidden = !playable;
  if (video.srcObject === playable) return;
  video.srcObject = playable;
  if (playable) video.play().catch(() => {});
}

function updateAudio(session, audio, stream) {
  if (!audio) return;
  const playable = hasTrack(stream, 'audio') ? stream : null;
  if (audio.srcObject !== playable) {
    session.blockedAudio.delete(audio);
    audio.srcObject = playable;
  }
  if (playable && audio.paused && !session.blockedAudio.has(audio)) playAudio(session, audio);
}

function createVideo(className) {
  const video = document.createElement('video');
  video.className = className;
  video.autoplay = true;
  video.playsInline = true;
  video.muted = true;
  return video;
}

function updateAvatar(session, tile, item) {
  if (tile.version === item.version && tile.initial === item.initial) return;
  tile.version = item.version;
  tile.initial = item.initial;
  tile.avatar.textContent = item.initial;
  tile.element.style.setProperty('--participant-color', item.color || '#405873');
  if (!item.version) return;
  managed.GetAvatar(session.id, item.userId, item.version).then(source => {
    if (!source || tile.version !== item.version) return;
    const image = new Image();
    image.alt = '';
    image.onload = () => {
      if (tile.version !== item.version || !tile.element.isConnected) return;
      tile.avatar.replaceChildren(image);
      const sample = document.createElement('canvas');
      sample.width = sample.height = 8;
      const ctx = sample.getContext('2d');
      if (!ctx) return;
      ctx.drawImage(image, 0, 0, 8, 8);
      const bytes = ctx.getImageData(0, 0, 8, 8).data;
      const sum = [0, 0, 0];
      let opacity = 0;
      for (let i = 0; i < bytes.length; i += 4) {
        const alpha = bytes[i + 3] / 255;
        opacity += alpha;
        for (let c = 0; c < 3; c++) sum[c] += bytes[i + c] * alpha;
      }
      if (opacity > 0) {
        const channels = sum.map(value => Math.round(value / opacity));
        tile.element.style.setProperty('--participant-color', 'rgb(' + channels.join(',') + ')');
      }
    };
    image.src = source;
  }).catch(() => {});
}

function setExpanded(session, id) {
  session.expanded = id;
  session.grid.classList.toggle('has-expanded', id !== null);
  for (const [tileId, tile] of session.tiles) {
    const expanded = tileId === id;
    tile.element.classList.toggle('expanded', expanded);
    if (tile.expand.getAttribute('aria-expanded') !== String(expanded)) setExpandIcon(tile.expand, expanded);
    const action = expanded ? 'Свернуть видео' : 'Развернуть видео';
    tile.expand.title = action;
    tile.expand.setAttribute('aria-label', action);
    if (!expanded) tile.setZoom(1);
    tile.expand.setAttribute('aria-expanded', String(expanded));
  }
}

function setExpandIcon(button, expanded) {
    const icon = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    icon.setAttribute('viewBox', '0 0 24 24');
    icon.setAttribute('width', '18');
    icon.setAttribute('height', '18');
    icon.setAttribute('aria-hidden', 'true');
    const path = document.createElementNS(icon.namespaceURI, 'path');
    path.setAttribute('fill', 'currentColor');
    path.setAttribute('d', expanded
      ? 'M9 9V3H7v2.59L3.91 2.5 2.5 3.91 5.59 7H3v2zm12 0V7h-2.59l3.09-3.09-1.41-1.41L17 5.59V3h-2v6zM3 15v2h2.59L2.5 20.09l1.41 1.41L7 18.41V21h2v-6zm12 0v6h2v-2.59l3.09 3.09 1.41-1.41L18.41 17H21v-2z'
      : 'm15 3 2.3 2.3-2.89 2.87 1.42 1.42L18.7 6.7 21 9V3zM3 9l2.3-2.3 2.87 2.89 1.42-1.42L6.7 5.3 9 3H3zm6 12-2.3-2.3 2.89-2.87-1.42-1.42L5.3 17.3 3 15v6zm12-6-2.3 2.3-2.87-2.89-1.42 1.42 2.89 2.87L15 21h6z');
    icon.append(path);
    button.replaceChildren(icon);
}

function createTile(session, item) {
  const element = document.createElement('section');
  element.className = 'call-tile';
  const avatar = document.createElement(item.muted ? 'div' : 'button');
  avatar.className = 'call-avatar';
  if (item.muted) avatar.setAttribute('aria-hidden', 'true');
  else {
    avatar.type = 'button';
    avatar.title = 'Открыть профиль';
    avatar.setAttribute('aria-label', 'Открыть профиль ' + item.name);
    avatar.addEventListener('pointerdown', event => event.stopPropagation());
    avatar.addEventListener('click', () => managed.OpenProfile(session.id, item.userId, item.name,
      session.avatarVersions[item.userId] || ''));
  }
  const camera = createVideo('call-camera');
  const screen = createVideo('call-screen');
  const swap = document.createElement('button');
  swap.type = 'button';
  swap.className = 'call-swap';
  swap.setAttribute('aria-label', 'Переключить камеру и демонстрацию');
  swap.title = 'Переключить камеру и демонстрацию';
  swap.addEventListener('pointerdown', event => event.stopPropagation());
  swap.addEventListener('click', () => {
    tile.cameraFirst = !tile.cameraFirst;
    placeVideo(tile);
  });
  const label = document.createElement('span');
  label.className = 'call-tile-label';
  const expand = document.createElement('button');
  expand.type = 'button';
  expand.className = 'call-expand';
  expand.addEventListener('pointerdown', event => event.stopPropagation());
  expand.addEventListener('keydown', event => event.stopPropagation());
  expand.addEventListener('click', () => {
    setExpanded(session, session.expanded === item.id ? null : item.id);
    publishState(session, session.state);
  });
  element.append(avatar, screen, camera, swap, label, expand);

  const microphone = item.muted ? null : document.createElement('audio');
  const screenAudio = item.muted ? null : document.createElement('audio');
  if (microphone && screenAudio) {
    const sound = document.createElement('details');
    sound.className = 'call-audio-settings';
    const summary = document.createElement('summary');
    summary.setAttribute('aria-label', 'Громкость участника');
    summary.textContent = '⋯';
    sound.addEventListener('pointerdown', event => event.stopPropagation());
    sound.addEventListener('keydown', event => event.stopPropagation());
    summary.addEventListener('click', event => {
      event.preventDefault();
      event.stopPropagation();
      sound.open = !sound.open;
    });
    sound.append(summary, volumeControls(session, microphone, 'Голос', 'Заглушить участника'),
      volumeControls(session, screenAudio, 'Стрим', 'Выключить звук стрима'));
    element.append(microphone, screenAudio, sound);
  }
  session.grid.append(element);
  const tile = { element, avatar, camera, screen, swap, label, expand, microphone, screenAudio };
  configureScreenZoom(session, tile, item.id);
  session.tiles.set(item.id, tile);
  return tile;
}

function configureScreenZoom(session, tile, id) {
  let zoom = 1;
  let startDistance = 0;
  let startZoom = 1;
  const touches = new Map();
  tile.setZoom = value => {
    zoom = Math.min(4, Math.max(1, value));
    tile.screen.style.transform = zoom === 1 ? '' : 'scale(' + zoom + ')';
  };
  tile.zoomBy = factor => tile.setZoom(zoom * factor);
  tile.canZoom = () => session.expanded === id && !tile.screen.hidden;
  tile.element.addEventListener('wheel', event => {
    if (!tile.canZoom() || !event.ctrlKey) return;
    event.preventDefault();
    event.stopPropagation();
    tile.zoomBy(event.deltaY < 0 ? 1.15 : 1 / 1.15);
  }, { passive: false });
  const distance = () => {
    const [a, b] = touches.values();
    return b ? Math.hypot(a.x - b.x, a.y - b.y) : 0;
  };
  tile.element.addEventListener('pointerdown', event => {
    if (event.pointerType !== 'touch' || !tile.canZoom() || event.target.closest('button, details')) return;
    event.stopPropagation();
    tile.element.setPointerCapture(event.pointerId);
    touches.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (touches.size === 2) {
      startDistance = distance();
      startZoom = zoom;
    }
  });
  tile.element.addEventListener('pointermove', event => {
    if (!touches.has(event.pointerId)) return;
    touches.set(event.pointerId, { x: event.clientX, y: event.clientY });
    if (startDistance > 0) tile.setZoom(startZoom * distance() / startDistance);
  });
  for (const type of ['pointerup', 'pointercancel', 'lostpointercapture']) {
    tile.element.addEventListener(type, event => {
      if (touches.delete(event.pointerId)) startDistance = 0;
    });
  }
}

function volumeControls(session, audio, caption, muteCaption) {
  const controls = document.createElement('div');
  const volumeLabel = document.createElement('label');
  const volume = document.createElement('input');
  volume.type = 'range';
  volume.min = '0';
  volume.max = '200';
  volume.value = '100';
  const value = document.createElement('span');
  value.textContent = '100%';
  volumeLabel.append(caption, volume, value);
  const muteLabel = document.createElement('label');
  const mute = document.createElement('input');
  mute.type = 'checkbox';
  muteLabel.append(mute, muteCaption);
  controls.append(volumeLabel, muteLabel);
  let graph;
  audio.releaseGain = () => { graph?.source.disconnect(); graph?.gain.disconnect(); };
  const update = () => {
    const requested = Number(volume.value) / 100;
    value.textContent = `${volume.value}%`;
    const gain = mute.checked ? 0 : requested;
    if (gain > 1 && !graph && window.AudioContext) {
      try {
        session.audioContext ??= new AudioContext();
        const source = session.audioContext.createMediaElementSource(audio);
        const adjustment = session.audioContext.createGain();
        source.connect(adjustment).connect(session.audioContext.destination);
        graph = { source, gain: adjustment };
        audio.volume = 1;
      } catch (error) { console.debug('Q.Sock audio gain', error); }
    }
    if (graph) {
      graph.gain.gain.value = gain;
      session.audioContext.resume().catch(() => {});
    } else audio.volume = Math.min(1, gain);
  };
  volume.addEventListener('input', update);
  mute.addEventListener('change', update);
  return controls;
}

function placeVideo(tile) {
  const both = !tile.camera.hidden && !tile.screen.hidden;
  if (!both) tile.cameraFirst = false;
  tile.camera.classList.toggle('call-video-preview', both && !tile.cameraFirst);
  tile.screen.classList.toggle('call-video-preview', both && !!tile.cameraFirst);
  tile.swap.hidden = !both;
}

function render(session, state) {
  session.state = state;
  const participants = [];
  if (state.call) {
    participants.push({
      id: 'local', userId: session.localUserId, name: 'Вы', initial: session.localInitial, color: session.localAvatarColor,
      stream: state.local, screen: state.screen, muted: true,
    });
    for (const peer of state.peers) {
      participants.push({
        id: peer.id, userId: peer.userId, name: session.names[peer.userId] || 'Участник', color: session.avatarColors[peer.userId],
        stream: peer.stream, screen: peer.screen, muted: false,
        cameraActive: peer.cameraActive, screenActive: peer.screenActive,
      });
    }
  }
  session.grid.classList.toggle('two-participants', participants.length === 2);
  const active = new Set(participants.map(item => item.id));
  for (const [id, tile] of session.tiles) {
    if (active.has(id)) continue;
    for (const medium of [tile.camera, tile.screen, tile.microphone, tile.screenAudio]) {
      if (!medium) continue;
      session.blockedAudio.delete(medium);
      medium.srcObject = null;
      medium.releaseGain?.();
    }
    tile.element.remove();
    session.tiles.delete(id);
  }

  for (const item of participants) {
    const tile = session.tiles.get(item.id) ?? createTile(session, item);
    const cameraFeed = item.cameraActive === false ? null : item.stream;
    const screenFeed = item.screenActive === false ? null : item.screen;
    const hasCamera = hasTrack(cameraFeed, 'video');
    const hasScreen = hasTrack(screenFeed, 'video');
    tile.element.classList.toggle('has-video', hasScreen || hasCamera);
    tile.label.textContent = item.name;
    const initial = item.initial || Array.from(item.name)[0]?.toUpperCase() || '?';
    updateAvatar(session, tile, { ...item, initial, version: session.avatarVersions[item.userId] });
    tile.avatar.hidden = hasCamera || hasScreen;
    tile.expand.hidden = !hasScreen && !hasCamera;
    updateVideo(tile.camera, cameraFeed);
    updateVideo(tile.screen, screenFeed);
    placeVideo(tile);
    updateAudio(session, tile.microphone, item.stream);
    updateAudio(session, tile.screenAudio, screenFeed);
  }

  const expanded = session.tiles.get(session.expanded);
  setExpanded(session, expanded && !expanded.expand.hidden ? session.expanded : null);
  publishState(session, state);
}

function publishState(session, state) {
  managed.Update(session.id, JSON.stringify({
    connected: !!state.call,
    microphone: state.mic,
    camera: state.camera,
    sharing: state.sharing,
    expanded: session.expanded !== null,
    speakerId: session.speakerId ?? null,
    participants: state.call ? state.peers.length + 1 : 0,
  }));
}

export const media = {
  async microphones() {
    try {
      const devices = await navigator.mediaDevices.enumerateDevices();
      return JSON.stringify(devices.filter(device => device.kind === 'audioinput' && device.deviceId &&
        !['default', 'communications'].includes(device.deviceId)).map((device, index) => ({
          id: device.deviceId, name: device.label || 'Микрофон ' + (index + 1),
        })));
    } catch { return '[]'; }
  },
  createHost(id) {
    const host = document.createElement('div');
    const grid = document.createElement('div');
    grid.className = 'call-media';
    host.append(grid);
    for (const type of ['pointerdown', 'pointermove', 'pointerup', 'pointercancel', 'click']) {
      grid.addEventListener(type, event => event.stopPropagation());
    }
    const events = new Map();
    const hub = {
      connectionId: '',
      invoke: async (method, ...args) => JSON.parse(await managed.Invoke(id, method, JSON.stringify(args))),
      on: (name, callback) => events.set(name, callback),
      off: (name) => events.delete(name),
    };
    const session = { id, grid, hub, events, names: {}, tiles: new Map(), blockedAudio: new Set() };
    session.gestures = new AbortController();
    const resumeAudio = () => {
      for (const audio of session.blockedAudio) playAudio(session, audio);
      session.blockedAudio.clear();
    };
    for (const event of ['click', 'pointerup', 'keydown']) {
      document.addEventListener(event, resumeAudio, { capture: true, signal: session.gestures.signal });
    }
    session.engine = new VoiceSession(hub, (state) => render(session, state), (message) => managed.Notice(id, message));
    document.addEventListener('keydown', event => {
      const tile = session.tiles.get(session.expanded);
      if (!event.ctrlKey || !tile?.canZoom() || !session.grid.getClientRects().length ||
          event.target.closest?.('input, textarea, [contenteditable=true]')) return;
      if (event.key === '+' || event.key === '=') tile.zoomBy(1.15);
      else if (event.key === '-') tile.zoomBy(1 / 1.15);
      else if (event.key === '0') tile.setZoom(1);
      else return;
      event.preventDefault();
      event.stopPropagation();
    }, { capture: true, signal: session.gestures.signal });
    let samplingVoice = false;
    session.speechTimer = setInterval(async () => {
      if (!session.state?.call || samplingVoice) return;
      const state = session.state;
      let speakerId = null;
      let localSpeaking = false;
      const sender = state.peers[0]?.pc.getTransceivers()[0]?.sender;
      if (state.mic && sender?.getStats) {
        samplingVoice = true;
        try {
          const stats = await sender.getStats();
          if (session.state?.call !== state.call) return;
          localSpeaking = Array.from(stats.values()).some(stat => stat.type === 'media-source' &&
            stat.kind === 'audio' && (stat.audioLevel ?? 0) > 0.02);
        } catch { } finally { samplingVoice = false; }
      }
      const now = performance.now();
      if (localSpeaking) session.localSpokeAt = now;
      localSpeaking = !!state.mic && now - (session.localSpokeAt ?? -Infinity) < 700;
      session.tiles.get('local')?.element.classList.toggle('speaking', localSpeaking);
      for (const peer of session.state.peers) {
        const receiver = peer.pc.getTransceivers()[0]?.receiver;
        const tile = session.tiles.get(peer.id);
        const sources = receiver?.getSynchronizationSources?.() ?? [];
        if (tile && sources.some(source => (source.audioLevel ?? 0) > 0.02 && now - source.timestamp < 400))
          tile.spokeAt = now;
        const speaking = now - (tile?.spokeAt ?? -Infinity) < 700;
        tile?.element.classList.toggle('speaking', speaking);
        if (speaking) speakerId ??= peer.userId;
      }
      if (localSpeaking) speakerId ??= session.localUserId;
      if (speakerId !== session.speakerId) {
        session.speakerId = speakerId;
        publishState(session, session.state);
      }
    }, 250);
    sessions.set(id, session);
    return host;
  },

  setTheme(id, background, panel, muted, text) {
    const grid = sessions.get(id)?.grid;
    if (!grid) return;
    grid.style.setProperty('--call-background', background);
    grid.style.setProperty('--call-panel', panel);
    grid.style.setProperty('--call-muted', muted);
    grid.style.setProperty('--call-text', text);
  },

  async command(id, command, json) {
    const session = sessions.get(id);
    if (!session) return;
    const data = JSON.parse(json);
    if (command === 'join') {
      if (data.ice?.transport === 'livekit' && !(session.engine instanceof LiveKitSession)) {
        await session.engine.dispose();
        session.engine = new LiveKitSession(session.hub, state => render(session, state),
          message => managed.Notice(id, message));
      }
      session.hub.connectionId = data.connectionId;
      session.names = data.names;
      session.localInitial = data.localInitial;
      session.avatarColors = data.avatarColors;
      session.avatarVersions = data.avatarVersions;
      session.localUserId = data.localUserId;
      session.localAvatarColor = data.localAvatarColor;
      await session.engine.join(data.call, data.ice);
    } else if (command === 'rejoin') {
      session.hub.connectionId = data;
      await session.engine.rejoin();
    } else if (command === 'mic') await session.engine.mic();
    else if (command === 'camera') await session.engine.camera();
    else if (command === 'share') await session.engine.share(data);
    else if (command === 'mic-options') await session.engine.setMicrophoneOptions(data);
    else if (command === 'leave') await session.engine.leave();
    else if (command === 'dispose') {
      try {
        await session.engine.dispose();
      } finally {
        session.gestures.abort();
        clearInterval(session.speechTimer);
        if (session.audioContext) session.audioContext.close().catch(() => {});
        sessions.delete(id);
      }
    } else throw Error('Неизвестная команда медиамоста.');
  },

  receive(id, name, json) {
    sessions.get(id)?.events.get(name)?.(JSON.parse(json));
  },
};
