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
    private var oreHoldInitialized = false
    private var wasOreHoldFull = false
    private var lastOreFullLogMsg: String? = null
    private var lastOreFullMs = 0L
    private var lastMissileMs = 0L
    private var lastExplosionMs = 0L
    private var lastImpactMs = 0L
    private var lastWeaponMs = 0L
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

        // 1. Continuous deep sub-harmonic warp tunnel drone while IN warp (snappy fade in/out synced with warp)
        val isWarpingNow = state.flightMode == FlightMode.WARPING || state.flightMode == FlightMode.JUMPING
        val warpEnding = state.flightMode == FlightMode.WARPING && state.warpProgress >= 0.94f
        val targetWarpLoop = if (active && isWarpingNow && !warpEnding) 0.72f else 0f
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

        // 3. Distant vacuum explosions & weapon/missile impacts
        for (ex in state.explosions) {
            if (ex.age >= 0.05f) continue
            if (ex.radius >= 0.80f && nowMs - lastExplosionMs >= 160L) {
                val scale = (0.65f + ex.radius * 0.05f).coerceIn(0.65f, 1.0f)
                val clip = if (Random.nextBoolean()) {
                    SfxMixerEngine.CLIP_EXPLOSION_1
                } else {
                    SfxMixerEngine.CLIP_EXPLOSION_2
                }
                sfxMixer.playOneShot(clip, gain = 0.85f * scale, priority = 7)
                lastExplosionMs = nowMs
                break
            }
            if (ex.radius < 0.80f && nowMs - lastImpactMs >= 110L) {
                sfxMixer.playOneShot(SfxMixerEngine.CLIP_IMPACT, gain = 0.62f, priority = 5)
                lastImpactMs = nowMs
                break
            }
        }

        // 4. Primary weapons, cannons, drones & combat fire
        if (state.beams.isEmpty()) {
            seenBeamIds.clear()
        } else {
            for (b in state.beams) {
                if (!seenBeamIds.add(b.id)) continue
                if (b.isMining || nowMs - lastWeaponMs < 95L) continue

                when {
                    b.id.startsWith("wpn_") -> {
                        var clip = SfxMixerEngine.CLIP_LASER
                        var gain = 0.72f
                        val slotIdx = b.id.substring(4).toIntOrNull()
                        if (slotIdx != null) {
                            val mod = state.modules.firstOrNull { it.slotIndex == slotIdx }
                            val defId = mod?.moduleId.orEmpty()
                            when {
                                defId.contains("rail", ignoreCase = true) -> {
                                    clip = SfxMixerEngine.CLIP_RAILGUN
                                    gain = 0.85f
                                }
                                defId.contains("tachyon", ignoreCase = true) -> {
                                    clip = SfxMixerEngine.CLIP_TACHYON
                                    gain = 0.94f
                                }
                            }
                        }
                        sfxMixer.playOneShot(clip, gain = gain, priority = 6)
                        lastWeaponMs = nowMs
                    }
                    b.id.startsWith("nova_") -> {
                        sfxMixer.playOneShot(SfxMixerEngine.CLIP_TACHYON, gain = 0.90f, priority = 6)
                        lastWeaponMs = nowMs
                    }
                    b.id.startsWith("drone_atk_") || b.id.startsWith("wm_drone_atk_") || b.id == "wingman_atk" -> {
                        sfxMixer.playOneShot(SfxMixerEngine.CLIP_LASER, gain = 0.45f, priority = 4)
                        lastWeaponMs = nowMs
                    }
                    b.id.startsWith("rat_") || b.id.startsWith("sentry_") || b.id.startsWith("pol_") ||
                        b.id.startsWith("gank_m_") || b.id.startsWith("war_g_") ||
                        b.id.startsWith("npc_kos_") || b.id == "station_def_gun" -> {
                        sfxMixer.playOneShot(SfxMixerEngine.CLIP_LASER, gain = 0.36f, priority = 3)
                        lastWeaponMs = nowMs
                    }
                }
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

        // 7. Ore hold full alert (triggers once on fill transition or full-hold mining log, 4s cooldown)
        val oreCap = state.oreHoldCapacityM3()
        val oreUsed = state.oreHoldUsedM3()
        val isOreHoldFull = oreCap > 0.0 && (oreUsed >= oreCap - 0.5 || oreUsed / oreCap >= 0.995)
        val latestOreFullLog = state.logs.firstOrNull {
            it.message.startsWith("Ore hold full", ignoreCase = true)
        }?.message
        if (!oreHoldInitialized) {
            oreHoldInitialized = true
            wasOreHoldFull = isOreHoldFull
            lastOreFullLogMsg = latestOreFullLog
        } else {
            val becameFull = isOreHoldFull && !wasOreHoldFull && inSpace
            val newFullLog = latestOreFullLog != null && latestOreFullLog != lastOreFullLogMsg
            wasOreHoldFull = isOreHoldFull
            if (latestOreFullLog != null) lastOreFullLogMsg = latestOreFullLog

            if ((becameFull || newFullLog) && nowMs - lastOreFullMs >= 4000L) {
                sfxMixer.playOneShot(SfxMixerEngine.CLIP_ORE_HOLD_FULL, gain = 0.92f, priority = 9)
                lastOreFullMs = nowMs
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
