package com.voidforge.game.engine

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.media.MediaPlayer
import android.os.SystemClock
import com.voidforge.game.model.EntityType
import com.voidforge.game.model.FlightMode
import com.voidforge.game.model.GameState
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.min
import kotlin.math.sin
import kotlin.random.Random

/**
 * Distant, vacuum-attenuated space SFX engine for Android.
 * Uses MediaPlayer (44.1 kHz stereo, matching AmbientMusicPlayer) for crisp, crackle-free
 * one-shots and ship idle hum, plus a 44.1 kHz stereo AudioTrack for the subtle chat tone.
 */
class SpaceSfxPlayer(private val context: Context) {
    private val activeOneShots = mutableListOf<MediaPlayer>()
    private var idlePlayerA: MediaPlayer? = null
    private var idlePlayerB: MediaPlayer? = null
    private var activeIdleIsA = true
    private var idleCrossfading = false
    private var idleDurationMs = 0
    private var currentIdleVol = 0f
    private var lastAppliedVolA = -1f
    private var lastAppliedVolB = -1f

    private val seenBeamIds = HashSet<String>()
    private val seenShipIds = HashSet<String>()
    private var prevFlightMode = FlightMode.DOCKED
    private var prevSiteId: String? = null
    private var prevMissileCount = 0
    private var lastSeenChatMsg: String? = null
    private var lastChatPingMs = 0L
    private var chatTrack: AudioTrack? = null
    private var lastMissileMs = 0L
    private var lastExplosionMs = 0L
    private var lastShipSpawnMs = 0L
    private var prevNpcWarpInCounter = 0
    private var prevNpcWarpOutCounter = 0
    private var isPaused = false

