package org.qsock.rtc

import android.content.Context
import android.content.Intent
import android.util.Log
import io.livekit.android.LiveKit
import io.livekit.android.events.RoomEvent
import io.livekit.android.room.participant.Participant
import io.livekit.android.room.track.Track
import io.livekit.android.room.track.VideoTrack
import io.livekit.android.room.track.RemoteAudioTrack
import io.livekit.android.room.track.VideoCaptureParameter
import io.livekit.android.room.track.screencapture.ScreenCaptureParams
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.collect
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.ConcurrentLinkedQueue

/** Native LiveKit bridge. Identity is the authenticated user/session pair issued by Q.Sock. */
class LiveKitRtc(context: Context) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val room = LiveKit.create(context.applicationContext)
    private val events = ConcurrentLinkedQueue<String>()
    private val slots = mutableMapOf<String, Frames>()
    private val volumes = mutableMapOf<String, Pair<Double, Double>>()
    private var roster = ""
    private var closed = false

    init {
        scope.launch {
            room.events.events.collect { event ->
                when (event) {
                    is RoomEvent.Reconnecting -> emit("reconnecting")
                    is RoomEvent.Reconnected -> emit("reconnected")
                    is RoomEvent.Disconnected -> if (!closed) emit("disconnected")
                    else -> Unit
                }
            }
        }
    }

    private fun emit(type: String, data: JSONObject = JSONObject()) {
        events.add(JSONObject().put("type", type).put("data", data).toString())
    }
    private fun run(operation: String, block: suspend () -> Boolean) {
        scope.launch {
            try {
                val result = block()
                emit("operation", JSONObject().put("operation", operation).put("success", result))
            } catch (error: Exception) {
                if (error is CancellationException) throw error
                Log.w("QSockLiveKit", operation, error)
                emit("operation", JSONObject().put("operation", operation).put("success", false))
            }
        }
    }
    fun join(url: String, token: String) = run("join") { room.connect(url, token); true }
    fun microphone(enabled: Boolean) = run("microphone") { room.localParticipant.setMicrophoneEnabled(enabled) }
    fun camera(enabled: Boolean) = run("camera") { room.localParticipant.setCameraEnabled(enabled) }
    fun noiseSuppression(enabled: Boolean) {
        room.audioTrackCaptureDefaults = room.audioTrackCaptureDefaults.copy(noiseSuppression = enabled)
    }
    fun startScreen(permission: Intent, width: Int, height: Int, fps: Int) {
        room.screenShareTrackCaptureDefaults = room.screenShareTrackCaptureDefaults.copy(
            captureParams = VideoCaptureParameter(maxOf(width, height), minOf(width, height), fps))
        run("screen") {
            room.localParticipant.setScreenShareEnabled(true, ScreenCaptureParams(permission, onStop = { emit("screen-ended") }))
        }
    }
    fun stopScreen() = run("screen-stop") { room.localParticipant.setScreenShareEnabled(false) }
    fun audioVolume(id: String, microphone: Double, screen: Double) {
        volumes[id] = Pair(microphone, screen)
        updateVolume(id, room.getParticipantByIdentity(id))
    }
    fun speaking(id: String): Boolean = room.getParticipantByIdentity(id)?.isSpeaking == true
    fun localSpeaking(): Boolean = room.localParticipant.isSpeaking
    fun takeFrame(id: String?, screen: Boolean): ByteArray? {
        val frames = slots[id ?: ""] ?: return null
        return (if (screen) frames.screen else frames.camera).take()
    }
    fun poll(): String? {
        refresh()
        return events.poll()
    }
    private fun refresh() {
        if (closed) return
        updateFrames("", room.localParticipant)
        val identities = mutableSetOf("")
        val people = JSONArray()
        room.remoteParticipants.values.forEach { participant ->
            val id = participant.identity?.value ?: return@forEach
            identities.add(id)
            people.put(id)
            updateFrames(id, participant)
            updateVolume(id, participant)
        }
        (slots.keys - identities).forEach { slots.remove(it)?.close() }
        val current = people.toString()
        if (current != roster) {
            roster = current
            emit("participants", JSONObject().put("identities", people))
        }
    }
    private fun updateFrames(id: String, participant: Participant) {
        val frames = slots.getOrPut(id) { Frames() }
        fun track(source: Track.Source): VideoTrack? {
            val publication = participant.getTrackPublication(source) ?: return null
            return if (publication.muted) null else publication.track as? VideoTrack
        }
        frames.camera.attach(track(Track.Source.CAMERA))
        frames.screen.attach(track(Track.Source.SCREEN_SHARE))
    }
    private fun updateVolume(id: String, participant: Participant?) {
        val volume = volumes[id] ?: return
        (participant?.getTrackPublication(Track.Source.MICROPHONE)?.track as? RemoteAudioTrack)?.setVolume(volume.first)
        (participant?.getTrackPublication(Track.Source.SCREEN_SHARE_AUDIO)?.track as? RemoteAudioTrack)?.setVolume(volume.second)
    }
    fun close() {
        if (closed) return
        closed = true
        slots.values.forEach { it.close() }
        slots.clear()
        room.release()
        scope.cancel()
        events.clear()
    }
    private class Frames {
        val camera = VideoFrameSink(640)
        val screen = VideoFrameSink(1280)
        fun close() { camera.attach(null); screen.attach(null) }
    }
}
