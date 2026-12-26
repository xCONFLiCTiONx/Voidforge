package com.voidforge.game.engine

import android.content.Context
import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.media.SoundPool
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
 * Clean, glitch-free space SFX engine for Android.
 * Uses a pre-decoded SoundPool for zero-latency, crackle-free one-shots (no per-shot MediaPlayer
 * prepare() stalls), a single gentle looping MediaPlayer for ship idle hum, and a static AudioTrack
 * for the subtle local chat tone.
 */
class SpaceSfxPlayer(private val context: Context) {
    private val audioAttrs: AudioAttributes = AudioAttributes.Builder()
        .setUsage(AudioAttributes.USAGE_GAME)
        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
        .build()

    private val soundPool: SoundPool = SoundPool.Builder()
        .setMaxStreams(6)
        .setAudioAttributes(audioAttrs)
        .build()

    private val soundIds = HashMap<String, Int>()
    private val loadedIds = HashSet<Int>()

    private var idleSoundId = 0
    private var idleStreamId = 0
    private var currentIdleVol = 0f
    private var lastAppliedIdleVol = -1f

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

    init {
        soundPool.setOnLoadCompleteListener { _, sampleId, status ->
            if (status == 0) {
                synchronized(loadedIds) { loadedIds.add(sampleId) }
            }
        }

        val clips = listOf("sfx_warp", "sfx_warp_in", "sfx_explosion_1", "sfx_explosion_2", "sfx_missile", "sfx_ship_idle")
        for (name in clips) {
            runCatching {
                val afd = context.assets.openFd("audio/$name.mp3")
                val id = soundPool.load(afd, 1)
                afd.close()
                soundIds[name] = id
                if (name == "sfx_ship_idle") idleSoundId = id
            }
        }
    }

    private fun updateIdleLoop(targetIdle: Float) {
        if (idleSoundId == 0) return
        val isReady = synchronized(loadedIds) { loadedIds.contains(idleSoundId) }
        if (!isReady) return

        val delta = targetIdle - currentIdleVol
        currentIdleVol = if (abs(delta) <= 0.02f) targetIdle else currentIdleVol + delta.coerceIn(-0.02f, 0.02f)

        try {
            if (currentIdleVol <= 0.001f) {
                if (idleStreamId != 0) {
                    soundPool.stop(idleStreamId)
                    idleStreamId = 0
                    lastAppliedIdleVol = 0f
                }
                return
            }

            if (idleStreamId == 0) {
                idleStreamId = soundPool.play(idleSoundId, currentIdleVol, currentIdleVol, 1, -1, 1.0f)
                lastAppliedIdleVol = currentIdleVol
            } else if (abs(currentIdleVol - lastAppliedIdleVol) > 0.008f) {
                soundPool.setVolume(idleStreamId, currentIdleVol, currentIdleVol)
                lastAppliedIdleVol = currentIdleVol
            }
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun update(state: GameState) {
        if (isPaused) return
        val enabled = state.settings.sfxEnabled
        val rawVol = state.settings.sfxVolume.coerceIn(0f, 1f)
        // Perceptual quadratic curve + headroom cap to prevent clipping/distortion on Android speakers
        val vol = (rawVol * rawVol * 0.45f).coerceIn(0f, 0.45f)
        val active = enabled && rawVol > 0.001f

        // 1. Subtle distant ship idle hum in space (silent when docked)
        val targetIdle = if (active && state.flightMode != FlightMode.DOCKED) vol * 0.18f else 0f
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
            playOneShot("sfx_warp", vol * 0.85f)
        } else if (!isWarping && wasWarping && state.flightMode != FlightMode.DOCKED) {
            playOneShot("sfx_warp_in", vol * 0.82f)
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
                playOneShot("sfx_warp_in", vol * 0.60f)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpInCounter = state.npcWarpInSfxCounter

            if (state.npcWarpOutSfxCounter > prevNpcWarpOutCounter && nowMs - lastShipSpawnMs >= 450L) {
                playOneShot("sfx_warp", vol * 0.58f)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter

            var playedSpawn = false
            for (e in state.entities) {
                if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_ALLY) {
                    if (seenShipIds.add(e.id) && !playedSpawn && nowMs - lastShipSpawnMs >= 450L) {
                        playOneShot("sfx_warp_in", vol * 0.65f)
                        lastShipSpawnMs = nowMs
                        playedSpawn = true
                    }
                }
            }
            if (seenShipIds.size > 256) syncSeenShips(state)
        }

        // 3. Distant vacuum explosions
        if (nowMs - lastExplosionMs >= 200L) {
            for (ex in state.explosions) {
                if (ex.age < 0.05f && ex.radius >= 0.80f) {
                    val scale = (0.65f + ex.radius * 0.05f).coerceIn(0.65f, 1.0f)
                    val clip = if (Random.nextBoolean()) "sfx_explosion_1" else "sfx_explosion_2"
                    playOneShot(clip, vol * 0.78f * scale)
                    lastExplosionMs = nowMs
                    break
                }
            }
        }

        // 4. Primary weapon / drone shots tracking
        if (state.beams.isEmpty()) {
            seenBeamIds.clear()
        } else {
            for (b in state.beams) {
                seenBeamIds.add(b.id)
            }
            if (seenBeamIds.size > 256) seenBeamIds.clear()
        }

        // 5. Distant missile launches
        if (state.missiles.size > prevMissileCount && nowMs - lastMissileMs >= 220L) {
            playOneShot("sfx_missile", vol * 0.65f)
            lastMissileMs = nowMs
        }
        prevMissileCount = state.missiles.size

        // 6. Incoming Local Chat notification tone (ONLY for [LOCAL] chat messages)
        val latestChat = state.logs.firstOrNull { it.message.startsWith("[LOCAL]") }?.message
        if (latestChat != null && latestChat != lastSeenChatMsg) {
            val hadPrev = lastSeenChatMsg != null
            lastSeenChatMsg = latestChat
            if (hadPrev && state.settings.chatSoundEnabled && !latestChat.startsWith("[LOCAL] You:") && nowMs - lastChatPingMs >= 250L) {
                playSoftChatTone(vol * 0.45f)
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
        val sampleRate = 48000
        val frames = (sampleRate * 0.11f).toInt()
        val pcm = ShortArray(frames * 2)
        var phase = 0.0
        for (i in 0 until frames) {
            val t = i / sampleRate.toFloat()
            val progress = i / frames.toFloat()
            val env = min(1f, t / 0.015f) * exp(-t * 24f) * (1f - progress * progress)
            val freq = 185.0 + 30.0 * progress
            phase += 2.0 * PI * freq / sampleRate
            val sample = (sin(phase) * env * 0.14).toFloat()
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
        val id = soundIds[name] ?: return
        val isReady = synchronized(loadedIds) { loadedIds.contains(id) }
        if (!isReady) return
        runCatching {
            soundPool.play(id, v, v, 1, 0, 1.0f)
        }
    }

    @Synchronized
    fun onResume() {
        isPaused = false
        runCatching { soundPool.autoResume() }
    }

    @Synchronized
    fun onPause() {
        isPaused = true
        runCatching { soundPool.autoPause() }
    }

    @Synchronized
    fun release() {
        isPaused = true
        idleStreamId = 0
        runCatching { soundPool.release() }
        try {
            chatTrack?.stop()
            chatTrack?.release()
        } catch (_: Throwable) {}
        chatTrack = null
    }
}
