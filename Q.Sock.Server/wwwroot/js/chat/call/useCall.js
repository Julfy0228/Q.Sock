import { participantUserId } from "./call-state.js";
import { api, loadScript } from "../chat-api.js";
import { useAudioDevices } from "./useAudioDevices.js";
import { createScreenAudioGain } from "./screenAudioGain.js";

export const shareQualities = [480, 720, 1080];
export const shareFrameRates = [15, 30, 60];

const connectionLabels = {
    connecting: "Подключение…",
    reconnecting: "Переподключение…",
    connected: "Подключено",
    disconnected: "Связь прервана"
};
const connectionBars = { excellent: 3, good: 2, poor: 1, lost: 0 };
const shareResolution = (height, frameRate) => ({
    width: Math.round(Number(height) * 16 / 9), height: Number(height), frameRate: Number(frameRate)
});
const userId = person => participantUserId(person.identity) ?? person.identity;
const isMicrophonePermissionError = error => ["NotAllowedError", "PermissionDeniedError", "SecurityError"].includes(error?.name);

function restrictionsOf(person, sdk) {
    const permissions = person.permissions;
    const sources = permissions?.canPublishSources;
    const microphone = sdk.Track.sourceToProto(sdk.Track.Source.Microphone);
    return {
        soundLocked: permissions?.canSubscribe === false,
        microphoneLocked: permissions?.canPublish === false || Boolean(sources?.length && !sources.includes(microphone))
    };
}

function trackOf(person, source) {
    const publication = person.getTrackPublication(source);
    if (!publication || publication.isMuted || publication.track?.mediaStreamTrack.readyState === "ended") return null;
    return publication.track;
}

