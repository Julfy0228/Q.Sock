package org.qsock.rtc;

import android.content.Context;
import android.content.Intent;
import android.media.projection.MediaProjection;
import android.os.Handler;
import android.os.Looper;
import java.nio.ByteBuffer;
import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONObject;
import org.webrtc.*;
import org.webrtc.audio.JavaAudioDeviceModule;

/** The native media engine. Authentication and SignalR stay in the managed client. */
public final class NativeRtc {
    private static boolean initialized;
    private static final MediaStreamTrack.MediaType[] SLOTS = {
        MediaStreamTrack.MediaType.MEDIA_TYPE_AUDIO, MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO,
        MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO, MediaStreamTrack.MediaType.MEDIA_TYPE_AUDIO
    };
    private final Context context;
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final JavaAudioDeviceModule audio;
    private boolean noiseSuppression = true;
    private long localSample;
    private volatile long localSpokeAt;
    private final EglBase egl;
    private final PeerConnectionFactory factory;
    private final PeerConnection.RTCConfiguration config;
    private final Map<String, Peer> peers = new LinkedHashMap<>();
    private final ArrayDeque<String> outgoing = new ArrayDeque<>();
    private final Videos local = new Videos();
    private AudioSource micSource;
    private AudioTrack mic;
    private Capture camera;
    private Capture screen;
    private int screenGeneration;
    private int screenBitrate = 1_300_000;
    private int screenFps = 30;
    private int screenMaxSide = 720;
    private int capturedWidth;
    private int capturedHeight;
    private boolean capturedSizeKnown;
    private boolean closed;

    public NativeRtc(Context context, String iceJson) throws Exception {
        this.context = context;
        JSONObject ice = new JSONObject(iceJson);
        JSONArray servers = ice.optJSONArray("iceServers");
        List<PeerConnection.IceServer> parsed = new ArrayList<>();
        for (int i = 0; servers != null && i < servers.length(); ++i) {
            JSONObject item = servers.getJSONObject(i);
            List<String> urls = new ArrayList<>();
            JSONArray array = item.optJSONArray("urls");
            if (array != null) {
                for (int j = 0; j < array.length(); ++j) urls.add(array.getString(j));
            } else if (item.opt("urls") instanceof String) urls.add(item.getString("urls"));
            if (!urls.isEmpty()) parsed.add(PeerConnection.IceServer.builder(urls)
                .setUsername(item.optString("username", ""))
                .setPassword(item.optString("credential", "")).createIceServer());
        }
        config = new PeerConnection.RTCConfiguration(parsed);
        config.sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN;
        if ("relay".equals(ice.optString("iceTransportPolicy")))
            config.iceTransportsType = PeerConnection.IceTransportsType.RELAY;
        if (!initialized) {
            PeerConnectionFactory.initialize(PeerConnectionFactory.InitializationOptions.builder(context)
                .createInitializationOptions());
            initialized = true;
        }
        egl = EglBase.create();
        audio = JavaAudioDeviceModule.builder(context).setUseHardwareNoiseSuppressor(false).createAudioDeviceModule();
        factory = PeerConnectionFactory.builder()
            .setAudioDeviceModule(audio)
            .setVideoEncoderFactory(new DefaultVideoEncoderFactory(egl.getEglBaseContext(), true, false))
            .setVideoDecoderFactory(new DefaultVideoDecoderFactory(egl.getEglBaseContext()))
            .createPeerConnectionFactory();
    }

    public byte[] takeFrame(String id, boolean screen) {
        Peer peer = id == null ? null : peers.get(id);
        Videos videos = id == null ? local : peer == null ? null : peer.videos;
        if (videos == null) return null;
        return (screen ? videos.screen : videos.camera).take();
    }

    public void audioVolume(String id, double microphone, double screen) {
        Peer peer = peers.get(id);
        if (peer == null) return;
        peer.voiceVolume = microphone;
        peer.screenVolume = screen;
        peer.applyVolume();
    }

