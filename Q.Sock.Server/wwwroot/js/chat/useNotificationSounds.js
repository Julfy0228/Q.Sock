const ringLimitMs = 30_000;

export function useNotificationSounds() {
    const clips = new Map();
    const wakeEvents = ["pointerup", "touchend", "click", "keydown", "focus"];
    let context;
    let ringId, ringTimer, ringSource;
    let cueName, cueSource;
    let ringRevision = 0, cueRevision = 0;

    function load(name) {
        if (!clips.has(name)) {
            const audio = context;
            clips.set(name, fetch("/resources/audio/" + name + ".wav")
                .then(response => {
                    if (!response.ok) throw new Error("Не удалось загрузить звук.");
                    return response.arrayBuffer();
                })
                .then(bytes => audio.decodeAudioData(bytes))
                .catch(() => { clips.delete(name); return null; }));
        }
        return clips.get(name);
    }

    function start(buffer, loop = false) {
        const source = context.createBufferSource();
        source.buffer = buffer;
        source.loop = loop;
        source.connect(context.destination);
        source.start();
        return source;
    }

    function stop(source) {
        if (!source) return;
        source.onended = null;
        source.stop();
        source.disconnect();
    }

    function stopCue() {
        cueRevision++;
        stop(cueSource);
        cueSource = cueName = null;
    }

    async function play(name) {
        if (context?.state !== "running" || ringId || (name === "message" && cueName)) return;
        stopCue();
        cueName = name;
        const revision = cueRevision;
        const buffer = await load(name);
        if (revision !== cueRevision) return;
        if (!buffer || context.state !== "running") {
            cueName = null;
            return;
        }
        const source = start(buffer);
        cueSource = source;
        source.onended = () => {
            source.disconnect();
            if (cueSource === source) cueSource = cueName = null;
        };
    }

    async function playRing() {
        if (!ringId || ringSource || context?.state !== "running") return;
        const revision = ringRevision;
        const buffer = await load("ring");
        if (revision === ringRevision && buffer && !ringSource && context.state === "running")
            ringSource = start(buffer, true);
    }

    function setIncomingCall(id) {
        if (ringId === id) return;
        ringRevision++;
        clearTimeout(ringTimer);
        stop(ringSource);
        ringSource = null;
        ringId = id;
        if (!id) return;
        stopCue();
        ringTimer = setTimeout(() => setIncomingCall(null), ringLimitMs);
        prepare();
    }

    function prepare() {
        const Audio = window.AudioContext || window.webkitAudioContext;
        if (typeof Audio !== "function") return;
        if (!context) {
            context = new Audio();
            context.addEventListener("statechange", playRing);
            void load("message");
            void load("ring");
        }
        if (context.state === "running") void playRing();
        else void context.resume().then(playRing).catch(() => {});
    }

    Vue.onMounted(() => {
        for (const event of wakeEvents) window.addEventListener(event, prepare, true);
    });
    Vue.onUnmounted(() => {
        for (const event of wakeEvents) window.removeEventListener(event, prepare, true);
        setIncomingCall(null);
        stopCue();
        if (context) {
            context.removeEventListener("statechange", playRing);
            void context.close().catch(() => {});
        }
    });

    return { play, setIncomingCall };
}