export function useCall(error, onParticipantLeft) {
    const active = Vue.shallowRef(null);
    const callChat = Vue.shallowRef(null);
    const people = Vue.ref([]);
    const minimized = Vue.ref(false);
    const camera = Vue.ref(false);
    const screen = Vue.ref(false);
    const connecting = Vue.ref(false);
    const answeredAt = Vue.ref(null);
    const phase = Vue.ref(null);
    const ping = Vue.ref(null);
    const bars = Vue.ref(0);
    const status = Vue.computed(() => connectionLabels[phase.value] || "");
    let room, sdk, attemptedCall, pingTimer;
    const audio = new Map(), busy = Vue.reactive(new Set());
    const preferences = useAudioDevices(error, () => active.value ? room : null);
    const { audioSettings, saveAudioSettings } = preferences;
    const microphoneLocked = Vue.ref(false);
    const microphoneBlocked = Vue.ref(false);
    const soundLocked = Vue.ref(false);
    const deaf = Vue.computed(() => soundLocked.value || audioSettings.deaf);
    const publishedMicrophone = Vue.ref(false);
    const mic = Vue.computed(() => !deaf.value && !microphoneLocked.value &&
        (active.value ? publishedMicrophone.value : audioSettings.micWanted));
    const qualityKey = "qsock.share.quality", frameRateKey = "qsock.share.frameRate";
    const savedShareOption = (key, options, fallback) => {
        let value;
        try { value = localStorage.getItem(key); } catch {}
        return options.includes(Number(value)) ? value : fallback;
    };
    const quality = Vue.ref(savedShareOption(qualityKey, shareQualities, "1080"));
    const frameRate = Vue.ref(savedShareOption(frameRateKey, shareFrameRates, "30"));
    let presetUpdates = Promise.resolve();

    function setShareOption(option, value) {
        const changeQuality = option === "quality";
        const options = changeQuality ? shareQualities : shareFrameRates;
        if (!options.includes(Number(value))) return;
        presetUpdates = presetUpdates.then(async () => {
            const resolution = shareResolution(changeQuality ? value : quality.value, changeQuality ? frameRate.value : value);
            const track = room?.localParticipant.getTrackPublication(sdk.Track.Source.ScreenShare)?.track;
            if (track) {
                await track.mediaStreamTrack.applyConstraints(resolution);
                const sender = track.sender;
                const parameters = sender?.getParameters();
                if (!changeQuality && parameters?.encodings.length) {
                    for (const layer of parameters.encodings) {
                        if ((layer.scaleResolutionDownBy ?? 1) === 1) layer.maxFramerate = resolution.frameRate;
                    }
                    await sender.setParameters(parameters);
                }
            }
            const preference = changeQuality ? quality : frameRate;
            preference.value = String(value);
            try { localStorage.setItem(changeQuality ? qualityKey : frameRateKey, preference.value); } catch {}
        }).catch(failure => { error.value = failure.message; });
        return presetUpdates;
    }

    let volumes = {};
    try { volumes = JSON.parse(localStorage.getItem("qsock.call.volumes") || "{}") ?? {}; } catch {}
    const volume = (id, kind) => volumes[id]?.[kind] ?? 100;

    function sync() {
        if (!room) return;
        const { Source } = sdk.Track;
        const self = room.localParticipant;
        ({ microphoneLocked: microphoneLocked.value, soundLocked: soundLocked.value } = restrictionsOf(self, sdk));
        people.value = [self, ...room.remoteParticipants.values()].map(person => {
            const restrictions = restrictionsOf(person, sdk);
            return {
                id: person.identity, userId: userId(person), name: person.name || person.identity,
                local: person === self, speaking: person.isSpeaking, ...restrictions,
                muted: restrictions.microphoneLocked || !person.isMicrophoneEnabled,
                deaf: restrictions.soundLocked || (person === self ? deaf.value : person.attributes?.deaf === "true"),
                camera: Vue.markRaw(trackOf(person, Source.Camera) || {}), screen: Vue.markRaw(trackOf(person, Source.ScreenShare) || {})
            };
        });
        if (active.value?.chat.type === "direct" && room.remoteParticipants.size && answeredAt.value == null) answeredAt.value=Date.now();
        publishedMicrophone.value = self.isMicrophoneEnabled;
        camera.value = self.isCameraEnabled;
        screen.value = self.isScreenShareEnabled;
        for (const person of room.remoteParticipants.values()) {
            person.setVolume(deaf.value ? 0 : volume(userId(person), "voice") / 100, Source.Microphone);
            person.setVolume(deaf.value ? 0 : volume(userId(person), "screen") / 100, Source.ScreenShareAudio);
        }
    }

    function measureConnection() {
        if (phase.value !== "connected" || !room) return;
        // The bundled LiveKit SDK reports milliseconds from its signaling ping/pong cycle.
        const reading = room.engine?.client?.rtt;
        ping.value = Number.isFinite(reading) && reading > 0 ? Math.round(reading) : null;
        bars.value = connectionBars[room.localParticipant.connectionQuality] ?? 3;
    }

    function updateConnection(state) {
        phase.value = state;
        clearInterval(pingTimer);
        if (state === "connected") {
            measureConnection();
            pingTimer = setInterval(measureConnection, 1000);
        } else {
            ping.value = null;
            bars.value = state === "disconnected" ? 0 : 1;
        }
    }

    function resetRoom() {
        room = undefined;
        attemptedCall = null;
        for (const [track, element] of audio) {
            track.detach(element);
            element.remove();
        }
        audio.clear();
        active.value = null;
        answeredAt.value = null;
        people.value = [];
        publishedMicrophone.value = camera.value = screen.value = false;
        microphoneLocked.value = soundLocked.value = false;
        microphoneBlocked.value = false;
        busy.delete("audio");
        busy.delete("camera");
        busy.delete("screen");
    }

    async function leave() {
        const call = active.value?.call ?? attemptedCall;
        const client = room;
        resetRoom();
        callChat.value = null;
        updateConnection(null);
        await client?.disconnect().catch(() => {});
        if (call) await api("calls/" + call.id + "/leave", { method: "POST" }).catch(() => {});
    }

    async function hangup() {
        const current = active.value;
        if (!current || current.chat.type !== "direct") return leave();
        if (busy.has("hangup")) return;
        busy.add("hangup");
        try {
            await api("calls/"+current.call.id+"/end",{method:"POST"});
        } catch(failure) {
            error.value = failure.message;
        } finally {
            if (active.value === current) await leave();
            busy.delete("hangup");
        }
    }

    async function setMicrophone(self, enabled) {
        try {
            await self.setMicrophoneEnabled(enabled, preferences.microphoneConstraints());
        } catch (failure) {
            if (!enabled || audioSettings.audioinput === "default"
                || !["NotFoundError", "OverconstrainedError"].includes(failure.name)) throw failure;
            if (!await preferences.chooseDevice("audioinput", "default")) throw failure;
            await self.setMicrophoneEnabled(true, preferences.microphoneConstraints());
        }
    }

    async function enableMicrophone(client, retry = false) {
        try {
            if (retry && navigator.mediaDevices?.getUserMedia) {
                const stream = await navigator.mediaDevices.getUserMedia({ audio: true });
                for (const track of stream.getTracks()) track.stop();
            }
            if (room !== client || microphoneLocked.value || soundLocked.value) return;
            await setMicrophone(client.localParticipant, true);
            if (room === client) microphoneBlocked.value = false;
        } catch (failure) {
            if (!isMicrophonePermissionError(failure)) throw failure;
            if (room === client) microphoneBlocked.value = true;
        }
    }

    async function applyPreferredDevices() {
        await preferences.discoverDevices();
        for (const kind of ["audioinput", "audiooutput"]) {
            const selected = audioSettings[kind];
            if (selected === "default") continue;
            const available = preferences.devices[kind];
            if (available.length && !available.some(device => device.deviceId === selected)) {
                await preferences.chooseDevice(kind, "default", false);
            } else if (!await preferences.chooseDevice(kind, selected)) {
                await preferences.chooseDevice(kind, "default", false);
            }
        }
    }

    async function enableInitialMedia(client, withCamera) {
        busy.add("audio");
        try {
            await applyPreferredDevices();
            if (room !== client) return;
            if (audioSettings.deaf) void client.localParticipant.setAttributes({ deaf: "true" }).catch(() => {});
            else if (audioSettings.micWanted) await enableMicrophone(client);
        } catch (failure) {
            if (room === client) error.value = "Звонок подключён. " + failure.message;
        } finally {
            if (room === client) { busy.delete("audio"); sync(); }
        }
        if (room !== client || !withCamera || busy.has("camera")) return;
        busy.add("camera");
        try { await client.localParticipant.setCameraEnabled(true); }
        catch (failure) { if (room === client) error.value = "Звонок подключён. " + failure.message; }
        finally { if (room === client) { busy.delete("camera"); sync(); } }
    }

    async function join(chat, existing, withCamera = false, recipients) {
        if (connecting.value) return;
        if (active.value?.chat.id === chat.id) { minimized.value = false; return; }
        connecting.value = true;
        try {
            if (room) await leave();
            callChat.value = chat;
            updateConnection("connecting");
            sdk = await loadScript("livekit-client.umd.min.js", "LivekitClient");
            const call = existing ?? await api("calls", { method: "POST", data: { chatId: chat.id, ...recipients } });
            attemptedCall = call;
            const credentials = await api("calls/" + call.id + "/join", { method: "POST" });
            const client = new sdk.Room({ adaptiveStream: true, dynacast: true, audioCaptureDefaults: preferences.microphoneConstraints() });
            room = client;
            const events = sdk.RoomEvent;
            for (const event of [events.ParticipantConnected, events.ActiveSpeakersChanged,
                events.TrackMuted, events.TrackUnmuted, events.LocalTrackPublished, events.LocalTrackUnpublished,
                events.ParticipantAttributesChanged, events.ParticipantPermissionsChanged, events.TrackPublished, events.TrackUnpublished])
                client.on(event, () => { if (room === client) sync(); });

            client.on(events.ParticipantDisconnected, () => {
                if (room !== client) return;
                sync();
                if (active.value && phase.value === "connected") void onParticipantLeft();
            });
            client.on(events.ConnectionStateChanged, state => { if (room === client) updateConnection(state === "signalReconnecting" ? "reconnecting" : state); });
            client.on(events.ConnectionQualityChanged, measureConnection);
            client.on(events.TrackSubscribed, track => {
                if (room !== client) return;
                if (track.kind === sdk.Track.Kind.Audio) {
                    const element = track.attach();
                    document.body.append(element);
                    audio.set(track, element);
                }
                sync();
            });
            client.on(events.TrackUnsubscribed, track => {
                const element = audio.get(track);
                if (element) {
                    track.detach(element);
                    element.remove();
                    audio.delete(track);
                }
                if (room === client) sync();
            });
            client.on(events.Disconnected, () => {
                if (room !== client) return;
                const disconnectedCall = active.value?.call ?? attemptedCall;
                resetRoom();
                updateConnection("disconnected");
                if (disconnectedCall) void api("calls/" + disconnectedCall.id + "/leave", { method: "POST" }).catch(() => {});
            });

            await client.connect(credentials.url, credentials.token);
            if (room !== client) throw new Error("Связь с медиасервером прервана.");
            active.value = { call, chat, canModerateAudio: credentials.canModerateAudio };
            minimized.value = false;
            sync();
            void enableInitialMedia(client, withCamera);
            void client.startAudio().catch(failure => {
                if (room === client && !deaf.value) error.value = failure.message;
            });
        } catch (failure) {
            const client = room;
            const failedCall = attemptedCall;
            resetRoom();
            updateConnection("disconnected");
            await client?.disconnect().catch(() => {});
            if (failedCall) await api("calls/" + failedCall.id + "/leave", { method: "POST" }).catch(() => {});
            error.value = failure.message;
        } finally { connecting.value = false; }
    }

    async function startScreenShare(self, resolution) {
        const client = room;
        const tracks = await self.createScreenTracks({ audio: audioSettings.screenAudio, resolution });
        const screenAudio = tracks.find(track => track.source === sdk.Track.Source.ScreenShareAudio);
        const gain = screenAudio && createScreenAudioGain(audioSettings.screenAudioVolume);
        try {
            if (room !== client) return;
            if (gain) await screenAudio.setProcessor(gain);
            if (room !== client) return;
            const settings = { screenShareEncoding: {
                ...sdk.ScreenSharePresets.original.encoding, maxFramerate: resolution.frameRate
            } };
            const published = await Promise.allSettled(tracks.map(track => self.publishTrack(track, settings)));
            const failure = published.find(result => result.status === "rejected");
            if (failure) throw failure.reason;
        } catch (failure) {
            await Promise.allSettled(tracks.map(track => self.unpublishTrack(track, true)));
            await gain?.destroy();
            throw failure;
        } finally {
            if (room !== client || tracks.some(track => !self.getTrackPublication(track.source))) {
                for (const track of tracks) track.stop();
            }
        }
    }

    async function toggle(kind) {
        const client = room;
        const self = client?.localParticipant;
        const audioControl = kind === "mic" || kind === "deaf";
        const operation = audioControl ? "audio" : kind;
        if (busy.has(operation) || connecting.value || (!self && !audioControl)
            || kind === "mic" && microphoneLocked.value || audioControl && soundLocked.value) return;
        busy.add(operation);
        try {
            if (audioControl) {
                const previousMic = mic.value;
                const muted = kind === "deaf" ? !deaf.value : false;
                let desiredMic = !previousMic;
                if (kind === "deaf") desiredMic = deaf.value ? audioSettings.micWanted : previousMic;
                if (self && !microphoneLocked.value) {
                    if (muted || !desiredMic) await setMicrophone(self, false);
                    else await enableMicrophone(client, microphoneBlocked.value);
                    if (room !== client) return;
                }
                audioSettings.micWanted = desiredMic;
                audioSettings.deaf = muted;
                saveAudioSettings();
                if (self) void self.setAttributes({ deaf: String(muted) }).catch(() => {});
            } else if (kind === "camera") await self.setCameraEnabled(!camera.value);
            else if (kind === "screen") {
                if (screen.value) await self.setScreenShareEnabled(false);
                else await startScreenShare(self, shareResolution(quality.value, frameRate.value));
            }
        } catch (failure) { if (room === client) error.value = failure.message; }
        finally { if (room === client) { busy.delete(operation); sync(); } }
    }

    async function setMicrophoneProcessing(key, enabled) {
        if (!preferences.processingOptions.some(([option]) => option === key) || busy.has("audio")) return;
        busy.add("audio");
        try {
            const track = room?.localParticipant.getTrackPublication(sdk.Track.Source.Microphone)?.track;
            if (track) {
                const source = track.mediaStreamTrack;
                await source.applyConstraints({ ...source.getConstraints(), [key]: enabled });
            }
            if (room) Object.assign(room.options.audioCaptureDefaults, { [key]: enabled });
            audioSettings[key] = enabled;
            saveAudioSettings();
        } catch (failure) { error.value = failure.message; }
        finally { busy.delete("audio"); }
    }

    async function setScreenAudio(enabled) {
        if (busy.has("screen")) return;
        busy.add("screen");
        try {
            const track = room?.localParticipant.getTrackPublication(sdk.Track.Source.ScreenShareAudio)?.track;
            if (track) await (enabled ? track.unmute() : track.mute());
            audioSettings.screenAudio = enabled;
            saveAudioSettings();
        } catch (failure) { error.value = failure.message; }
        finally { busy.delete("screen"); }
    }

    function setScreenAudioVolume(value) {
        if (!Number.isFinite(value) || busy.has("screen")) return;
        const volume = Math.max(0, Math.min(100, value));
        audioSettings.screenAudioVolume = volume;
        const track = room?.localParticipant.getTrackPublication(sdk.Track.Source.ScreenShareAudio)?.track;
        track?.getProcessor()?.setVolume(volume);
        saveAudioSettings();
    }

    async function moderateAudio(id, action) {
        const current = active.value;
        const key = "moderate:" + id;
        if (!current?.canModerateAudio || busy.has(key)) return;
        busy.add(key);
        try {
            await api(`calls/${current.call.id}/members/${id}/${action}`, { method: "POST" });
        } catch (failure) { error.value = failure.message; }
        finally { busy.delete(key); }
    }

    function setVolume(id, kind, value) {
        (volumes[id] ??= {})[kind] = value;
        try { localStorage.setItem("qsock.call.volumes", JSON.stringify(volumes)); } catch {}
        sync();
    }

    Vue.onUnmounted(() => clearInterval(pingTimer));
    return {
        ...preferences, active, callChat, answeredAt, phase, status, ping, bars, people, minimized,
        deaf, mic, microphoneLocked, microphoneBlocked, soundLocked, camera, screen, busy, quality, frameRate,
        setShareOption, setMicrophoneProcessing, setScreenAudio, setScreenAudioVolume, connecting, join, leave, hangup, toggle, volume, setVolume, moderateAudio
    };
}