    public boolean speaking(String id) {
        Peer peer = peers.get(id);
        if (peer == null) return false;
        peer.sampleSpeaking();
        return peer.lastSpokeAt != 0 && System.nanoTime() - peer.lastSpokeAt < 700_000_000L;
    }
    public boolean localSpeaking() {
        if (mic == null || peers.isEmpty()) return false;
        long now = System.nanoTime();
        if (now - localSample >= 350_000_000L) {
            localSample = now;
            Peer peer = peers.values().iterator().next();
            List<RtpTransceiver> media = peer.mediaSlots();
            if (!media.isEmpty()) peer.pc.getStats(media.get(0).getSender(), report -> {
                for (RTCStats stats : report.getStatsMap().values()) {
                    if ("media-source".equals(stats.getType()) &&
                        stats.getMembers().get("audioLevel") instanceof Number &&
                        ((Number) stats.getMembers().get("audioLevel")).doubleValue() > 0.02) {
                        localSpokeAt = System.nanoTime();
                        break;
                    }
                }
            });
        }
        return localSpokeAt != 0 && now - localSpokeAt < 600_000_000L;
    }
    public String poll() { return outgoing.pollFirst(); }
    private void emit(String target, String type, JSONObject data) {
        if (closed) return;
        try {
            outgoing.addLast(new JSONObject().put("target", target).put("type", type)
                .put("data", data).toString());
        } catch (Exception error) { android.util.Log.e("QSockRtc", "Signal", error); }
    }
    private void error(String detail) {
        android.util.Log.w("QSockRtc", detail);
        emit("", "error", new JSONObject());
    }

    public void addPeer(String id, boolean offer) {
        if (closed || peers.containsKey(id)) return;
        Peer peer = new Peer(id, offer);
        peer.pc = factory.createPeerConnection(config, peer);
        if (peer.pc == null) {
            throw new IllegalStateException("Cannot create peer connection");
        }
        peers.put(id, peer);
        if (offer) {
            peer.slots = new ArrayList<>();
            for (MediaStreamTrack.MediaType kind : SLOTS) peer.slots.add(peer.pc.addTransceiver(kind));
            attach(peer);
            peer.offer(false);
        }
    }
    public void signal(String id, String type, String payload) throws Exception {
        Peer peer = peers.get(id);
        if (closed || peer == null) return;
        JSONObject data = new JSONObject(payload);
        if ("candidate".equals(type)) {
            if (data.optString("candidate").isEmpty()) return;
            IceCandidate candidate = new IceCandidate(data.isNull("sdpMid") ? null : data.optString("sdpMid", null),
                data.optInt("sdpMLineIndex", 0), data.getString("candidate"));
            if (!peer.remoteSet || peer.applying) peer.candidates.add(candidate);
            else peer.pc.addIceCandidate(candidate);
        } else if ("media".equals(type)) {
            peer.videos.camera.allow(data.getBoolean("camera"));
            peer.videos.screen.allow(data.getBoolean("screen"));
        } else if ("description".equals(type)) {
            peer.descriptions.add(new SessionDescription(SessionDescription.Type.fromCanonicalForm(data.getString("type")),
                data.getString("sdp")));
            peer.applyNext();
        }
    }
    public void removePeer(String id) {
        Peer peer = peers.remove(id);
        if (peer == null) return;
        peer.cancelIceRetry();
        peer.videos.close();
        peer.pc.dispose();
    }
    private void attach(Peer peer) {
        List<RtpTransceiver> slots = peer.mediaSlots();
        MediaStreamTrack[] tracks = { mic, camera == null ? null : camera.track,
            screen == null ? null : screen.track, null };
        for (int i = 0; i < Math.min(slots.size(), tracks.length); i++) {
            RtpTransceiver slot = slots.get(i);
            if (!slot.isStopped()) {
                slot.setDirection(RtpTransceiver.RtpTransceiverDirection.SEND_RECV);
                if (!slot.getSender().setTrack(tracks[i], false)) error("replaceTrack slot " + i);
            }
        }
        if (screen != null) tuneScreenSender(peer);
    }
    private void attachAll() {
        for (Peer peer : peers.values()) attach(peer);
    }
    public void noiseSuppression(boolean enabled) {
        if (noiseSuppression == enabled) return;
        noiseSuppression = enabled;
        if (mic != null) {
            microphone(false);
            microphone(true);
        }
    }

