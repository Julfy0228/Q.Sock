const nativeScreens = new WeakMap();

function stopMedia(stream) {
  if (!stream) return;
  nativeScreens.get(stream)?.();
  for (const track of stream.getTracks()) track.stop();
}

function captureAndroidScreen(signal) {
  return new Promise((resolve, reject) => {
    const canvas = document.createElement('canvas');
    const context = canvas.getContext('2d');
    let stream;
    let decoding = false;
    let closed = false;
    const finish = (requestStop) => {
      if (closed) return;
      closed = true;
      clearTimeout(timeout);
      signal.removeEventListener('abort', cancel);
      delete window.qsockAndroidProjection;
      if (requestStop) window.prompt('qsock-screen-stop');
      if (!stream && signal.aborted) resolve(null);
      else if (!stream) reject(Error('Демонстрация экрана не запущена.'));
      else if (!requestStop) stream.getVideoTracks()[0]?.dispatchEvent(new Event('ended'));
    };
    const cancel = () => finish(true);
    const timeout = setTimeout(() => finish(true), 30_000);
    window.qsockAndroidProjection = {
      frame(base64) {
        if (closed || decoding) return;
        decoding = true;
        const image = new Image();
        image.onload = () => {
          decoding = false;
          if (closed) return;
          if (canvas.width !== image.width) canvas.width = image.width;
          if (canvas.height !== image.height) canvas.height = image.height;
          context.drawImage(image, 0, 0);
          if (stream) return;
          stream = canvas.captureStream(8);
          nativeScreens.set(stream, () => finish(true));
          clearTimeout(timeout);
          resolve(stream);
        };
        image.onerror = () => { decoding = false; };
        image.src = 'data:image/jpeg;base64,' + base64;
      },
      ended: () => finish(false),
      failed: () => finish(false),
    };
    signal.addEventListener('abort', cancel, { once: true });
    if (!context || !canvas.captureStream || window.prompt('qsock-screen-start') !== 'ok') finish(false);
  });
}

