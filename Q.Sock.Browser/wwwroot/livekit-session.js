import { VoiceSession } from './engine.js';

let sdkPromise;

function loadLiveKit() {
  if (globalThis.LivekitClient) return Promise.resolve(globalThis.LivekitClient);
  if (!sdkPromise) {
    sdkPromise = new Promise((resolve, reject) => {
      const script = document.createElement('script');
      script.src = new URL('./lib/livekit-client.umd.min.js', import.meta.url).href;
      script.onload = () => globalThis.LivekitClient
        ? resolve(globalThis.LivekitClient) : reject(Error('Не удалось загрузить медиаклиент.'));
      script.onerror = () => reject(Error('Не удалось загрузить медиаклиент.'));
      document.head.append(script);
    }).catch(error => { sdkPromise = null; throw error; });
  }
  return sdkPromise;
}

function userId(identity) {
  const raw = identity?.split(':')[0];
  if (!/^[0-9a-f]{32}$/i.test(raw || '')) return null;
  return `${raw.slice(0, 8)}-${raw.slice(8, 12)}-${raw.slice(12, 16)}-${raw.slice(16, 20)}-${raw.slice(20)}`.toLowerCase();
}

/** LiveKit transport behind the same view and media controls as VoiceSession. */
export class LiveKitSession extends VoiceSession {
  constructor(hub, changed, notice, devices, sdkLoader = loadLiveKit) {
    super(hub, changed, notice, devices);
    // SignalR still carries call membership and moderation, but its legacy RTC
    // packets must never create a peer-to-peer connection in an SFU session.
    hub.off('RtcSignal', this.handlers.RtcSignal);
    delete this.handlers.RtcSignal;
    this.sdkLoader = sdkLoader;
    this.room = null;
    this.published = new Map();
    this.remoteTracks = new Set();
    this.refreshPlayback = () => this.update();
    this.publishQueue = Promise.resolve();
    this.roomGeneration = 0;
  }

  async rejoin() {
    const call = this.call;
    if (!call) return;
    const generation = ++this.roomGeneration;
    const info = await this.hub.invoke('JoinCall', call.id);
    if (this.call !== call || generation !== this.roomGeneration) {
      if (!this.call) await this.hub.invoke('LeaveCall').catch(() => {});
      return;
    }
    this.mutedByModerator = info.muted;
    this.canShare = info.canShare;
    if (info.muted) await this.stopMicrophone();
    if (!info.canShare) await this.stopShare();

    const [credentials, sdk] = await Promise.all([
      this.hub.invoke('MediaToken', call.id), this.sdkLoader(),
    ]);
    if (this.call !== call || generation !== this.roomGeneration) return;
    const previous = this.room;
    this.room = null;
    this.published.clear();
    this.watchRemoteTracks(new Set());
    if (previous) await previous.disconnect();
    if (this.call !== call || generation !== this.roomGeneration) return;
    // The shared renderer uses MediaStream directly. LiveKit cannot observe the
    // video elements through Track.attach(), so adaptiveStream would pause them.
    const room = new sdk.Room({ adaptiveStream: false, dynacast: true });
    this.sdk = sdk;
    this.room = room;
    const refresh = () => { if (this.room === room) this.refreshPeers(); };
    for (const event of [sdk.RoomEvent.ParticipantConnected, sdk.RoomEvent.ParticipantDisconnected,
      sdk.RoomEvent.TrackSubscribed, sdk.RoomEvent.TrackUnsubscribed, sdk.RoomEvent.TrackMuted,
      sdk.RoomEvent.TrackUnmuted, sdk.RoomEvent.TrackPublished, sdk.RoomEvent.TrackUnpublished]) {
      if (event) room.on(event, refresh);
    }
    room.on(sdk.RoomEvent.Disconnected, () => {
      if (this.room !== room) return;
      this.room = null;
      this.published.clear();
      this.watchRemoteTracks(new Set());
      this.peers.clear();
      this.update();
    });
    try {
      await room.connect(credentials.url, credentials.token);
      if (this.call !== call || generation !== this.roomGeneration) {
        if (this.room === room) this.room = null;
        await room.disconnect();
        return;
      }
      this.refreshPeers();
      await this.syncPublished();
    } catch (error) {
      if (this.room === room) {
        this.room = null;
        this.watchRemoteTracks(new Set());
      }
      await room.disconnect();
      throw error;
    }
  }