    public void microphone(boolean enabled) {
        if (enabled == (mic != null)) return;
        if (enabled) {
            MediaConstraints constraints = new MediaConstraints();
            constraints.optional.add(new MediaConstraints.KeyValuePair("googNoiseSuppression", Boolean.toString(noiseSuppression)));
            micSource = factory.createAudioSource(constraints);
            mic = factory.createAudioTrack("qsock-mic", micSource);
            attachAll();
        } else {
            AudioTrack previous = mic;
            mic = null;
            localSpokeAt = 0;
            attachAll();
            previous.dispose();
            micSource.dispose();
            micSource = null;
        }
    }
    public void camera(boolean enabled) throws Exception {
        if (enabled && camera == null) {
            CameraEnumerator enumerator = new Camera2Enumerator(context);
            VideoCapturer capturer = selectCamera(enumerator);
            if (capturer == null) capturer = selectCamera(new Camera1Enumerator(true));
            if (capturer == null) throw new IllegalStateException("Camera unavailable");
            camera = new Capture(capturer, false, 640, 480, 24);
            local.camera.attach(camera.track);
        } else if (!enabled && camera != null) {
            Capture previous = camera;
            camera = null;
            local.camera.attach(null);
            attachAll();
            previous.close();
            return;
        }
        attachAll();
    }
    private static VideoCapturer selectCamera(CameraEnumerator enumerator) {
        for (String id : enumerator.getDeviceNames()) {
            if (!enumerator.isFrontFacing(id)) continue;
            VideoCapturer result = enumerator.createCapturer(id, null);
            if (result != null) return result;
        }
        for (String id : enumerator.getDeviceNames()) {
            VideoCapturer result = enumerator.createCapturer(id, null);
            if (result != null) return result;
        }
        return null;
    }
    public void startScreen(Intent permission, int width, int height, int fps) throws Exception {
        stopScreen();
        screenFps = fps;
        capturedWidth = width;
        capturedHeight = height;
        capturedSizeKnown = false;
        screenMaxSide = Math.max(width, height);
        screenBitrate = screenBitrate(screenMaxSide, fps);
        int generation = screenGeneration;
        ScreenCapturerAndroid capturer = new ScreenCapturerAndroid(permission, new MediaProjection.Callback() {
            @Override public void onStop() {
                ui.post(() -> {
                    if (closed || screen == null || screenGeneration != generation) return;
                    stopScreen();
                    emit("", "screen-ended", new JSONObject());
                });
            }
            @Override public void onCapturedContentResize(int captureWidth, int captureHeight) {
                ui.post(() -> {
                    if (closed || screen == null || screenGeneration != generation ||
                        captureWidth <= 0 || captureHeight <= 0) return;
                    capturedSizeKnown = true;
                    capturedWidth = captureWidth;
                    capturedHeight = captureHeight;
                    resizeScreen();
                });
            }
        });
        screen = new Capture(capturer, true, width, height, fps);
        local.screen.attach(screen.track);
        attachAll();
    }
    public void resizeScreen(int width, int height, int maxSide, int fps) {
        if (screen == null) return;
        if (!capturedSizeKnown) {
            capturedWidth = width;
            capturedHeight = height;
        }
        screenMaxSide = maxSide;
        screenFps = fps;
        screenBitrate = screenBitrate(maxSide, fps);
        resizeScreen();
        attachAll();
    }

    private void resizeScreen() {
        double scale = Math.min(1.0, (double) screenMaxSide / Math.max(capturedWidth, capturedHeight));
        screen.capturer.changeCaptureFormat(Math.max(2, (int) (capturedWidth * scale) & ~1),
            Math.max(2, (int) (capturedHeight * scale) & ~1), screenFps);
    }

    public void stopScreen() {
        screenGeneration++;
        if (screen == null) return;
        Capture previous = screen;
        screen = null;
        local.screen.attach(null);
        attachAll();
        previous.close();
    }

    private static int screenBitrate(int side, int fps) {
        int baseline = side >= 1000 ? 2_500_000 : side >= 700 ? 1_300_000 : 650_000;
        return (int) Math.round(baseline * Math.sqrt(fps / 30.0));
    }