export class VoiceSession {
  constructor(hub, changed, notice, devices = navigator.mediaDevices) {
    this.hub = hub;
    this.devices = devices;
    this.changed = changed;
    this.notice = notice;
    this.peers = new Map();
    this.local = new MediaStream();
    this.screen = null;
    this.screenOptions = { maxSide: 720, framesPerSecond: 30, includeAudio: false };
    this.microphoneOptions = { noiseSuppression: true };
    this.call = null;
    this.mutedByModerator = false;
    this.canShare = true;
    this.captureVersion = 0;
    this.pendingCapture = new Set();
    this.handlers = {
      RtcSignal: (x) => this.receive(x).catch((error) => this.reportMediaError(error)),
      PeerLeft: (x) => this.drop(x.connectionId),
      CallEnded: (x) => {
        if (x.callId === this.call?.id) this.leave().catch((error) => console.error(error));
      },
      CallModerated: (x) => this.moderate(x).catch((error) => this.reportMediaError(error)),
    };
    for (const [k, v] of Object.entries(this.handlers)) hub.on(k, v);
  }
  reportMediaError(error) {
    console.error('Q.Sock call media', error);
    if (this.call) this.notice('Не удалось передать звук или видео.');
  }
  async join(call, ice) {
    await this.leave();
    this.call = call;
    try {
      this.ice = ice;
      await this.rejoin();
    } catch (e) {
      await this.leave();
      throw e;
    }
  }
  async rejoin() {
    const call = this.call;
    if (!call) return;
    for (const id of [...this.peers.keys()]) this.drop(id);
    const info = await this.hub.invoke('JoinCall', call.id);
    if (this.call !== call) return;
    this.mutedByModerator = info.muted;
    this.canShare = info.canShare;
    if (info.muted) await this.stopMicrophone();
    if (!info.canShare) await this.stopShare();
    for (const p of info.peers) this.peer(p.connectionId, p.userId, true);
    this.update();
  }
  peer(id, userId, initiate = false) {
    if (this.peers.has(id)) return this.peers.get(id);
    const pc = new RTCPeerConnection(this.ice);
    const item = {
      id,
      userId,
      pc,
      stream: new MediaStream(),
      screen: new MediaStream(),
      makingOffer: false,
      settingRemoteAnswer: false,
      ignoreOffer: false,
      signalQueue: Promise.resolve(),
      pendingCandidates: [],
      retryTimer: null,
      restartedIce: false,
      announced: false,
    };
    this.peers.set(id, item);
    if (initiate) {
      for (const kind of ['audio', 'video', 'video', 'audio']) {
        pc.addTransceiver(kind, { direction: 'sendrecv' });
      }
      this.attachMedia(item).catch((error) => this.reportMediaError(error));
    }
    pc.onicecandidate = ({ candidate }) =>
      candidate &&
      this.hub
        .invoke('Signal', id, 'candidate', candidate.toJSON())
        .catch((error) => this.reportMediaError(error));
    pc.ontrack = ({ track, transceiver }) => {
      const slot = pc.getTransceivers().indexOf(transceiver);
      const stream = slot === 2 || slot === 3 ? item.screen : item.stream;
      stream.addTrack(track);
      track.onended = () => {
        stream.removeTrack(track);
        this.update();
      };
      track.onmute = () => this.update();
      track.onunmute = () => this.update();
      this.update();
    };
    pc.onconnectionstatechange = () => this.update();
    pc.oniceconnectionstatechange = () => {
      clearTimeout(item.retryTimer);
      const state = pc.iceConnectionState;
      if (state === 'connected' || state === 'completed') item.restartedIce = false;
      if (state !== 'failed' && state !== 'disconnected') return;
      item.retryTimer = setTimeout(() => {
        if (this.peers.get(id) !== item) return;
        // Only the original offerer restarts ICE, so both clients never restart at once.
        if (initiate && !item.restartedIce && typeof pc.restartIce === 'function') {
          item.restartedIce = true;
          pc.restartIce();
        } else if (pc.iceConnectionState === 'failed') {
          const hasRelay = this.ice?.iceServers?.some(server =>
            [server.urls].flat().some(url => /^turns?:/i.test(url))
          );
          this.notice(hasRelay
            ? 'Не удалось передать звук или видео. Проверьте, доступен ли TURN-сервер.'
            : 'Не удалось передать звук или видео. На сервере не настроен TURN для связи между разными сетями.');
        }
      }, state === 'failed' ? 0 : 5000);
    };
    pc.onnegotiationneeded = async () => {
      try {
        item.makingOffer = true;
        await pc.setLocalDescription();
        await this.hub.invoke('Signal', id, 'description', pc.localDescription.toJSON());
        item.announced = true;
        await this.sendMedia(item);
      } catch (e) {
        this.reportMediaError(e);
      } finally {
        item.makingOffer = false;
      }
    };
    return item;
  }
  async receive({ from, type, data, callId, userId }) {
    if (callId !== this.call?.id) return;
    if (type === 'media' && !this.peers.has(from)) return;
    const peer = this.peer(from, userId);
    const next = peer.signalQueue.then(() => {
      if (this.call?.id === callId && this.peers.get(from) === peer)
        return this.applySignal(peer, from, type, data);
    });
    peer.signalQueue = next.catch(() => {});
    return next;
  }
  async applySignal(p, from, type, data) {
    const pc = p.pc;
    if (type === 'media') {
      p.cameraActive = data.camera;
      p.screenActive = data.screen;
      this.update();
    } else if (type === 'description') {
      const polite = this.hub.connectionId.localeCompare(from) > 0;
      const readyForOffer = !p.makingOffer && (pc.signalingState === 'stable' || p.settingRemoteAnswer);
      const collision = data.type === 'offer' && !readyForOffer;
      p.ignoreOffer = !polite && collision;
      if (p.ignoreOffer) return;
      p.settingRemoteAnswer = data.type === 'answer';
      try {
        await pc.setRemoteDescription(data);
      } finally {
        p.settingRemoteAnswer = false;
      }
      for (const candidate of p.pendingCandidates.splice(0)) await pc.addIceCandidate(candidate);
      if (data.type === 'offer') {
        for (const transceiver of pc.getTransceivers()) {
          if (transceiver.direction !== 'stopped') transceiver.direction = 'sendrecv';
        }
        await this.attachMedia(p);
        await pc.setLocalDescription();
        await this.hub.invoke('Signal', from, 'description', pc.localDescription.toJSON());
        p.announced = true;
        await this.sendMedia(p);
      }
    } else if (type === 'candidate') {
      if (p.ignoreOffer) return;
      if (pc.remoteDescription) await pc.addIceCandidate(data);
      else p.pendingCandidates.push(data);
    }
  }
  async sendMedia(peer) {
    if (!this.ice?.mediaState || !peer.announced || this.peers.get(peer.id) !== peer) return;
    try {
      await this.hub.invoke('Signal', peer.id, 'media', {
        camera: this.local.getVideoTracks().length > 0,
        screen: this.screen !== null,
      });
    } catch (error) {
      if (this.peers.get(peer.id) === peer) this.reportMediaError(error);
    }
  }
  async sendMediaToPeers() {
    await Promise.all([...this.peers.values()].map(peer => this.sendMedia(peer)));
  }
  async replaceTrack(peer, slot, track) {
    if (peer.pc.signalingState === 'closed') return;
    const sender = peer.pc.getTransceivers()[slot]?.sender;
    if (!sender || sender.track === track) return;
    try {
      await sender.replaceTrack(track);
    } catch (error) {
      if (peer.pc.signalingState !== 'closed') throw error;
    }
  }
  async attachMedia(peer) {
    await Promise.all([
      this.replaceTrack(peer, 0, this.local.getAudioTracks()[0] || null),
      this.replaceTrack(peer, 1, this.local.getVideoTracks()[0] || null),
      this.replaceTrack(peer, 2, this.screen?.getVideoTracks()[0] || null),
      this.replaceTrack(peer, 3, this.screen?.getAudioTracks()[0] || null),
    ]);
    if (this.screen) await this.applyScreenBitrate(peer);
  }

