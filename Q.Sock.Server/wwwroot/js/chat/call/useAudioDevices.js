const preferenceKey = "qsock.call.audio";
export const microphoneOptions = [
    ["echoCancellation", "Подавление эха"],
    ["noiseSuppression", "Шумоподавление"],
    ["autoGainControl", "Автоматическая громкость микрофона"]
];
const defaults = { micWanted: true, deaf: false, audioinput: "default", audiooutput: "default" };

export function useAudioDevices(error, currentRoom) {
    let saved;
    try { saved = JSON.parse(localStorage.getItem(preferenceKey)); } catch {}
    const audioSettings = Vue.reactive({ ...defaults,
        micWanted: saved?.micWanted !== false, deaf: saved?.deaf === true,
        audioinput: saved?.audioinput || defaults.audioinput,
        audiooutput: saved?.audiooutput || defaults.audiooutput,
        screenAudio: saved?.screenAudio !== false,
        screenAudioVolume: Number.isFinite(saved?.screenAudioVolume)
            ? Math.max(0, Math.min(100, saved.screenAudioVolume)) : 100,
        ...Object.fromEntries(microphoneOptions.map(([key]) => [key, saved?.[key] !== false]))
    });
    const devices = Vue.reactive({ audioinput: [], audiooutput: [] });
    const canChooseOutput = typeof HTMLMediaElement.prototype.setSinkId === "function";

    function saveAudioSettings() {
        try { localStorage.setItem(preferenceKey, JSON.stringify(audioSettings)); } catch {}
    }

    async function discoverDevices(requestMicrophone = false) {
        try {
            const media = navigator.mediaDevices;
            const input = media ? await media.enumerateDevices() : [];
            if (requestMicrophone && media && !input.some(item => item.kind === "audioinput" && item.label)) {
                const access = await media.getUserMedia({ audio: true });
                access.getTracks().forEach(track => track.stop());
                return await discoverDevices();
            }
            for (const kind of Object.keys(devices))
                devices[kind] = input.filter(item => item.kind === kind && !["", "default"].includes(item.deviceId));
        } catch (failure) { error.value = failure.message; }
    }

    async function chooseDevice(kind, id, updateRoom = true) {
        if (kind === "audiooutput" && !canChooseOutput) return false;
        const client = currentRoom();
        try {
            if (updateRoom && client && !(await client.switchActiveDevice(kind, id)))
                throw new Error("Не удалось переключить устройство.");
            audioSettings[kind] = id;
            saveAudioSettings();
            return true;
        } catch (failure) {
            error.value = failure.message;
            return false;
        }
    }

    const refresh = () => { void discoverDevices(); };
    Vue.onMounted(() => navigator.mediaDevices?.addEventListener("devicechange", refresh));
    Vue.onUnmounted(() => navigator.mediaDevices?.removeEventListener("devicechange", refresh));

    const processingOptions = microphoneOptions.filter(([key]) =>
        navigator.mediaDevices?.getSupportedConstraints?.()[key]);

    function microphoneConstraints() {
        return Object.fromEntries(processingOptions.map(([key]) => [key, audioSettings[key]]));
    }

    return { audioSettings, saveAudioSettings, devices, canChooseOutput, discoverDevices, chooseDevice,
        processingOptions, microphoneConstraints };
}