    private void tuneScreenSender(Peer peer) {
        List<RtpTransceiver> media = peer.mediaSlots();
        if (media.size() <= 2) return;
        RtpSender sender = media.get(2).getSender();
        RtpParameters parameters = sender.getParameters();
        for (RtpParameters.Encoding encoding : parameters.encodings) {
            encoding.maxBitrateBps = screenBitrate;
            encoding.maxFramerate = screenFps;
        }
        if (!parameters.encodings.isEmpty()) sender.setParameters(parameters);
    }
    public void close() {
        if (closed) return;
        closed = true;
        for (String id : new ArrayList<>(peers.keySet())) removePeer(id);
        local.close();
        if (camera != null) camera.close();
        if (screen != null) screen.close();
        if (mic != null) mic.dispose();
        if (micSource != null) micSource.dispose();
        factory.dispose();
        egl.release();
        audio.release();
        outgoing.clear();
    }

    public void resetPeers() {
        for (String id : new ArrayList<>(peers.keySet())) removePeer(id);
        outgoing.clear();
    }
    private final class Capture {
        final VideoCapturer capturer;
        final SurfaceTextureHelper helper;
        final VideoSource source;
        final VideoTrack track;
        Capture(VideoCapturer capturer, boolean shared, int w, int h, int fps) throws Exception {
            this.capturer = capturer;
            helper = SurfaceTextureHelper.create(shared ? "QSockScreen" : "QSockCamera", egl.getEglBaseContext());
            source = factory.createVideoSource(shared);
            track = factory.createVideoTrack(shared ? "qsock-screen" : "qsock-camera", source);
            try {
                capturer.initialize(helper, context, source.getCapturerObserver());
                capturer.startCapture(w, h, fps);
            } catch (Exception error) { close(); throw error; }
        }
        void close() {
            try { capturer.stopCapture(); }
            catch (InterruptedException error) { Thread.currentThread().interrupt(); }
            catch (RuntimeException error) { android.util.Log.w("QSockRtc", "stop capture", error); }
            capturer.dispose();
            track.dispose();
            source.dispose();
            helper.dispose();
        }
    }
    private static final class Videos {
        final Video camera = new Video(640);
        final Video screen = new Video(1280);
        void close() {
            screen.attach(null);
            camera.attach(null);
        }
    }
    private static final class Video {
        private final int maxDimension;
        private VideoTrack track;
        private VideoSink sink;
        private boolean allowed = true;
        private boolean showing;
        private long lastFrame;
        private long generation;
        private byte[] nextFrame;

        Video(int maxDimension) { this.maxDimension = maxDimension; }

        void attach(VideoTrack next) {
            if (track == next) return;
            if (track != null) track.removeSink(sink);
            track = next;
            synchronized (this) { clear(); }
            if (next != null) {
                sink = this::onFrame;
                next.addSink(sink);
            } else sink = null;
        }

        synchronized void allow(boolean value) {
            if (allowed == value) return;
            allowed = value;
            if (!value) clear();
        }

        private void clear() {
            generation++;
            nextFrame = showing || (nextFrame != null && nextFrame.length == 0) ? new byte[0] : null;
            showing = false;
            lastFrame = 0;
        }

        synchronized byte[] take() {
            if (showing && System.nanoTime() - lastFrame > 2_500_000_000L) clear();
            byte[] result = nextFrame;
            nextFrame = null;
            return result;
        }

        private void onFrame(VideoFrame frame) {
            long now = System.nanoTime();
            long current;
            synchronized (this) {
                if (!allowed || (lastFrame != 0 && now - lastFrame < 65_000_000L)) return;
                lastFrame = now;
                current = generation;
            }
            byte[] pixels = pixels(frame, maxDimension);
            synchronized (this) {
                if (pixels != null && current == generation && allowed) {
                    nextFrame = pixels;
                    showing = true;
                }
            }
        }
    }

