package com.voidforge.game.audio

import android.os.SystemClock
import com.voidforge.game.model.EntityType
import com.voidforge.game.model.FlightMode
import com.voidforge.game.model.GameState
import kotlin.math.pow
import kotlin.random.Random

/**
 * Translates immutable [GameState] snapshots into SFX mixer commands off the UI thread.
 * Preserves 100% of Voidforge's gameplay audio triggers:
 * - Distant ship idle hum in space (silent when docked)
 * - Player warp out / warp in
 * - NPC warp in / warp out & enemy/ally spawns
 * - Distant vacuum explosions
 * - Missile launches
 * - Local chat notification tone (`[LOCAL]` messages not from `You:`)
 */
class GameAudioBridge(private val sfxMixer: NativeMiniAudioEngine) {

    private val seenBeamIds = HashSet<String>()
    private val seenShipIds = HashSet<String>()
    private var prevFlightMode = FlightMode.DOCKED
    private var prevSiteId: String? = null
    private var prevMissileCount = 0
    private var lastSeenChatMsg: String? = null
    private var chatInitialized = false
    private var lastChatPingMs = 0L
    private var lastMissileMs = 0L
    private var lastExplosionMs = 0L
    private var lastShipSpawnMs = 0L
    private var prevNpcWarpInCounter = 0
    private var prevNpcWarpOutCounter = 0

    @Synchronized
    fun onGameState(state: GameState) {
        val enabled = state.settings.sfxEnabled
        val rawVol = state.settings.sfxVolume.coerceIn(0f, 1f)
        // Perceptual curve that stays audible at default 18% while preserving headroom
        val curved = rawVol.toDouble().pow(1.35).toFloat()
        val masterGain = (curved * 0.85f).coerceIn(0f, 0.85f)
        sfxMixer.setMasterVolume(if (enabled) masterGain else 0f)

        val active = enabled && rawVol > 0.001f

        // 1. Subtle distant ship idle hum in space (silent when docked)
        val isWarpingNow = state.flightMode == FlightMode.WARPING || state.flightMode == FlightMode.JUMPING
        val targetIdle = if (active && state.flightMode != FlightMode.DOCKED) 0.28f else 0f
        sfxMixer.setIdleLoopGain(targetIdle)
        // 1b. Very low-toned continuous sub-bass drone while IN warp
        val targetWarpLoop = if (active && isWarpingNow) 0.72f else 0f
        sfxMixer.setWarpLoopGain(targetWarpLoop)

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
        val wasInTransitOrDocked =
            prevFlightMode == FlightMode.DOCKED || prevFlightMode == FlightMode.WARPING || prevFlightMode == FlightMode.JUMPING

        if (isWarping && !wasWarping) {
            sfxMixer.playOneShot(SfxMixerEngine.CLIP_WARP, gain = 0.85f, priority = 8)
        } else if (!isWarping && wasWarping && state.flightMode != FlightMode.DOCKED) {
            sfxMixer.playOneShot(SfxMixerEngine.CLIP_WARP_IN, gain = 0.82f, priority = 8)
        }
        prevFlightMode = state.flightMode

        // 2b. NPC warp-in & warp-out sounds (subtle distant rumble)
        val inSpace = state.flightMode != FlightMode.DOCKED &&
            state.flightMode != FlightMode.WARPING &&
            state.flightMode != FlightMode.JUMPING

        if (!inSpace || wasInTransitOrDocked || prevSiteId != state.currentSiteId) {
            prevSiteId = state.currentSiteId
            prevNpcWarpInCounter = state.npcWarpInSfxCounter
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter
            syncSeenShips(state)
        } else {
            if (state.npcWarpInSfxCounter > prevNpcWarpInCounter && nowMs - lastShipSpawnMs >= 450L) {
                sfxMixer.playOneShot(SfxMixerEngine.CLIP_WARP_IN, gain = 0.60f, priority = 4)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpInCounter = state.npcWarpInSfxCounter

            if (state.npcWarpOutSfxCounter > prevNpcWarpOutCounter && nowMs - lastShipSpawnMs >= 450L) {
                sfxMixer.playOneShot(SfxMixerEngine.CLIP_WARP, gain = 0.58f, priority = 4)
                lastShipSpawnMs = nowMs
            }
            prevNpcWarpOutCounter = state.npcWarpOutSfxCounter

            var playedSpawn = false
            for (e in state.entities) {
                if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_ALLY) {
                    if (seenShipIds.add(e.id) && !playedSpawn && nowMs - lastShipSpawnMs >= 450L) {
                        sfxMixer.playOneShot(SfxMixerEngine.CLIP_WARP_IN, gain = 0.65f, priority = 4)
                        lastShipSpawnMs = nowMs
                        playedSpawn = true
                    }
                }
            }
            if (seenShipIds.size > 256) syncSeenShips(state)
        }

        // 3. Distant vacuum explosions
        if (nowMs - lastExplosionMs >= 160L) {
            for (ex in state.explosions) {
                if (ex.age < 0.05f && ex.radius >= 0.80f) {
                    val scale = (0.65f + ex.radius * 0.05f).coerceIn(0.65f, 1.0f)
                    val clip = if (Random.nextBoolean()) {
                        SfxMixerEngine.CLIP_EXPLOSION_1
                    } else {
                        SfxMixerEngine.CLIP_EXPLOSION_2
                    }
                    sfxMixer.playOneShot(clip, gain = 0.80f * scale, priority = 7)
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
        if (state.missiles.size > prevMissileCount && nowMs - lastMissileMs >= 180L) {
            sfxMixer.playOneShot(SfxMixerEngine.CLIP_MISSILE, gain = 0.65f, priority = 5)
            lastMissileMs = nowMs
        }
        prevMissileCount = state.missiles.size

        // 6. Incoming Local Chat notification tone (ONLY for [LOCAL] chat messages)
        val latestChat = state.logs.firstOrNull { it.message.startsWith("[LOCAL]") }?.message
        if (!chatInitialized) {
            chatInitialized = true
            lastSeenChatMsg = latestChat
        } else if (latestChat != null && latestChat != lastSeenChatMsg) {
            lastSeenChatMsg = latestChat
            if (state.settings.chatSoundEnabled &&
                !latestChat.startsWith("[LOCAL] You:") &&
                nowMs - lastChatPingMs >= 250L
            ) {
                sfxMixer.playOneShot(SfxMixerEngine.CLIP_CHAT_TONE, gain = 0.88f, priority = 9)
                lastChatPingMs = nowMs
            }
        }
    }

    private fun syncSeenShips(state: GameState) {
        seenShipIds.clear()
        for (e in state.entities) {
            if (e.type == EntityType.PIRATE_RAT || e.type == EntityType.NPC_MINER || e.type == EntityType.NPC_ALLY) {
                seenShipIds.add(e.id)
            }
        }
    }
}