  refreshPeers() {
    if (!this.room) return;
    const next = new Map();
    const remoteTracks = new Set();
    for (const participant of this.room.remoteParticipants.values()) {
      const id = participant.identity;
      const user = userId(id);
      if (!user) continue;
      const old = this.peers.get(id);
      const peer = old ?? { id, userId: user, stream: new MediaStream(), screen: new MediaStream(),
        pc: { getTransceivers: () => [], close() {}, signalingState: 'stable' } };
      const camera = [];
      const screen = [];
      for (const publication of participant.trackPublications.values()) {
        const track = publication.track?.mediaStreamTrack;
        if (!track || publication.isMuted) continue;
        remoteTracks.add(track);
        const source = publication.source;
        if (source === this.sdk.Track.Source.ScreenShare || source === this.sdk.Track.Source.ScreenShareAudio)
          screen.push(track);
        else camera.push(track);
      }
      peer.stream = new MediaStream(camera);
      peer.screen = new MediaStream(screen);
      peer.cameraActive = camera.some(track => track.kind === 'video');
      peer.screenActive = screen.some(track => track.kind === 'video');
      next.set(id, peer);
    }
    this.peers = next;
    this.watchRemoteTracks(remoteTracks);
    this.update();
  }

  watchRemoteTracks(next) {
    // TrackSubscribed can arrive before the first RTP frame. The renderer hides
    // muted tracks, so render again when the native track becomes playable.
    for (const track of this.remoteTracks) {
      if (next.has(track)) continue;
      for (const event of ['mute', 'unmute', 'ended'])
        track.removeEventListener(event, this.refreshPlayback);
    }
    for (const track of next) {
      if (this.remoteTracks.has(track)) continue;
      for (const event of ['mute', 'unmute', 'ended'])
        track.addEventListener(event, this.refreshPlayback);
    }
    this.remoteTracks = next;
  }

  syncPublished() {
    const work = async () => {
      const room = this.room;
      if (!room || !this.call) return;
      const source = this.sdk.Track.Source;
      const desired = new Map([
        [source.Microphone, this.local.getAudioTracks()[0]],
        [source.Camera, this.local.getVideoTracks()[0]],
        [source.ScreenShare, this.screen?.getVideoTracks()[0]],
        [source.ScreenShareAudio, this.screen?.getAudioTracks()[0]],
      ]);
      for (const [kind, current] of this.published) {
        if (current.mediaStreamTrack === desired.get(kind)) continue;
        await room.localParticipant.unpublishTrack(current, false);
        this.published.delete(kind);
      }
      for (const [kind, track] of desired) {
        if (!track || this.published.has(kind)) continue;
        const publication = await room.localParticipant.publishTrack(track, { source: kind });
        if (this.room !== room || !this.call) {
          await room.localParticipant.unpublishTrack(publication.track, false);
          return;
        }
        this.published.set(kind, publication.track);
      }
    };
    const result = this.publishQueue.then(work);
    this.publishQueue = result.catch(() => {});
    return result;
  }

  async replaceTrack() { /* Tracks are published once to the SFU, rather than once per peer. */ }
  async sendMediaToPeers() { /* LiveKit publishes track state to subscribers. */ }
  async applyScreenBitrate() { /* LiveKit controls transport encoding. */ }

  drop(id) {
    if (this.peers.delete(id)) this.update();
  }

  async mic() { await super.mic(); await this.syncPublished(); }
  async camera() { await super.camera(); await this.syncPublished(); }
  async share(options) { await super.share(options); await this.syncPublished(); }
  async stopMicrophone() { await super.stopMicrophone(); await this.syncPublished(); }
  async stopShare() { await super.stopShare(); await this.syncPublished(); }

  async leave() {
    ++this.roomGeneration;
    const room = this.room;
    this.room = null;
    this.published.clear();
    this.watchRemoteTracks(new Set());
    try {
      if (room) await room.disconnect();
    } finally {
      await super.leave();
    }
  }
}
