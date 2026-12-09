package org.qsock.rtc;

import android.content.Context;
import android.content.Intent;

/** Narrow .NET binding facade for the legacy peer-to-peer engine. */
public final class RtcPeer {
    private final NativeRtc rtc;

    public RtcPeer(Context context, String iceJson) throws Exception { rtc = new NativeRtc(context, iceJson); }
    public byte[] takeFrame(String id, boolean screen) { return rtc.takeFrame(id, screen); }
    public void audioVolume(String id, double microphone, double screen) { rtc.audioVolume(id, microphone, screen); }
    public boolean speaking(String id) { return rtc.speaking(id); }
    public boolean localSpeaking() { return rtc.localSpeaking(); }
    public String poll() { return rtc.poll(); }
    public void addPeer(String id, boolean offer) { rtc.addPeer(id, offer); }
    public void signal(String id, String type, String payload) throws Exception { rtc.signal(id, type, payload); }
    public void removePeer(String id) { rtc.removePeer(id); }
    public void noiseSuppression(boolean enabled) { rtc.noiseSuppression(enabled); }
    public void microphone(boolean enabled) { rtc.microphone(enabled); }
    public void camera(boolean enabled) throws Exception { rtc.camera(enabled); }
    public void startScreen(Intent permission, int width, int height, int fps) throws Exception { rtc.startScreen(permission, width, height, fps); }
    public void resizeScreen(int width, int height, int maxSide, int fps) { rtc.resizeScreen(width, height, maxSide, fps); }
    public void stopScreen() { rtc.stopScreen(); }
    public void close() { rtc.close(); }
    public void resetPeers() { rtc.resetPeers(); }
}
