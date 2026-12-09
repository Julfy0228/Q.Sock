#!/usr/bin/env node
/**
 * media_client.mjs — один WebRTC-медиаклиент испытания MediaLoad.
 *
 * Подключается к LiveKit с ГОТОВЫМ JWT, выданным Q.Sock (api/calls/{id}/media-token),
 * и не создаёт собственных токенов. Публикация синтетических дорожек по роли:
 *   camera   — видео 640x360@15 + звук (источник Camera);
 *   screen   — видео 1280x720@5 (источник ScreenShare; требует права CanShare);
 *   listener — только подписка на чужие дорожки.
 *
 * Конфигурация передаётся через stdin в JSON (не в командной строке — JWT
 * не должен попадать в списки процессов и журналы):
 *   {"url":"wss://...","token":"<jwt>","role":"camera","width":640,"height":360,
 *    "fps":15,"durationSec":300}
 *
 * Протокол вывода — построчный JSON на stdout:
 *   {"event":"connected","identity":"...","room":"...","connectMs":123}
 *   {"event":"published","source":"camera","trackSid":"..."}
 *   {"event":"subscribed","trackSid":"...","kind":"video","from":"..."}
 *   {"event":"stats","videoFrames":N,"audioFrames":M,"subscribed":K}
 *   {"event":"error","message":"..."}
 *   {"event":"finished","reason":"duration"|"stopped"}
 * Коды возврата: 0 — нормальное завершение; 2 — SDK не установлен;
 * 3 — ошибка подключения; 4 — ошибка публикации.
 */

import { readFileSync } from "node:fs";

let rtc;
try {
  rtc = await import("@livekit/rtc-node");
} catch (error) {
  console.log(JSON.stringify({
    event: "error",
    message: "Пакет @livekit/rtc-node не установлен. Выполните в папке Tests/Load/MediaLoad: npm install",
  }));
  process.exit(2);
}

const config = JSON.parse(readFileSync(0, "utf8"));
const emit = (object) => console.log(JSON.stringify(object));

const role = config.role || "listener";
const width = config.width || 640;
const height = config.height || 360;
const fps = config.fps || 15;
const durationSec = config.durationSec || 300;

const room = new rtc.Room();
const timers = [];
let stopped = false;
let videoFrames = 0;
let audioFrames = 0;
let subscribedCount = 0;
const videoStreams = [];
const audioStreams = [];

function finish(reason, code) {
  if (stopped) return;
  stopped = true;
  emit({ event: "finished", reason });
  room.disconnect().then(() => process.exit(code)).catch(() => process.exit(code));
}

process.on("SIGTERM", () => finish("stopped", 0));
process.on("SIGINT", () => finish("stopped", 0));

room.on(rtc.RoomEvent.Disconnected, (reason) => {
  emit({ event: "error", message: `Соединение разорвано: ${reason}` });
  stopped = true;
  process.exit(3);
});

const startedAt = Date.now();
emit({ event: "starting", role, width, height, fps, durationSec });

try {
  await room.connect(config.url, config.token);
} catch (error) {
  emit({ event: "error", message: `Подключение не удалось: ${error.message}` });
  process.exit(3);
}

emit({
  event: "connected",
  identity: room.localParticipant.identity,
  room: room.name,
  connectMs: Date.now() - startedAt,
});

// Подписки: считаем дорожки и реальные принятые кадры через VideoStream/AudioStream.
// Дедупликация по sid ДОРОЖКИ (track.sid): publication.trackSid в момент события
// ещё не заполнен, а единый ключ по нему глотал бы вторую подписку.
const seenTracks = new Set();
room.on(rtc.RoomEvent.TrackSubscribed, (track, publication, participant) =>
  attachSubscriber(track, participant));

// Дорожки, опубликованные до подключения, приходят в состоянии комнаты при connect.
for (const participant of room.remoteParticipants.values()) {
  for (const publication of participant.trackPublications.values()) {
    if (publication.subscribed && publication.track) attachSubscriber(publication.track, participant);
  }
}