    private val audioAttrs: AudioAttributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_GAME)
        .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
        .build()

    init {
        fun createIdlePlayer(): MediaPlayer? = try {
            val afd = context.assets.openFd("audio/sfx_ship_idle.mp3")
            MediaPlayer().apply {
                setAudioAttributes(audioAttrs)
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                isLooping = false
                setVolume(0f, 0f)
                prepare()
            }
        } catch (_: Throwable) {
            null
        }
        idlePlayerA = createIdlePlayer()
        idlePlayerB = createIdlePlayer()
        idleDurationMs = idlePlayerA?.duration ?: 0
    }

    private fun setIdleVolumeIfChanged(mp: MediaPlayer?, isA: Boolean, vol: Float) {
        if (mp == null) return
        val last = if (isA) lastAppliedVolA else lastAppliedVolB
        if (abs(vol - last) > 0.002f) {
            mp.setVolume(vol, vol)
            if (isA) lastAppliedVolA = vol else lastAppliedVolB = vol
        }
    }

    private fun updateIdleLoop(targetIdle: Float) {
        // Smoothly ramp overall idle volume to prevent DC-step clicks on dock/undock/toggle
        val delta = targetIdle - currentIdleVol
        currentIdleVol = if (abs(delta) <= 0.03f) targetIdle else currentIdleVol + delta.coerceIn(-0.03f, 0.03f)

        val activeMp = if (activeIdleIsA) idlePlayerA else idlePlayerB
        val standbyMp = if (activeIdleIsA) idlePlayerB else idlePlayerA
        if (activeMp == null) return

        try {
            if (currentIdleVol <= 0.001f) {
                setIdleVolumeIfChanged(activeMp, activeIdleIsA, 0f)
                setIdleVolumeIfChanged(standbyMp, !activeIdleIsA, 0f)
                if (activeMp.isPlaying) activeMp.pause()
                if (standbyMp?.isPlaying == true) standbyMp.pause()
                idleCrossfading = false
                return
            }

            if (!activeMp.isPlaying) {
                setIdleVolumeIfChanged(activeMp, activeIdleIsA, currentIdleVol)
                activeMp.start()
            }

            val crossfadeMs = 800
            if (standbyMp != null && idleDurationMs > crossfadeMs * 2) {
                val pos = activeMp.currentPosition
                val remaining = idleDurationMs - pos
                if (!idleCrossfading && remaining <= crossfadeMs) {
                    idleCrossfading = true
                    standbyMp.seekTo(0)
                    setIdleVolumeIfChanged(standbyMp, !activeIdleIsA, 0f)
                    standbyMp.start()
                }
                if (idleCrossfading) {
                    val t = ((crossfadeMs - remaining).toFloat() / crossfadeMs.toFloat()).coerceIn(0f, 1f)
                    val outVol = currentIdleVol * (1f - t)
                    val inVol = currentIdleVol * t
                    setIdleVolumeIfChanged(activeMp, activeIdleIsA, outVol)
                    setIdleVolumeIfChanged(standbyMp, !activeIdleIsA, inVol)
                    if (t >= 0.98f || !activeMp.isPlaying) {
                        if (activeMp.isPlaying) activeMp.pause()
                        activeMp.seekTo(0)
                        setIdleVolumeIfChanged(activeMp, activeIdleIsA, 0f)
                        setIdleVolumeIfChanged(standbyMp, !activeIdleIsA, currentIdleVol)
                        activeIdleIsA = !activeIdleIsA
                        idleCrossfading = false
                    }
                } else {
                    setIdleVolumeIfChanged(activeMp, activeIdleIsA, currentIdleVol)
                }
            } else {
                setIdleVolumeIfChanged(activeMp, activeIdleIsA, currentIdleVol)
            }
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun update(state: GameState) {
        if (isPaused) return
        val enabled = state.settings.sfxEnabled
        val rawVol = state.settings.sfxVolume.coerceIn(0f, 1f)
        // Perceptual quadratic curve + headroom cap to prevent clipping/distortion on phone speakers
        val vol = (rawVol * rawVol * 0.50f).coerceIn(0f, 0.50f)
        val active = enabled && rawVol > 0.001f

        // 1. Subtle distant ship idle hum in space (silent when docked), crossfaded to eliminate MP3 loop clicks
        val targetIdle = if (active && state.flightMode != FlightMode.DOCKED) vol * 0.22f else 0f
        updateIdleLoop(targetIdle)

        if (!active) {
            prevFlightMode = state.flightMode
            prevSiteId = state.currentSiteId
            prevMissileCount = state.missiles.size
            prevNpcWarpInCounter = state.npcWarpInSfxCounter
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter
            syncSeenShips(state)
            return
        }

        val nowMs = SystemClock.elapsedRealtime()

        // 2. Warp OUT (ignition away) and Warp IN (arrival deceleration boom)
        val isWarping = state.flightMode == FlightMode.WARPING || state.flightMode == FlightMode.JUMPING
        val wasWarping = prevFlightMode == FlightMode.WARPING || prevFlightMode == FlightMode.JUMPING
        val wasInTransitOrDocked = prevFlightMode == FlightMode.DOCKED || prevFlightMode == FlightMode.WARPING || prevFlightMode == FlightMode.JUMPING
        if (isWarping && !wasWarping) {
            playOneShot("sfx_warp", vol * 0.92f)
        } else if (!isWarping && wasWarping && state.flightMode != FlightMode.DOCKED) {
            playOneShot("sfx_warp_in", vol * 0.88f)
        }
        prevFlightMode = state.flightMode

        // 2b. NPC warp-in & warp-out sounds (subtle distant rumble)
        val inSpace = state.flightMode != FlightMode.DOCKED && state.flightMode != FlightMode.WARPING && state.flightMode != FlightMode.JUMPING
        if (!inSpace || wasInTransitOrDocked || prevSiteId != state.currentSiteId) {
            prevSiteId = state.currentSiteId
            prevNpcWarpInCounter = state.npcWarpInSfxCounter
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter
            syncSeenShips(state)
        } else {
            if (state.npcWarpInSfxCounter > prevNpcWarpInCounter && nowMs - lastShipSpawnMs >= 450L) {
                playOneShot("sfx_warp_in", vol * 0.65f)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpInCounter = state.npcWarpInSfxCounter

            if (state.npcWarpOutSfxCounter > prevNpcWarpOutCounter && nowMs - lastShipSpawnMs >= 450L) {
                playOneShot("sfx_warp", vol * 0.62f)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter

            var playedSpawn = false
            for (e in state.entities) {
                if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_ALLY) {
                    if (seenShipIds.add(e.id) && !playedSpawn && nowMs - lastShipSpawnMs >= 450L) {
                        playOneShot("sfx_warp_in", vol * 0.72f)
                        lastShipSpawnMs = nowMs
                        playedSpawn = true
                    }
                }
            }
            if (seenShipIds.size > 256) syncSeenShips(state)
        }

        // 3. Distant vacuum explosions (only real missile/ship/asteroid explosions, not small turret hit sparks)
        if (nowMs - lastExplosionMs >= 180L) {
            for (ex in state.explosions) {
                if (ex.age < 0.05f && ex.radius >= 0.80f) {
                    val scale = (0.65f + ex.radius * 0.06f).coerceIn(0.65f, 1.15f)
                    val clip = if (Random.nextBoolean()) "sfx_explosion_1" else "sfx_explosion_2"
                    playOneShot(clip, vol * 0.85f * scale)
                    lastExplosionMs = nowMs
                    break
                }
            }
        }

        // 4. Primary weapon / drone shots (smaller distant impacts; mining is a continuous background loop)
        if (state.beams.isEmpty()) {
            seenBeamIds.clear()
        } else {
            for (b in state.beams) {
                seenBeamIds.add(b.id)
            }
            if (seenBeamIds.size > 256) seenBeamIds.clear()
        }

        // 5. Distant missile launches
        if (state.missiles.size > prevMissileCount && nowMs - lastMissileMs >= 200L) {
            playOneShot("sfx_missile", vol * 0.70f)
            lastMissileMs = nowMs
        }
        prevMissileCount = state.missiles.size

        // 6. Incoming Local Chat notification tone (ONLY for [LOCAL] chat messages)
        val latestChat = state.logs.firstOrNull { it.message.startsWith("[LOCAL]") }?.message
        if (latestChat != null && latestChat != lastSeenChatMsg) {
            val hadPrev = lastSeenChatMsg != null
            lastSeenChatMsg = latestChat
            if (hadPrev && state.settings.chatSoundEnabled && !latestChat.startsWith("[LOCAL] You:") && nowMs - lastChatPingMs >= 250L) {
                playSoftChatTone(vol * 0.40f)
                lastChatPingMs = nowMs
            }
        }
    }

    private fun playSoftChatTone(gain: Float) {
        val v = gain.coerceIn(0f, 1f)
        if (v <= 0.001f) return
        runCatching {
            val track = chatTrack ?: buildSoftChatTrack().also { chatTrack = it } ?: return
            if (track.playState == AudioTrack.PLAYSTATE_PLAYING) {
                track.stop()
            }
            track.reloadStaticData()
            track.setVolume(v)
            track.play()
        }
    }

    private fun buildSoftChatTrack(): AudioTrack? = runCatching {
        val sampleRate = 44100
        val frames = (sampleRate * 0.11f).toInt()
        val pcm = ShortArray(frames * 2)
        var phase = 0.0
        for (i in 0 until frames) {
            val t = i / sampleRate.toFloat()
            val progress = i / frames.toFloat()
            val env = min(1f, t / 0.015f) * exp(-t * 24f) * (1f - progress * progress)
            val freq = 185.0 + 30.0 * progress
            phase += 2.0 * PI * freq / sampleRate
            val sample = (sin(phase) * env * 0.16).toFloat()
            val s16 = (sample * Short.MAX_VALUE).toInt().coerceIn(Short.MIN_VALUE.toInt(), Short.MAX_VALUE.toInt()).toShort()
            pcm[i * 2] = s16
            pcm[i * 2 + 1] = s16
        }
        val fmt = AudioFormat.Builder()
            .setSampleRate(sampleRate)
            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
            .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
            .build()
        AudioTrack.Builder()
            .setAudioAttributes(audioAttrs)
            .setAudioFormat(fmt)
            .setBufferSizeInBytes(pcm.size * 2)
            .setTransferMode(AudioTrack.MODE_STATIC)
            .build().apply {
                write(pcm, 0, pcm.size)
            }
    }.getOrNull()

    private fun syncSeenShips(state: GameState) {
        seenShipIds.clear()
        for (e in state.entities) {
            if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_MINER || e.type == EntityType.NPC_ALLY) {
                seenShipIds.add(e.id)
            }
        }
    }

    private fun playOneShot(name: String, gain: Float) {
        val v = gain.coerceIn(0f, 1f)
        if (v <= 0.001f || isPaused) return
        try {
            // Cap concurrent one-shots to avoid AudioFlinger overload
            while (activeOneShots.size >= 6) {
                val oldest = activeOneShots.removeAt(0)
                runCatching { oldest.stop(); oldest.release() }
            }
            val afd = context.assets.openFd("audio/$name.mp3")
            val mp = MediaPlayer().apply {
                setAudioAttributes(audioAttrs)
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                setVolume(v, v)
                setOnCompletionListener { player ->
                    synchronized(this@SpaceSfxPlayer) {
                        activeOneShots.remove(player)
                    }
                    runCatching { player.release() }
                }
                setOnErrorListener { player, _, _ ->
                    synchronized(this@SpaceSfxPlayer) {
                        activeOneShots.remove(player)
                    }
                    runCatching { player.release() }
                    true
                }
                prepare()
                start()
            }
            activeOneShots.add(mp)
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun onResume() {
        isPaused = false
    }

    @Synchronized
    fun onPause() {
        isPaused = true
        for (mp in activeOneShots) {
            runCatching { if (mp.isPlaying) mp.pause() }
        }
        try {
            if (idlePlayerA?.isPlaying == true) idlePlayerA?.pause()
            if (idlePlayerB?.isPlaying == true) idlePlayerB?.pause()
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun release() {
        isPaused = true
        for (mp in activeOneShots) {
            runCatching { mp.stop(); mp.release() }
        }
        activeOneShots.clear()
        try {
            chatTrack?.stop()
            chatTrack?.release()
        } catch (_: Throwable) {}
        chatTrack = null
        try {
            idlePlayerA?.stop()
            idlePlayerA?.release()
        } catch (_: Throwable) {}
        try {
            idlePlayerB?.stop()
            idlePlayerB?.release()
        } catch (_: Throwable) {}
        idlePlayerA = null
        idlePlayerB = null
    }
}
