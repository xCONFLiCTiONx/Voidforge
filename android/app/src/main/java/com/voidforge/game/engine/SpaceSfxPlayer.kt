package com.voidforge.game.engine

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import android.media.SoundPool
import android.os.SystemClock
import com.voidforge.game.model.EntityType
import com.voidforge.game.model.FlightMode
import com.voidforge.game.model.GameState
import kotlin.random.Random

/**
 * Distant, vacuum-attenuated space SFX engine for Android.
 * Combines a subtle looping ship idle hum with SoundPool one-shots for weapons, explosions, and warp.
 */
class SpaceSfxPlayer(private val context: Context) {
    private val soundPool: SoundPool
    private val soundIds = mutableMapOf<String, Int>()
    private var idlePlayer: MediaPlayer? = null

    private val seenBeamIds = HashSet<String>()
    private val seenShipIds = HashSet<String>()
    private var prevFlightMode = FlightMode.DOCKED
    private var prevSiteId: String? = null
    private var prevMissileCount = 0
    private var lastLaserMs = 0L
    private var lastMissileMs = 0L
    private var lastExplosionMs = 0L
    private var lastShipSpawnMs = 0L
    private var isPaused = false
    private var lastIdleVol = -1f

    init {
        val attrs = AudioAttributes.Builder()
            .setUsage(AudioAttributes.USAGE_GAME)
            .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
            .build()
        soundPool = SoundPool.Builder()
            .setMaxStreams(8)
            .setAudioAttributes(attrs)
            .build()

        val oneShots = listOf(
            "sfx_laser_1",
            "sfx_laser_2",
            "sfx_missile",
            "sfx_explosion_1",
            "sfx_explosion_2",
            "sfx_warp"
        )
        for (name in oneShots) {
            try {
                val afd = context.assets.openFd("audio/$name.mp3")
                val id = soundPool.load(afd, 1)
                afd.close()
                soundIds[name] = id
            } catch (_: Throwable) {
            }
        }

        try {
            val afd = context.assets.openFd("audio/sfx_ship_idle.mp3")
            idlePlayer = MediaPlayer().apply {
                setAudioAttributes(
                    AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_GAME)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SONIFICATION)
                        .build()
                )
                setDataSource(afd.fileDescriptor, afd.startOffset, afd.length)
                afd.close()
                isLooping = true
                setVolume(0f, 0f)
                prepare()
            }
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun update(state: GameState) {
        if (isPaused) return
        val enabled = state.settings.sfxEnabled
        val vol = state.settings.sfxVolume.coerceIn(0f, 1f)
        val active = enabled && vol > 0.001f

        // 1. Subtle distant ship idle hum in space (silent when docked)
        val targetIdle = if (active && state.flightMode != FlightMode.DOCKED) vol * 0.38f else 0f
        idlePlayer?.let { mp ->
            try {
                if (kotlin.math.abs(targetIdle - lastIdleVol) > 0.005f) {
                    mp.setVolume(targetIdle, targetIdle)
                    lastIdleVol = targetIdle
                }
                if (targetIdle > 0.001f && !mp.isPlaying) {
                    mp.start()
                } else if (targetIdle <= 0.001f && mp.isPlaying) {
                    mp.pause()
                }
            } catch (_: Throwable) {
            }
        }

        if (!active) {
            prevFlightMode = state.flightMode
            prevSiteId = state.currentSiteId
            prevMissileCount = state.missiles.size
            syncSeenShips(state)
            return
        }

        val nowMs = SystemClock.elapsedRealtime()

        // 2. Warp / Stargate jump ignition away into the distance
        val isWarping = state.flightMode == FlightMode.WARPING || state.flightMode == FlightMode.JUMPING
        val wasWarping = prevFlightMode == FlightMode.WARPING || prevFlightMode == FlightMode.JUMPING
        val wasInTransitOrDocked = prevFlightMode == FlightMode.DOCKED || prevFlightMode == FlightMode.WARPING || prevFlightMode == FlightMode.JUMPING
        if (isWarping && !wasWarping) {
            playOneShot("sfx_warp", vol * 0.95f)
        }
        prevFlightMode = state.flightMode

        // 2b. Ship warp-in / spawn sound when new ships enter the current grid
        val inSpace = state.flightMode != FlightMode.DOCKED && state.flightMode != FlightMode.WARPING && state.flightMode != FlightMode.JUMPING
        if (!inSpace || wasInTransitOrDocked || prevSiteId != state.currentSiteId) {
            prevSiteId = state.currentSiteId
            syncSeenShips(state)
        } else {
            var playedSpawn = false
            for (e in state.entities) {
                if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_MINER || e.type == EntityType.NPC_ALLY) {
                    if (seenShipIds.add(e.id) && !playedSpawn && nowMs - lastShipSpawnMs >= 350L) {
                        playOneShot("sfx_warp", vol * 0.85f)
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
            var playedLaser = false
            for (b in state.beams) {
                if (seenBeamIds.add(b.id) && !b.isMining && !playedLaser && nowMs - lastLaserMs >= 160L) {
                    val clip = if (Random.nextBoolean()) "sfx_laser_1" else "sfx_laser_2"
                    playOneShot(clip, vol * 0.45f)
                    lastLaserMs = nowMs
                    playedLaser = true
                }
            }
            if (seenBeamIds.size > 256) seenBeamIds.clear()
        }

        // 5. Distant missile launches
        if (state.missiles.size > prevMissileCount && nowMs - lastMissileMs >= 200L) {
            playOneShot("sfx_missile", vol * 0.70f)
            lastMissileMs = nowMs
        }
        prevMissileCount = state.missiles.size
    }

    private fun syncSeenShips(state: GameState) {
        seenShipIds.clear()
        for (e in state.entities) {
            if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_MINER || e.type == EntityType.NPC_ALLY) {
                seenShipIds.add(e.id)
            }
        }
    }

    private fun playOneShot(name: String, gain: Float) {
        val id = soundIds[name] ?: return
        val v = gain.coerceIn(0f, 1f)
        if (v <= 0.001f) return
        soundPool.play(id, v, v, 1, 0, 1.0f)
    }

    @Synchronized
    fun onResume() {
        isPaused = false
        soundPool.autoResume()
    }

    @Synchronized
    fun onPause() {
        isPaused = true
        soundPool.autoPause()
        try {
            if (idlePlayer?.isPlaying == true) idlePlayer?.pause()
        } catch (_: Throwable) {
        }
    }

    @Synchronized
    fun release() {
        isPaused = true
        try { soundPool.release() } catch (_: Throwable) {}
        try {
            idlePlayer?.stop()
            idlePlayer?.release()
        } catch (_: Throwable) {}
        idlePlayer = null
    }
}
