// Encode an already decoded recording to PCM for the native audio element.
export function pcmWave(audio) {
    const channels = audio.numberOfChannels;
    const frames = audio.length;
    const dataBytes = frames * channels * 2;
    const buffer = new ArrayBuffer(44 + dataBytes);
    const view = new DataView(buffer);
    function label(offset, text) {
        for (let i = 0; i < text.length; i++) view.setUint8(offset + i, text.charCodeAt(i));
    }
    label(0, "RIFF"); view.setUint32(4, 36 + dataBytes, true); label(8, "WAVE");
    label(12, "fmt "); view.setUint32(16, 16, true); view.setUint16(20, 1, true);
    view.setUint16(22, channels, true); view.setUint32(24, audio.sampleRate, true);
    view.setUint32(28, audio.sampleRate * channels * 2, true);
    view.setUint16(32, channels * 2, true); view.setUint16(34, 16, true);
    label(36, "data"); view.setUint32(40, dataBytes, true);
    const samples = Array.from({ length: channels }, (_, channel) => audio.getChannelData(channel));
    let offset = 44;
    for (let frame = 0; frame < frames; frame++) {
        for (const channel of samples) {
            const sample = Math.max(-1, Math.min(1, channel[frame]));
            view.setInt16(offset, sample < 0 ? sample * 32768 : sample * 32767, true);
            offset += 2;
        }
    }
    return new Blob([buffer], { type: "audio/wav" });
}