  async applyScreenBitrate(peer) {
    const sender = peer.pc.getTransceivers()[2]?.sender;
    const parameters = sender?.getParameters();
    if (!parameters?.encodings?.length) return;
    const { maxSide, framesPerSecond } = this.screenOptions;
    const baseline = maxSide === 1080 ? 2500000 : maxSide === 720 ? 1300000 : 650000;
    const bitrate = Math.round(baseline * Math.sqrt(framesPerSecond / 30));
    for (const encoding of parameters.encodings) {
      encoding.maxBitrate = bitrate;
      encoding.maxFramerate = framesPerSecond;
    }
    try { await sender.setParameters(parameters); }
    catch (error) { if (peer.pc.signalingState !== 'closed') console.debug('Q.Sock screen bitrate', error); }
  }
  async capture(kind, request) {
    if (this.pendingCapture.has(kind)) return null;
    this.pendingCapture.add(kind);
    const version = this.captureVersion;
    try {
      const stream = await request();
      if (!stream) return null;
      if (
        version !== this.captureVersion ||
        !this.call ||
        (kind === 'mic' && this.mutedByModerator) ||
        (kind === 'screen' && !this.canShare)
      ) {
        stopMedia(stream);
        return null;
      }
      return stream;
    } finally {
      this.pendingCapture.delete(kind);
    }
  }
  async requestDevice(feature, constraints) {
    const policy = document.permissionsPolicy ?? document.featurePolicy;
    if (!window.isSecureContext || !this.devices?.getUserMedia) {
      this.notice('Камера и микрофон доступны на странице Q.Sock, открытой по HTTPS.');
      return null;
    }
    if (policy?.allowsFeature(feature) === false) {
      this.notice('Откройте страницу Q.Sock отдельно и разрешите доступ к камере или микрофону.');
      return null;
    }
    try {
      return await this.devices.getUserMedia(constraints);
    } catch (error) {
      console.warn('Q.Sock media capture:', feature, error.name);
      const microphone = feature === 'microphone';
      switch (error.name) {
        case 'NotAllowedError':
        case 'PermissionDeniedError':
        case 'SecurityError':
          this.notice(microphone
            ? 'Разрешите микрофон в настройках сайта и телефона, затем нажмите кнопку ещё раз.'
            : 'Разрешите камеру в настройках сайта и телефона, затем нажмите кнопку ещё раз.');
          break;
        case 'NotFoundError':
        case 'OverconstrainedError':
          this.notice(microphone ? 'Микрофон не найден. Проверьте выбранное устройство.' : 'Камера не найдена.');
          break;
        case 'NotReadableError':
        case 'AbortError':
          this.notice(microphone ? 'Микрофон занят или недоступен.' : 'Камера занята или недоступна.');
          break;
        default:
          this.notice(microphone ? 'Не удалось включить микрофон.' : 'Не удалось включить камеру.');
      }
      return null;
    }
  }
  microphoneConstraints(options = this.microphoneOptions) {
    return { noiseSuppression: options.noiseSuppression, echoCancellation: options.echoCancellation ?? true,
      ...(options.deviceId ? { deviceId: { exact: options.deviceId } } : {}) };
  }
  async setMicrophoneOptions(options) {
    if ((options.deviceId || '') !== (this.microphoneOptions.deviceId || '') &&
        this.local.getAudioTracks().length) {
      this.notice('Чтобы сменить устройство, выключите и снова включите микрофон.');
    }
    const current = this.local.getAudioTracks()[0];
    if (current?.applyConstraints) {
      await current.applyConstraints({ noiseSuppression: options.noiseSuppression, echoCancellation: options.echoCancellation ?? true });
    }
    this.microphoneOptions = options;
  }
  async mic() {
    if (!this.call) throw Error('Сначала подключитесь к звонку.');
    if (this.mutedByModerator) {
      this.notice('Микрофон ограничен модератором.');
      return;
    }
    const current = this.local.getAudioTracks()[0];
    if (current) {
      await this.stopMicrophone();
    } else {
      const stream = await this.capture('mic', () => this.requestDevice('microphone', { audio: this.microphoneConstraints() }));
      if (!stream) return;
      const track = stream.getAudioTracks()[0];
      this.local.addTrack(track);
      for (const peer of this.peers.values()) await this.replaceTrack(peer, 0, track);
    }
    this.update();
  }
  async stopMicrophone() {
    const current = this.local.getAudioTracks()[0];
    if (!current) return;
    current.stop();
    this.local.removeTrack(current);
    for (const peer of this.peers.values()) await this.replaceTrack(peer, 0, null);
  }
  async camera() {
    if (!this.call) throw Error('Сначала подключитесь к звонку.');
    const old = this.local.getVideoTracks()[0];
    if (old) {
      old.stop();
      this.local.removeTrack(old);
      for (const p of this.peers.values()) await this.replaceTrack(p, 1, null);
    } else {
      const stream = await this.capture('camera', () => this.requestDevice('camera', { video: { facingMode: { ideal: 'user' } } }));
      if (!stream) return;
      const track = stream.getVideoTracks()[0];
      this.local.addTrack(track);
      for (const p of this.peers.values()) await this.replaceTrack(p, 1, track);
    }
    this.update();
    await this.sendMediaToPeers();
  }
  async share(options) {
    if (!this.call) throw Error('Сначала подключитесь к звонку.');
    if (!this.canShare) throw Error('Демонстрация экрана ограничена модератором.');
    if (this.screen) {
      if (!options) {
        await this.stopShare();
        return;
      }
      const track = this.screen.getVideoTracks()[0];
      await track.applyConstraints({
        width: { max: options.maxSide },
        height: { max: options.maxSide },
        frameRate: { ideal: options.framesPerSecond, max: options.framesPerSecond },
      });
      this.screenOptions = options;
      for (const peer of this.peers.values()) await this.applyScreenBitrate(peer);
      return;
    }
    if (!window.qsockAndroidCall && !this.devices?.getDisplayMedia)
      throw Error('Этот браузер не поддерживает захват экрана.');
    if (this.pendingCapture.has('screen')) return;
    if (options) this.screenOptions = options;
    const { maxSide, framesPerSecond, includeAudio } = this.screenOptions;
    const capture = new AbortController();
    this.screenCapture = capture;
    const stream = await this.capture('screen', () => window.qsockAndroidCall ? captureAndroidScreen(capture.signal) : this.devices.getDisplayMedia({
      video: {
        width: { max: maxSide },
        height: { max: maxSide },
        frameRate: { ideal: framesPerSecond, max: framesPerSecond },
      },
      audio: includeAudio ? { suppressLocalAudioPlayback: false } : false,
      systemAudio: includeAudio ? 'include' : 'exclude',
      windowAudio: includeAudio ? 'window' : 'exclude',
    })).finally(() => {
      if (this.screenCapture === capture) this.screenCapture = null;
    });
    if (!stream) return;
    this.screen = stream;
    if (includeAudio && stream.getAudioTracks().length === 0)
      this.notice('Выбранный источник не передаёт звук.');
    const track = this.screen.getVideoTracks()[0];
    track.onended = () => this.stopShare().catch((error) => this.reportMediaError(error));
    try {
      for (const peer of this.peers.values()) await this.attachMedia(peer);
    } catch (error) {
      await this.stopShare();
      throw error;
    }
    this.update();
    await this.sendMediaToPeers();
  }
  async stopShare() {
    this.screenCapture?.abort();
    if (!this.screen) return;
    const stream = this.screen;
    this.screen = null;
    stopMedia(stream);
    for (const peer of this.peers.values()) {
      await this.replaceTrack(peer, 2, null);
      await this.replaceTrack(peer, 3, null);
    }
    this.update();
    await this.sendMediaToPeers();
  }
  async moderate({ callId, action }) {
    if (callId !== this.call?.id) return;
    if (action === 'remove') {
      this.notice('Вы исключены из звонка.');
      await this.leave();
    }
    if (action === 'mute') {
      this.mutedByModerator = true;
      await this.stopMicrophone();
    }
    if (action === 'allow-mic') this.mutedByModerator = false;
    if (action === 'deny-share') {
      this.canShare = false;
      await this.stopShare();
    }
    if (action === 'allow-share') this.canShare = true;
    this.update();
  }
  drop(id) {
    const p = this.peers.get(id);
    if (p) {
      clearTimeout(p.retryTimer);
      p.pc.oniceconnectionstatechange = null;
      p.pc.close();
      for (const t of p.stream.getTracks()) t.stop();
      for (const track of p.screen.getTracks()) track.stop();
      this.peers.delete(id);
      this.update();
    }
  }
  update() {
    this.changed({
      call: this.call,
      local: this.local,
      screen: this.screen,
      peers: [...this.peers.values()],
      mic: this.local.getAudioTracks().some((t) => t.enabled),
      camera: this.local.getVideoTracks().length > 0,
      sharing: !!this.screen,
    });
  }
  async leave() {
    this.captureVersion++;
    this.screenCapture?.abort();
    const had = this.call;
    this.call = null;
    stopMedia(this.local);
    stopMedia(this.screen);
    for (const id of [...this.peers.keys()]) this.drop(id);
    this.local = new MediaStream();
    this.screen = null;
    this.update();
    if (had) await this.hub.invoke('LeaveCall').catch(() => {});
  }
  async dispose() {
    await this.leave();
    for (const [k, v] of Object.entries(this.handlers)) this.hub.off(k, v);
  }
}