    // The bridge returns four little-endian dimension bytes followed by opaque BGRA pixels.
    private static byte[] pixels(VideoFrame frame, int maxDimension) {
        VideoFrame.I420Buffer buffer = frame.getBuffer().toI420();
        if (buffer == null) return null;
        try {
            int width = buffer.getWidth(), height = buffer.getHeight();
            int step = Math.max(1, (Math.max(width, height) + maxDimension - 1) / maxDimension);
            int w = (width + step - 1) / step, h = (height + step - 1) / step;
            int rotation = frame.getRotation();
            int outW = rotation % 180 == 0 ? w : h, outH = rotation % 180 == 0 ? h : w;
            byte[] output = new byte[4 + outW * outH * 4];
            output[0] = (byte) outW;
            output[1] = (byte) (outW >> 8);
            output[2] = (byte) outH;
            output[3] = (byte) (outH >> 8);
            ByteBuffer luma = buffer.getDataY(), blue = buffer.getDataU(), red = buffer.getDataV();
            int strideY = buffer.getStrideY(), strideU = buffer.getStrideU(), strideV = buffer.getStrideV();
            for (int y = 0; y < h; y++) {
                int sourceY = y * step;
                for (int x = 0; x < w; x++) {
                    int sourceX = x * step;
                    int base = 298 * Math.max(0, (luma.get(sourceY * strideY + sourceX) & 255) - 16);
                    int u = (blue.get(sourceY / 2 * strideU + sourceX / 2) & 255) - 128;
                    int v = (red.get(sourceY / 2 * strideV + sourceX / 2) & 255) - 128;
                    int pixel;
                    switch (rotation) {
                        case 90: pixel = x * outW + (h - 1 - y); break;
                        case 180: pixel = (h - 1 - y) * outW + (w - 1 - x); break;
                        case 270: pixel = (w - 1 - x) * outW + y; break;
                        default: pixel = y * outW + x;
                    }
                    int i = 4 + pixel * 4;
                    output[i] = channel(base + 516 * u);
                    output[i + 1] = channel(base - 100 * u - 208 * v);
                    output[i + 2] = channel(base + 409 * v);
                    output[i + 3] = (byte) 255;
                }
            }
            return output;
        } finally {
            buffer.release();
        }
    }

