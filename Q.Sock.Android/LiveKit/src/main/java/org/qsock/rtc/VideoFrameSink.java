package org.qsock.rtc;
import java.nio.ByteBuffer;
import livekit.org.webrtc.VideoFrame;
import livekit.org.webrtc.VideoSink;
import io.livekit.android.room.track.VideoTrack;
final class VideoFrameSink {
        private final int maxDimension;
        private VideoTrack track;
        private VideoSink sink;
        private boolean allowed = true;
        private boolean showing;
        private long lastFrame;
        private long generation;
        private byte[] nextFrame;

        VideoFrameSink(int maxDimension) { this.maxDimension = maxDimension; }

        void attach(VideoTrack next) {
            if (track == next) return;
            if (track != null) track.removeRenderer(sink);
            track = next;
            synchronized (this) { clear(); }
            if (next != null) {
                sink = this::onFrame;
                next.addRenderer(sink);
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

}