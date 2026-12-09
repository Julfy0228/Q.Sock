package org.qsock.rtc;

import android.content.Context;
import android.content.Intent;

/** Small Java-only surface for .NET Android bindings; media stays in the native SDK. */
public final class SfuRtc {
    private final LiveKitRtc rtc;

    public SfuRtc(Context context) { rtc = new LiveKitRtc(context); }
    public void join(String url, String token) { rtc.join(url, token); }
    public void microphone(boolean enabled) { rtc.microphone(enabled); }
    public void camera(boolean enabled) { rtc.camera(enabled); }
    public void noiseSuppression(boolean enabled) { rtc.noiseSuppression(enabled); }
    public void startScreen(Intent permission, int width, int height, int fps) { rtc.startScreen(permission, width, height, fps); }
    public void stopScreen() { rtc.stopScreen(); }
    public void audioVolume(String identity, double voice, double screen) { rtc.audioVolume(identity, voice, screen); }
    public boolean speaking(String identity) { return rtc.speaking(identity); }
    public boolean localSpeaking() { return rtc.localSpeaking(); }
    public byte[] takeFrame(String identity, boolean screen) { return rtc.takeFrame(identity, screen); }
    public String poll() { return rtc.poll(); }
    public void close() { rtc.close(); }
}
