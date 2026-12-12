export const waveformSize = 64;

export function waveformPeaks(channels, segments = waveformSize) {
    const length = channels[0]?.length ?? 0;
    if (!length || !segments) return Array(Math.max(0, segments)).fill(.12);
    const peaks = Array.from({length:segments}, (_, index) => {
        const start = Math.floor(length * index / segments);
        const end = Math.min(length, Math.max(start+1, Math.floor(length * (index+1) / segments)));
        // Bound decoding work for long recordings while preserving the waveform envelope.
        const stride = Math.max(1, Math.floor((end-start)/2048));
        let sum = 0, count = 0;
        for (const channel of channels)
            for (let i=start;i<end;i+=stride) { sum += channel[i] ** 2; count++; }
        return Math.sqrt(sum / Math.max(1,count));
    });
    const maximum = Math.max(.03,...peaks);
    return peaks.map(value=>Math.max(.10,Math.min(1,Math.sqrt(value/maximum))));
}

export function compressWaveform(peaks, count) {
    if (!peaks.length || count <= 0) return [];
    return Array.from({length:count},(_,i)=>{
        const start=Math.floor(i*peaks.length/count);
        const end=Math.max(start+1,Math.floor((i+1)*peaks.length/count));
        return Math.max(...peaks.slice(start,end));
    });
}
export function audioTime(value) {
    const seconds = Number.isFinite(value) ? Math.max(0,Math.floor(value)) : 0;
    return Math.floor(seconds/60)+":"+String(seconds%60).padStart(2,"0");
}