    private static byte channel(int value) { return (byte) Math.max(0, Math.min(255, (value + 128) >> 8)); }
    private class Sdp implements SdpObserver {
        public void onCreateSuccess(SessionDescription description) {}
        public void onSetSuccess() {}
        public void onCreateFailure(String reason) { ui.post(() -> error(reason)); }
        public void onSetFailure(String reason) { ui.post(() -> error(reason)); }
    }
    private final class Peer implements PeerConnection.Observer {
        final String id;
        final Videos videos = new Videos();
        final boolean initiator;
        final ArrayDeque<IceCandidate> candidates = new ArrayDeque<>();
        final ArrayDeque<SessionDescription> descriptions = new ArrayDeque<>();
        PeerConnection pc;
        List<RtpTransceiver> slots;
        boolean remoteSet, applying, restarted;
        Runnable iceRetry;
        double voiceVolume = 1, screenVolume = 1;
        long lastSample;
        volatile long lastSpokeAt;
        Peer(String id, boolean initiator) { this.id = id; this.initiator = initiator; }
        boolean active() { return !closed && peers.get(id) == this; }
        List<RtpTransceiver> mediaSlots() {
            if (slots == null) slots = pc.getTransceivers();
            return slots;
        }
        void applyVolume() {
            List<RtpTransceiver> media = mediaSlots();
            if (media.size() > 0) setVolume(media.get(0), voiceVolume);
            if (media.size() > 3) setVolume(media.get(3), screenVolume);
        }
        void setVolume(RtpTransceiver slot, double volume) {
            if (slot.getReceiver().track() instanceof AudioTrack)
                ((AudioTrack) slot.getReceiver().track()).setVolume(volume);
        }
        void sampleSpeaking() {
            long now = System.nanoTime();
            if (!remoteSet || now - lastSample < 350_000_000L) return;
            lastSample = now;
            List<RtpTransceiver> media = mediaSlots();
            if (media.isEmpty()) return;
            pc.getStats(media.get(0).getReceiver(), report -> {
                for (RTCStats stats : report.getStatsMap().values()) {
                    if ("inbound-rtp".equals(stats.getType()) &&
                        stats.getMembers().get("audioLevel") instanceof Number &&
                        ((Number) stats.getMembers().get("audioLevel")).doubleValue() > 0.02) {
                        lastSpokeAt = System.nanoTime();
                        break;
                    }
                }
            });
        }
        void offer(boolean restart) {
            if (!active()) return;
            MediaConstraints constraints = new MediaConstraints();
            if (restart) constraints.mandatory.add(new MediaConstraints.KeyValuePair("IceRestart", "true"));
            pc.createOffer(new Sdp() {
                @Override public void onCreateSuccess(SessionDescription sdp) { ui.post(() -> sendLocal(sdp)); }
            }, constraints);
        }
        void sendLocal(SessionDescription sdp) {
            if (!active()) return;
            pc.setLocalDescription(new Sdp() {
                @Override public void onSetSuccess() {
                    ui.post(() -> {
                        if (!active()) return;
                        try { emit(id, "description", new JSONObject().put("type", sdp.type.canonicalForm())
                            .put("sdp", sdp.description)); }
                        catch (Exception error) { error(error.toString()); }
                    });
                }
            }, sdp);
        }
        void applyNext() {
            if (applying || !active() || descriptions.isEmpty()) return;
            SessionDescription sdp = descriptions.removeFirst();
            applying = true;
            pc.setRemoteDescription(new Sdp() {
                @Override public void onSetSuccess() {
                    ui.post(() -> {
                        if (!active()) return;
                        remoteSet = true;
                        attachIncomingVideo();
                        applyVolume();
                        applying = false;
                        while (!candidates.isEmpty()) pc.addIceCandidate(candidates.removeFirst());
                        if (sdp.type == SessionDescription.Type.OFFER) {
                            attach(Peer.this);
                            pc.createAnswer(new Sdp() {
                                @Override public void onCreateSuccess(SessionDescription answer) {
                                    ui.post(() -> sendLocal(answer));
                                }
                            }, new MediaConstraints());
                        }
                        applyNext();
                    });
                }
                @Override public void onSetFailure(String reason) {
                    ui.post(() -> { if (active()) { applying = false; error(reason); applyNext(); } });
                }
            }, sdp);
        }
        @Override public void onIceCandidate(IceCandidate candidate) {
            ui.post(() -> {
                if (!active()) return;
                try { emit(id, "candidate", new JSONObject().put("sdpMid", candidate.sdpMid)
                    .put("sdpMLineIndex", candidate.sdpMLineIndex).put("candidate", candidate.sdp)); }
                catch (Exception error) { error(error.toString()); }
            });
        }
        private void attachIncomingVideo() {
            List<RtpTransceiver> media = mediaSlots();
            if (media.size() > 1 && media.get(1).getReceiver().track() instanceof VideoTrack)
                videos.camera.attach((VideoTrack) media.get(1).getReceiver().track());
            if (media.size() > 2 && media.get(2).getReceiver().track() instanceof VideoTrack)
                videos.screen.attach((VideoTrack) media.get(2).getReceiver().track());
        }
        void cancelIceRetry() {
            if (iceRetry == null) return;
            ui.removeCallbacks(iceRetry);
            iceRetry = null;
        }
        @Override public void onIceConnectionChange(PeerConnection.IceConnectionState state) {
            ui.post(() -> {
                if (!active()) return;
                cancelIceRetry();
                if (state == PeerConnection.IceConnectionState.CONNECTED || state == PeerConnection.IceConnectionState.COMPLETED)
                    restarted = false;
                if (state != PeerConnection.IceConnectionState.DISCONNECTED && state != PeerConnection.IceConnectionState.FAILED)
                    return;
                iceRetry = () -> {
                    iceRetry = null;
                    if (!active()) return;
                    PeerConnection.IceConnectionState current = pc.iceConnectionState();
                    if (current != PeerConnection.IceConnectionState.DISCONNECTED && current != PeerConnection.IceConnectionState.FAILED)
                        return;
                    if (initiator && !restarted) {
                        restarted = true;
                        offer(true);
                    } else if (current == PeerConnection.IceConnectionState.FAILED) {
                        error("ICE failed for " + id);
                    }
                };
                ui.postDelayed(iceRetry, state == PeerConnection.IceConnectionState.FAILED ? 0 : 2500);
            });
        }
        @Override public void onSignalingChange(PeerConnection.SignalingState state) {}
        @Override public void onIceConnectionReceivingChange(boolean receiving) {}
        @Override public void onIceGatheringChange(PeerConnection.IceGatheringState state) {}
        @Override public void onIceCandidatesRemoved(IceCandidate[] candidates) {}
        @Override public void onAddStream(MediaStream stream) {}
        @Override public void onRemoveStream(MediaStream stream) {}
        @Override public void onDataChannel(DataChannel channel) {}
        @Override public void onRenegotiationNeeded() {}
    }
}