function attachSubscriber(track, participant) {
  if (!track || seenTracks.has(track.sid)) return;
  seenTracks.add(track.sid);
  subscribedCount += 1;
  emit({
    event: "subscribed",
    trackSid: track.sid,
    kind: track.kind === rtc.TrackKind.KIND_VIDEO ? "video" : "audio",
    from: participant.identity,
  });
  if (track.kind === rtc.TrackKind.KIND_VIDEO) {
    const stream = new rtc.VideoStream(track);
    videoStreams.push(stream);
    (async () => {
      for await (const frame of stream) {
        if (stopped) break;
        videoFrames += 1;
        if (videoFrames === 1) emit({ event: "firstVideoFrame", trackSid: track.sid });
      }
    })().catch(() => {});
  } else if (track.kind === rtc.TrackKind.KIND_AUDIO) {
    const stream = new rtc.AudioStream(track);
    audioStreams.push(stream);
    (async () => {
      for await (const frame of stream) {
        if (stopped) break;
        audioFrames += 1;
        if (audioFrames === 1) emit({ event: "firstAudioFrame", trackSid: track.sid });
      }
    })().catch(() => {});
  }
}

// Публикация синтетических дорожек по роли.
if (role === "camera" || role === "screen") {
  const source = role === "screen"
    ? rtc.TrackSource.SOURCE_SCREENSHARE
    : rtc.TrackSource.SOURCE_CAMERA;
  const videoSource = new rtc.VideoSource(width, height);
  const videoTrack = rtc.LocalVideoTrack.createVideoTrack("media", videoSource);
  const options = new rtc.TrackPublishOptions();
  options.source = source;
  try {
    const publication = await room.localParticipant.publishTrack(videoTrack, options);
    emit({ event: "published", source: role, trackSid: publication.trackSid, width, height, fps });
  } catch (error) {
    emit({ event: "error", message: `Публикация ${role} не удалась: ${error.message}` });
    process.exit(4);
  }
  // Цвет кадра меняется со временем, чтобы кодировщик передавал реальные данные.
  const frameInterval = Math.max(1, Math.round(1000 / fps));
  const frameBytes = new Uint8Array(width * height * 4);
  const timer = setInterval(() => {
    if (stopped) return clearInterval(timer);
    const phase = Math.floor(Date.now() / 1000) % 256;
    frameBytes.fill(phase);
    const frame = new rtc.VideoFrame(frameBytes, width, height, rtc.VideoBufferType.RGBA);
    videoSource.captureFrame(frame, process.hrtime.bigint() / 1000n);
  }, frameInterval);
  timers.push(timer);
}

if (role === "camera") {
  const audioSource = new rtc.AudioSource(48000, 2);
  const audioTrack = rtc.LocalAudioTrack.createAudioTrack("mic", audioSource);
  const options = new rtc.TrackPublishOptions();
  options.source = rtc.TrackSource.SOURCE_MICROPHONE;
  try {
    const publication = await room.localParticipant.publishTrack(audioTrack, options);
    emit({ event: "published", source: "microphone", trackSid: publication.trackSid });
  } catch (error) {
    emit({ event: "error", message: `Публикация микрофона не удалась: ${error.message}` });
  }
  const samples = 4800; // 100 мс при 48 кГц
  const buffer = new Int16Array(samples * 2);
  const audioTimer = setInterval(() => {
    if (stopped) return clearInterval(audioTimer);
    const base = Math.floor(Date.now() / 100) % 100;
    for (let index = 0; index < samples; index++) {
      buffer[index * 2] = Math.round(8000 * Math.sin((index + base) / 12));
      buffer[index * 2 + 1] = buffer[index * 2];
    }
    audioSource
      .captureFrame(new rtc.AudioFrame(buffer, 48000, 2, samples))
      .catch(() => {});
  }, 100);
  timers.push(audioTimer);
}

const statsTimer = setInterval(() => {
  if (stopped) return;
  emit({
    event: "stats",
    videoFrames,
    audioFrames,
    subscribed: subscribedCount,
    participants: room.remoteParticipants.size + 1,
  });
}, 5000);
timers.push(statsTimer);

setTimeout(() => finish("duration", 0), durationSec * 1000);

// Держим процесс активным до завершения по таймеру/сигналу.
setInterval(() => {}, 60000);
