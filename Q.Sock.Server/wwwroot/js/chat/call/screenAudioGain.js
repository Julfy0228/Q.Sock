export function createScreenAudioGain(volume) {
    let input, gain;

    return {
        name: "qsock-screen-audio-gain",
        processedTrack: undefined,

        async init({ track, audioContext }) {
            input = audioContext.createMediaStreamSource(new MediaStream([track]));
            gain = audioContext.createGain();
            const output = audioContext.createMediaStreamDestination();
            this.processedTrack = output.stream.getAudioTracks()[0];
            gain.gain.value = volume / 100;
            input.connect(gain);
            gain.connect(output);
        },

        async restart(options) {
            await this.destroy();
            await this.init(options);
        },

        async destroy() {
            input?.disconnect();
            gain?.disconnect();
            this.processedTrack?.stop();
            input = gain = this.processedTrack = undefined;
        },

        setVolume(value) {
            volume = value;
            if (gain) gain.gain.setTargetAtTime(value / 100, gain.context.currentTime, 0.015);
        }
    };
}
