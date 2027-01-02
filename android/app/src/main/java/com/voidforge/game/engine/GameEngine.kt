package com.voidforge.game.engine

import com.voidforge.game.model.*
import kotlinx.coroutines.*
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.updateAndGet
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.util.UUID
import kotlin.math.*
import kotlin.random.Random

class GameEngine(private val saveManager: SaveStorage) {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
    private val _liveState = MutableStateFlow(GameState())
    val liveState: GameState get() = _liveState.value
    private val _state = MutableStateFlow(GameState())
    val state: StateFlow<GameState> = _state.asStateFlow()

    private var simJob: Job? = null
    private var pendingWarpSite: WarpSite? = null
    private var pendingWarpLandingRangeKm: Float = 0f
    private var pendingJumpSystemId: String? = null
    private var pendingAutoJumpAfterWarp: String? = null
    private var pendingAutoDockOnWarp: Boolean = false
    private var tickCounter = 0L
    private var lastAutoSaveMs = System.currentTimeMillis()
    @Volatile private var hasUnsavedProgress = false
    @Volatile private var initialSyncDone = false
    private var droneAttackTimer = 0f
    private var offlineCheckTimer = 0f
    private var beltRatRespawnTimer = 0f
    private var sentryFireTimer = 0f
    private var ratBeamTimer = 0f
    private var ratBeamSlot = 0
    private var npcProvocationLevel = 0
    private var ambientGankTimer = 210f
    private var oreFieldsUntilSpyAmbush = Random.nextInt(3, 6) // 3 to 5 safe ore fields before spy + gank ambush
    private var spyAmbushPhase = 0 // 0=idle, 1=armed, 2=spy warping in, 3=spy watching (30s), 4=spy warping out, 5=gank countdown (30s)
    private var spyAmbushTimer = 0f
    private var spyAmbushSiteId: String? = null
    private var spyChatSent = false
    private var allyCleanupTimer = 0f
    private var npcMinerBeamTimer = 0f
    private var npcWarpInSfxCounter = 0
    private var allyHelpActive = false
    private var allyReinforceTimer = 0f
    private var allyReinforceWavesSpawned = 0
    private var stationWarActive = false
    private var stationWarSiteId: String? = null
    private var stationWarReinforceTimer = 0f
    private var wingmanLastSiteId: String? = null
    private var wingmanWarpDelay = 0f
    private var wingmanTargetRockId: String? = null
    private var wingmanScatterMode = false
    private var wingmanFollowMode = false
    private var wingmanKeepDistanceMode = false
    private var wingmanPassiveMode = false
    private var wingmanDroneTimer = 0f
    private var wingmanRepairTimer = 0f
    private var wingmanMoonScoutTimer = 0f
    private var wingmanMineTimer = 0f
    private var npcWarpOutSfxCounter = 0
    private var minerUnderAttackRewardPending = false
    private val attackedFriendlyIds = mutableSetOf<String>()
    private var warnedPoliceRegion: String? = null
    private var escalatedPoliceSiteId: String? = null
    private var warnedGateTargetSystemId: String? = null
    private var warnedGateExpiresAtMs: Long = 0L
    private var lastUiPublishNs = 0L
    private val syncMutex = Mutex()
    private var pendingSyncJob: Job? = null
    private val gameJolt = GameJoltClient()
    private var trophyEvalTimer = 0f
    private var gameJoltPingTimer = 0f
    private var gameJoltScoreSyncTimer = 0f
    private var trophyToastTtl = 0f
    private val trophyToastQueue = ArrayDeque<Pair<String, TrophyDifficulty>>()

    private inline fun updateAction(crossinline transform: (GameState) -> GameState) {
        val next = _liveState.updateAndGet { transform(it) }
        _state.value = next
    }

    private inline fun updateAndPersist(crossinline transform: (GameState) -> GameState) {
        val now = System.currentTimeMillis()
        var changed = false
        val next = _liveState.updateAndGet { cur ->
            val updated = transform(cur)
            if (updated == cur) cur else {
                changed = true
                updated.copy(saveUpdatedAtMs = now)
            }
        }
        _state.value = next
        if (changed) {
            lastAutoSaveMs = now
            hasUnsavedProgress = false
            saveManager.save(next)
            scheduleCloudPush(debounceMs = 1_500L)
        }
    }

    init {
        val loaded = saveManager.load()
        val initial = loaded ?: GameState(
            settings = GameSettings(
                deviceId = "dev_" + UUID.randomUUID().toString().replace("-", "").take(10)
            )
        )
        val hydrated = hydrateShipAndSystem(initial, warpToBeltOnFreshStart = (loaded == null))
        val s = hydrated
        val migratedSkills = if (s.ownedShipIds.size > 1 || s.activeShipId != "corvette_drifter" || s.wealth.lifetimeMiningCr > 0) {
            val patched = s.skillLevels.toMutableMap()
            for (ownedId in s.ownedShipIds) {
                val ownedShip = GameCatalog.shipById[ownedId] ?: continue
                if (ownedId != "corvette_drifter" && ownedId != "barge_frostbite" && (patched[ownedShip.requiredPilotingSkill] ?: 0) < 1) {
                    patched[ownedShip.requiredPilotingSkill] = 1
                }
            }
            patched.toMap()
        } else s.skillLevels
        val ensuredOwned = s.ownedShipIds + "barge_frostbite" + "corvette_drifter"
        val ensuredFittings = if ("barge_frostbite" !in s.shipFittings) {
            s.shipFittings + ("barge_frostbite" to GameCatalog.shipById["barge_frostbite"]!!.defaultModules)
        } else s.shipFittings
        var initialState = processOfflineProgress(
            s.copy(ownedShipIds = ensuredOwned, shipFittings = ensuredFittings, skillLevels = migratedSkills),
            isResumeFromOffline = (loaded != null)
        )
        val (withVeteran, veteranGranted) = applyReturningPlayerRewards(initialState)
        initialState = withVeteran
        if (veteranGranted) {
            saveManager.save(initialState)
        }
        if (initialState.settings.syncServerUrl.isNotBlank()) {
            initialState = initialState.copy(
                syncStatusText = "Configured (rev #${initialState.syncRevision})"
            )
        }
        _liveState.value = initialState
        _state.value = initialState
        startLoop()
        if (initialState.settings.syncServerUrl.isNotBlank() && initialState.settings.autoSyncEnabled) {
            initialSyncDone = false
            syncOnResume()
        } else {
            initialSyncDone = true
        }
    }

    private fun buildInitialModules(fitting: List<String>): List<FittedModuleState> {
        return fitting.mapIndexed { idx, modId ->
            val cat = GameCatalog.moduleById[modId]?.category
            FittedModuleState(idx, modId, active = (cat == ModuleCategory.SHIELD_BOOSTER || cat == ModuleCategory.AUTO_LOOT || cat == ModuleCategory.SECTOR_CLAIM_LINK))
        }
    }

    private fun hydrateShipAndSystem(base: GameState, warpToBeltOnFreshStart: Boolean): GameState {
        val ship = base.activeShip
        val fitting = base.shipFittings[ship.id] ?: ship.defaultModules
        val modules = buildInitialModules(fitting).toMutableList()
        val shieldBonus = 1f + ((base.skillLevels[SkillType.SHIELD_OPS] ?: 1) - 1) * 0.08f
        val armorBonus = 1f + ((base.skillLevels[SkillType.ARMOR_OPS] ?: 1) - 1) * 0.08f
        val capBonus = 1f + ((base.skillLevels[SkillType.CAPACITOR] ?: 1) - 1) * 0.08f
        val sites = generateSitesForSystem(base.currentSystem, base.conqueredSystems[base.currentSystemId], base.discoveredSiteIds)

        // Restore the ship's last site & position on reload (so AFK miners stay right in the asteroid belt!)
        val stationSite = sites.firstOrNull { it.type == WarpSiteType.STATION } ?: sites.first()
        val restoredSite = if (!warpToBeltOnFreshStart && base.currentSiteId.isNotBlank()) {
            sites.firstOrNull { it.id == base.currentSiteId } ?: stationSite
        } else {
            stationSite
        }
        val entities = generateEntitiesForSite(base.currentSystem, restoredSite, base.conqueredSystems[base.currentSystemId])
        val isStation = restoredSite.type == WarpSiteType.STATION
        val isBelt = restoredSite.type == WarpSiteType.ASTEROID_BELT
        val restoredDocked = (warpToBeltOnFreshStart && isStation) || (!warpToBeltOnFreshStart && base.flightMode == FlightMode.DOCKED && isStation)
        val restoredMode = if (restoredDocked) FlightMode.DOCKED else FlightMode.IDLE
        val restoredX = if (!warpToBeltOnFreshStart && !isStation) base.shipX.coerceIn(-600f, 600f) else 0f
        val restoredY = if (!warpToBeltOnFreshStart && !isStation) base.shipY.coerceIn(-150f, 150f) else 0f
        val restoredZ = if (!warpToBeltOnFreshStart && !isStation) base.shipZ.coerceIn(-600f, 600f) else 4.5f
        val dronesOut = if (warpToBeltOnFreshStart) ship.droneBandwidth > 0 else (base.dronesDeployed && ship.droneBandwidth > 0)

        var selectedId: String? = null
        val lockedIds = mutableListOf<String>()
        if (isBelt) {
            val nearestRock = entities
                .filter { it.type == EntityType.ASTEROID }
                .minByOrNull { hypot(it.x - restoredX, it.z - restoredZ) }
            if (nearestRock != null) {
                selectedId = nearestRock.id
                lockedIds.add(nearestRock.id)
                if (base.afkMiningActive || base.hasMiningModuleFitted()) {
                    for (i in modules.indices) {
                        val cat = GameCatalog.moduleById[modules[i].moduleId]?.category
                        if (cat == ModuleCategory.MINING_LASER || cat == ModuleCategory.STRIP_MINER) {
                            modules[i] = modules[i].copy(active = true, targetEntityId = nearestRock.id)
                        }
                    }
                }
            }
        }

        val welcomeMsg = when {
            restoredDocked -> "Docked inside ${restoredSite.name} (${base.currentSystem.name} ${formatSec(base.currentSystem.security)})."
            isBelt -> "Resumed in ${restoredSite.name} (${base.currentSystem.name} ${formatSec(base.currentSystem.security)}) â€” mining & drone guard active!"
            else -> "Welcome to Voidforge. Undocked inside ${restoredSite.name} Safe Tether (${base.currentSystem.name} ${formatSec(base.currentSystem.security)})."
        }

        return base.copy(
            modules = modules,
            dronesDeployed = dronesOut,
            maxShield = ship.maxShield * shieldBonus,
            shield = ship.maxShield * shieldBonus,
            maxArmor = ship.maxArmor * armorBonus,
            armor = ship.maxArmor * armorBonus,
            maxHull = ship.maxHull,
            hull = ship.maxHull,
            maxCapacitor = ship.maxCap * capBonus,
            capacitor = ship.maxCap * capBonus,
            warpSites = sites,
            currentSiteId = restoredSite.id,
            currentSiteName = restoredSite.name,
            entities = entities,
            selectedEntityId = selectedId,
            lockedEntityIds = lockedIds,
            flightMode = restoredMode,
            activeOverlay = if (restoredDocked) ActiveOverlay.STATION else ActiveOverlay.NONE,
            shipX = restoredX,
            shipY = restoredY,
            shipZ = if (isStation && !restoredDocked) {
                val st = entities.firstOrNull { it.type == EntityType.STATION }
                if (st != null && hypot(restoredX - st.x, restoredZ - st.z) < 37.5f) st.z + 37.5f else restoredZ
            } else restoredZ,
            shipYaw = if (!warpToBeltOnFreshStart && !isStation) base.shipYaw else 0f,
            isInCitadelTether = isStation && !restoredDocked,
            logs = listOf(
                CombatLogEntry(
                    System.currentTimeMillis(),
                    welcomeMsg,
                    0xFF22C55E
                )
            )
        )
    }

    private fun processOfflineProgress(state: GameState, isResumeFromOffline: Boolean = false): GameState {
        val now = System.currentTimeMillis()
        var s = state

        // 1. Offline / Live Multi-Skill Training (up to 5 concurrent slots)
        val completedSkillNames = mutableListOf<String>()
        if (s.activeTrainings.isNotEmpty()) {
            val newSkills = s.skillLevels.toMutableMap()
            val remaining = mutableListOf<SkillTrainingState>()
            var logs = s.logs
            for (tr in s.activeTrainings) {
                if (now >= tr.endsAtMs) {
                    newSkills[tr.skill] = tr.targetLevel.coerceIn(1, 5)
                    completedSkillNames.add("${tr.skill.displayName} Lv ${tr.targetLevel}")
                    logs = appendLog(logs, "Skill completed: ${tr.skill.displayName} Lv ${tr.targetLevel}!", 0xFF22C55E)
                } else {
                    remaining.add(tr)
                }
            }
            if (completedSkillNames.isNotEmpty()) {
                s = s.copy(skillLevels = newSkills, activeTrainings = remaining, logs = logs)
            }
        }

        // 2. Offline / Live Manufacturing Jobs completion
        var jobsCompletedNow = 0
        if (s.manufacturingJobs.any { !it.completed && now >= it.endsAtMs }) {
            var logs = s.logs
            val updatedJobs = s.manufacturingJobs.map { job ->
                if (!job.completed && now >= job.endsAtMs) {
                    jobsCompletedNow++
                    val recipeName = ManufacturingCatalog.recipeById[job.recipeId]?.name ?: job.recipeId
                    logs = appendLog(logs, "Manufacturing ready: ${job.quantity}x $recipeName! Deliver at Station.", 0xFF22C55E)
                    job.copy(completed = true)
                } else job
            }
            s = s.copy(manufacturingJobs = updatedJobs, logs = logs)
        }

        // 2a. Automated Titan Freighter haul completion
        val activeHaul = s.activeFreighterHaul
        if (activeHaul != null && now >= activeHaul.endsAtMs) {
            s = completeFreighterHaulInternal(s)
        }

        // 2b. Auto-Train Skill Plan (pulls credits only when credits >= skillReserveCredits + cost)
        if (s.settings.autoTrainSkills && s.activeTrainings.size < s.maxConcurrentSkillTrainings()) {
            val trainings = s.activeTrainings.toMutableList()
            var curCredits = s.credits
            var autoLogs = s.logs
            val reserve = s.settings.skillReserveCredits.coerceIn(0L, 9_000_000_000L)
            while (trainings.size < s.maxConcurrentSkillTrainings()) {
                val nextSkill = SkillType.progressiveOrder
                    .map { sk -> sk to (s.skillLevels[sk] ?: 0) }
                    .filter { (sk, lvl) -> lvl < 5 && trainings.none { it.skill == sk } }
                    .minByOrNull { it.second } ?: break
                val (sk, curLvl) = nextSkill
                val targetLvl = curLvl + 1
                val cost = sk.trainingCost(targetLvl)
                if (curCredits < reserve + cost) break
                curCredits -= cost
                val durSec = sk.trainingDurationSec(curLvl)
                trainings.add(SkillTrainingState(sk, targetLvl, now + durSec * 1000L))
                autoLogs = appendLog(autoLogs, "Auto-Train started ${sk.displayName} Lv.$targetLvl (-${formatCr(cost)}, kept ${formatCr(reserve)} reserve).", 0xFF38BDF8)
            }
            if (trainings.size != s.activeTrainings.size) {
                s = s.copy(credits = curCredits, activeTrainings = trainings, logs = autoLogs)
            }
        }

        // 3. Offline / Live Moon Extraction (Base yield rate reduced to 25%)
        val moonSkill = (s.skillLevels[SkillType.MOON_HARVESTING] ?: 0)
        var totalMoonGained = 0
        val newlyFullMoons = mutableListOf<String>()
        val updatedExtractors = s.moonExtractors.mapValues { (_, ex) ->
            val elapsedSec = ((now - ex.lastTickMs) / 1000L).coerceIn(0L, 86_400L)
            val ratePerMin = (0.55 * ex.richness * (1.0 + (ex.level - 1) * 0.45) * (1.0 + (maxOf(1, moonSkill) - 1) * 0.12))
            val gained = ((elapsedSec / 60.0) * ratePerMin).toInt()
            if (gained > 0) {
                val wasFull = ex.maxStorageUnits > 0 && ex.storedUnits >= ex.maxStorageUnits
                val nextStored = (ex.storedUnits + gained).coerceAtMost(ex.maxStorageUnits)
                val actualAdded = nextStored - ex.storedUnits
                totalMoonGained += actualAdded.coerceAtLeast(0)
                if (!wasFull && ex.maxStorageUnits > 0 && nextStored >= ex.maxStorageUnits) {
                    newlyFullMoons.add("${ex.moonName} ($nextStored/${ex.maxStorageUnits} units)")
                }
                ex.copy(
                    storedUnits = nextStored,
                    lastTickMs = now
                )
            } else ex
        }
        var nextLogs = s.logs
        var nextToast = s.statusToast
        for (mName in newlyFullMoons) {
            nextLogs = appendLog(nextLogs, "Moon Extractor FULL on $mName â€” ready to collect!", 0xFF22C55E)
            nextToast = "Moon Extractor FULL: $mName"
        }
        s = s.copy(moonExtractors = updatedExtractors, logs = nextLogs, statusToast = nextToast)

        // 4. Offline / Live Sovereignty Tax
        val sovSkill = (s.skillLevels[SkillType.SOVEREIGNTY] ?: 1)
        var taxGained = 0L
        val updatedSov = s.conqueredSystems.mapValues { (_, cs) ->
            val elapsedMin = ((now - cs.lastTaxMs) / 60_000L).coerceIn(0L, 1_440L)
            if (elapsedMin > 0L) {
                val baseTaxPerMin = 420L + cs.oreUpgradeLevel * 240L + cs.anomalyUpgradeLevel * 320L + (if (cs.hasOutpost) 350L else 0L)
                val earned = (baseTaxPerMin * elapsedMin * (1.0 + (sovSkill - 1) * 0.15)).toLong()
                taxGained += earned
                cs.copy(lastTaxMs = now)
            } else cs
        }
        if (taxGained > 0L) {
            s = s.copy(
                credits = s.credits + taxGained,
                conqueredSystems = updatedSov,
                wealth = s.wealth.copy(
                    lifetimeConquestCr = s.wealth.lifetimeConquestCr + taxGained,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + taxGained
                ),
                logs = appendLog(s.logs, "Sovereignty taxes collected: +${formatCr(taxGained)}", 0xFFFAAD3F)
            )
        }

        // 5. Offline AFK Belt Mining (pure wall-clock elapsed delta â€” zero background process!)
        val elapsedOfflineSec = if (isResumeFromOffline && s.lastActiveAtMs > 0L) {
            ((now - s.lastActiveAtMs) / 1000L).coerceIn(0L, 86_400L)
        } else 0L

        var minedM3Total = 0.0
        var minedSummary: String? = null
        var ratsRepelled = 0
        var ratBounties = 0L
        var retreatedToCitadel = false
        var retreatReason: String? = null

        val inBelt = s.currentSiteId.startsWith("belt_") && s.flightMode != FlightMode.DOCKED
        if (isResumeFromOffline && elapsedOfflineSec >= 30L && inBelt && s.hasMiningModuleFitted()) {
            val defense = s.beltAfkDefensePower()
            val threat = s.beltAfkThreatRequired()
            val sec = s.currentSystem.security
            if ((!s.dronesDeployed && sec < 0.9) || defense < threat) {
                // Emergency warp back to Citadel Safe Tether so offline rats never unfairly destroy the ship
                val stationSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION }
                if (stationSite != null) {
                    val stationEntities = generateEntitiesForSite(s.currentSystem, stationSite, s.conqueredSystems[s.currentSystemId])
                    retreatedToCitadel = true
                    retreatReason = if (!s.dronesDeployed) {
                        "Drones were recalled â€” ship retreated to ${stationSite.name} Safe Tether."
                    } else {
                        "Belt pirate threat (${threat.toInt()}) exceeded drone/tank guard (${defense.toInt()}) â€” retreated to ${stationSite.name}."
                    }
                    s = s.copy(
                        currentSiteId = stationSite.id,
                        currentSiteName = stationSite.name,
                        entities = stationEntities,
                        selectedEntityId = null,
                        lockedEntityIds = emptyList(),
                        flightMode = FlightMode.IDLE,
                        shipX = 0f, shipY = 0f, shipZ = 4.5f,
                        isInCitadelTether = true,
                        afkMiningActive = false,
                        logs = appendLog(s.logs, "AFK Safety Retreat: $retreatReason", 0xFFFAAD3F)
                    )
                }
            } else {
                // Drones held off the belt pirates! Calculate offline ore yield & pirate bounties.
                val miningSkillMult = 1.0 + ((s.skillLevels[SkillType.MINING] ?: 1) - 1) * 0.10
                val stripSkillMult = 1.0 + ((s.skillLevels[SkillType.STRIP_MINING] ?: 1) - 1) * 0.12
                val droneSkillMult = 1.0 + ((s.skillLevels[SkillType.DRONE_OPS] ?: 1) - 1) * 0.10
                val passiveMiningMult = 1.0 + s.modules.sumOf { m ->
                    val d = GameCatalog.moduleById[m.moduleId]
                    if (d?.category == ModuleCategory.MINING_UPGRADE) d.powerValue.toDouble() else 0.0
                }
                val shipBonus = 1.0 + s.activeShip.miningBonusPct / 100.0
                var m3PerSec = 0.0
                for (m in s.modules) {
                    val def = GameCatalog.moduleById[m.moduleId] ?: continue
                    if (def.category == ModuleCategory.MINING_LASER || def.category == ModuleCategory.STRIP_MINER) {
                        val sk = if (def.category == ModuleCategory.STRIP_MINER) stripSkillMult else miningSkillMult
                        m3PerSec += (def.powerValue * shipBonus * sk * passiveMiningMult) / def.cycleSeconds.coerceAtLeast(1f)
                    }
                }
                // Drones spend ~80% of offline time mining and ~20% repelling belt rats
                if (s.dronesDeployed && s.activeShip.droneBandwidth > 0) {
                    m3PerSec += (5.0 * s.activeShip.droneBandwidth * droneSkillMult / 2.2) * 0.80
                }

                val freeM3 = (s.oreHoldCapacityM3() - s.oreHoldUsedM3()).coerceAtLeast(0.0)
                val targetM3 = (m3PerSec * elapsedOfflineSec).coerceAtMost(freeM3)
                val ores = s.currentSystem.availableOres()
                val nextHold = s.oreHold.toMutableMap()
                val addedParts = mutableListOf<String>()
                if (targetM3 > 0.5 && ores.isNotEmpty()) {
                    // Weight slightly toward richer ores in this system
                    val totalWeight = ores.indices.sumOf { (it + 1).toDouble() }
                    for ((idx, ore) in ores.withIndex()) {
                        val shareM3 = targetM3 * ((idx + 1).toDouble() / totalWeight)
                        val units = (shareM3 / ore.volumeM3).toInt()
                        if (units > 0) {
                            nextHold[ore] = (nextHold[ore] ?: 0) + units
                            minedM3Total += units * ore.volumeM3
                            addedParts.add("${units}u ${ore.displayName}")
                        }
                    }
                    minedSummary = addedParts.take(3).joinToString(", ")
                }

                // Belt NPC waves repelled by drones
                val waveIntervalSec = when {
                    sec <= -0.5 -> 120L
                    sec <= 0.0 -> 150L
                    sec <= 0.4 -> 180L
                    else -> 260L
                }
                val bountyPerRat = when {
                    sec <= -0.5 -> 58_000L
                    sec <= 0.0 -> 18_500L
                    sec <= 0.4 -> 5_400L
                    else -> 1_450L
                }
                ratsRepelled = (elapsedOfflineSec / waveIntervalSec).toInt().coerceIn(0, 120)
                ratBounties = ratsRepelled * bountyPerRat

                var logs = s.logs
                if (minedM3Total > 0.0) {
                    logs = appendLog(
                        logs,
                        "AFK Belt Mining (${formatDuration(elapsedOfflineSec)}): +${minedM3Total.toInt()} mÂ³ ($minedSummary)!",
                        0xFF22C55E
                    )
                }
                if (ratsRepelled > 0) {
                    logs = appendLog(
                        logs,
                        "Drones repelled $ratsRepelled belt pirates offline (+${formatCr(ratBounties)} bounties)!",
                        0xFF38BDF8
                    )
                }
                s = s.copy(
                    credits = s.credits + ratBounties,
                    oreHold = nextHold,
                    wealth = s.wealth.copy(
                        lifetimeRattingCr = s.wealth.lifetimeRattingCr + ratBounties,
                        sessionEarnedCr = s.wealth.sessionEarnedCr + ratBounties,
                        totalOreMinedM3 = s.wealth.totalOreMinedM3 + minedM3Total,
                        totalRatsDestroyed = s.wealth.totalRatsDestroyed + ratsRepelled
                    ),
                    logs = logs
                )
            }
        }

        if (isResumeFromOffline && elapsedOfflineSec >= 30L) {
            val anythingHappened = minedM3Total > 0.0 || ratsRepelled > 0 || retreatedToCitadel ||
                totalMoonGained > 0 || jobsCompletedNow > 0 || completedSkillNames.isNotEmpty() || taxGained > 0L
            if (anythingHappened) {
                s = s.copy(
                    offlineSummary = OfflineProgressSummary(
                        elapsedSeconds = elapsedOfflineSec,
                        minedOreM3 = minedM3Total,
                        minedOreSummary = minedSummary,
                        ratsRepelled = ratsRepelled,
                        ratBountiesCr = ratBounties,
                        retreatedToCitadel = retreatedToCitadel,
                        retreatReason = retreatReason,
                        moonOreUnits = totalMoonGained,
                        jobsCompleted = jobsCompletedNow,
                        skillsCompleted = completedSkillNames,
                        sovTaxCr = taxGained
                    )
                )
            }
        }

        s = tickShipLeasesAndForemen(s, now)
        return s.copy(lastActiveAtMs = now)
    }

    fun startLoop() {
        if (simJob?.isActive == true) return
        simJob = scope.launch {
            var lastNs = System.nanoTime()
            while (isActive) {
                val cur = _liveState.value
                val loopDelayMs = if (cur.flightMode == FlightMode.DOCKED || cur.activeOverlay != ActiveOverlay.NONE) 40L else 16L
                delay(loopDelayMs)
                val nowNs = System.nanoTime()
                val dt = ((nowNs - lastNs) / 1_000_000_000f).coerceIn(0.004f, 0.1f)
                lastNs = nowNs
                tick(dt, System.currentTimeMillis(), nowNs)
            }
        }
    }

    fun pauseAndSave() {
        val now = System.currentTimeMillis()
        val stamped = _liveState.updateAndGet {
            val isMiningInBelt = it.currentSiteId.startsWith("belt_") && it.flightMode != FlightMode.DOCKED && it.hasMiningModuleFitted()
            it.copy(
                saveUpdatedAtMs = if (hasUnsavedProgress || it.saveUpdatedAtMs == 0L || isMiningInBelt) now else it.saveUpdatedAtMs,
                lastActiveAtMs = now,
                afkMiningActive = isMiningInBelt
            )
        }
        _state.value = stamped
        lastAutoSaveMs = now
        val shouldSync = hasUnsavedProgress || stamped.lastSyncedAtMs == 0L
        hasUnsavedProgress = false
        saveManager.save(stamped)
        if (initialSyncDone && shouldSync && stamped.settings.syncServerUrl.isNotBlank() && stamped.settings.autoSyncEnabled) {
            scope.launch(Dispatchers.IO) { pushCurrentSaveInternal(force = false) }
        }
    }

    fun shutdown() {
        val now = System.currentTimeMillis()
        val stamped = _liveState.updateAndGet {
            val isMiningInBelt = it.currentSiteId.startsWith("belt_") && it.flightMode != FlightMode.DOCKED && it.hasMiningModuleFitted()
            it.copy(saveUpdatedAtMs = now, lastActiveAtMs = now, afkMiningActive = isMiningInBelt)
        }
        saveManager.save(stamped)
        simJob?.cancel()
        scope.cancel()
    }

    fun dismissOfflineSummary() {
        updateAction { it.copy(offlineSummary = null) }
    }

    private fun scheduleCloudPush(debounceMs: Long = 1_200L) {
        val cfg = _liveState.value.settings
        if (!initialSyncDone || cfg.syncServerUrl.isBlank() || !cfg.autoSyncEnabled) return
        pendingSyncJob?.cancel()
        pendingSyncJob = scope.launch(Dispatchers.IO) {
            delay(debounceMs)
            pushCurrentSaveInternal(force = false)
        }
    }

    fun syncOnResume() {
        val cfg = _liveState.value.settings
        if (cfg.syncServerUrl.isBlank() || !cfg.autoSyncEnabled) return
        scope.launch(Dispatchers.IO) {
            syncBidirectionalInternal(quietIfUnreachable = true)
        }
    }

    fun testSyncConnection() {
        val cfg = _liveState.value.settings
        if (cfg.syncServerUrl.isBlank()) {
            updateAction { it.copy(syncStatusText = "Enter server IP or hostname first") }
            return
        }
        scope.launch(Dispatchers.IO) {
            updateAction { it.copy(isSyncing = true, syncStatusText = "Testing connection...") }
            val res = CloudSyncClient.testHealth(cfg.syncServerUrl, cfg.syncKey)
            updateAction { s ->
                s.copy(
                    isSyncing = false,
                    syncStatusText = if (res.ok) "Connected (${res.latencyMs}ms)" else "Failed: ${res.message}",
                    logs = appendLog(
                        s.logs,
                        if (res.ok) "Sync server reachable (${res.latencyMs}ms)." else "Sync test failed: ${res.message}",
                        if (res.ok) 0xFF22C55E else 0xFFEF4444
                    )
                )
            }
        }
    }

    fun syncNow() {
        val cfg = _liveState.value.settings
        if (cfg.syncServerUrl.isBlank()) {
            updateAction { it.copy(syncStatusText = "Enter server IP or hostname first") }
            return
        }
        scope.launch(Dispatchers.IO) {
            syncBidirectionalInternal(quietIfUnreachable = false)
        }
    }

    fun uploadSaveToServer(force: Boolean = true) {
        val cfg = _liveState.value.settings
        if (cfg.syncServerUrl.isBlank()) {
            updateAction { it.copy(syncStatusText = "Enter server IP or hostname first") }
            return
        }
        scope.launch(Dispatchers.IO) {
            pushCurrentSaveInternal(force = force)
        }
    }

    fun downloadSaveFromServer() {
        val cfg = _liveState.value.settings
        if (cfg.syncServerUrl.isBlank()) {
            updateAction { it.copy(syncStatusText = "Enter server IP or hostname first") }
            return
        }
        scope.launch(Dispatchers.IO) {
            syncMutex.withLock {
                updateAction { it.copy(isSyncing = true, syncStatusText = "Downloading save...") }
                val remote = CloudSyncClient.fetchRemote(cfg.syncServerUrl, cfg.syncProfileId, cfg.syncKey)
                if (remote == null || remote.error != null) {
                    updateAction { s ->
                        s.copy(
                            isSyncing = false,
                            syncStatusText = "Download failed: ${remote?.error ?: "No response"}",
                            logs = appendLog(s.logs, "Cloud download failed: ${remote?.error ?: "No response"}", 0xFFEF4444)
                        )
                    }
                    return@withLock
                }
                if (!remote.exists || remote.stateJson == null) {
                    updateAction { s ->
                        s.copy(
                            isSyncing = false,
                            syncStatusText = "No save on server for '${CloudSyncClient.sanitizeProfileId(cfg.syncProfileId)}'",
                            logs = appendLog(s.logs, "No cloud save found on server yet.", 0xFFFAAD3F)
                        )
                    }
                    return@withLock
                }
                applyRemoteEnvelope(remote, preferRemoteDirectly = true)
            }
        }
    }

    private suspend fun syncBidirectionalInternal(quietIfUnreachable: Boolean) {
        syncMutex.withLock {
            val snapshot = _liveState.value
            val cfg = snapshot.settings
            if (cfg.syncServerUrl.isBlank()) return
            updateAction { it.copy(isSyncing = true, syncStatusText = "Checking server...") }

            val remote = CloudSyncClient.fetchRemote(cfg.syncServerUrl, cfg.syncProfileId, cfg.syncKey)
            if (remote == null || remote.error != null) {
                val err = remote?.error ?: "Unreachable"
                updateAction { s ->
                    s.copy(
                        isSyncing = false,
                        syncStatusText = "Offline ($err)",
                        logs = if (quietIfUnreachable) s.logs else appendLog(s.logs, "Cloud sync error: $err", 0xFFEF4444)
                    )
                }
                return
            }

            if (!remote.exists || remote.stateJson == null) {
                initialSyncDone = true
                if (SaveManager.hasMeaningfulProgress(snapshot)) {
                    pushCurrentSaveUnlocked(force = false)
                } else {
                    updateAction { it.copy(isSyncing = false, syncStatusText = "Connected (no remote save yet)") }
                }
                return
            }

            val localHasProgress = SaveManager.hasMeaningfulProgress(snapshot)
            val localScore = SaveManager.computeProgressScore(snapshot)
            val remoteAheadByRev = remote.revision > snapshot.syncRevision
            val remoteAheadByTime = remote.revision == snapshot.syncRevision &&
                remote.savedAtMs > snapshot.saveUpdatedAtMs + 1_500L
            val remoteMuchRicher = snapshot.syncRevision == 0 && remote.progressScore > localScore + 10_000L

            when {
                !localHasProgress && remote.progressScore > 5_000L -> applyRemoteEnvelope(remote, preferRemoteDirectly = true)
                remoteAheadByRev || remoteAheadByTime || remoteMuchRicher -> applyRemoteEnvelope(remote, preferRemoteDirectly = remoteAheadByRev)
                remote.revision == snapshot.syncRevision && !hasUnsavedProgress && snapshot.saveUpdatedAtMs <= remote.savedAtMs -> {
                    updateAction {
                        it.copy(
                            isSyncing = false,
                            syncRevision = remote.revision,
                            lastSyncedAtMs = System.currentTimeMillis(),
                            syncStatusText = "Up to date (rev #${remote.revision})"
                        )
                    }
                }
                localHasProgress -> pushCurrentSaveUnlocked(force = false)
                else -> updateAction {
                    it.copy(
                        isSyncing = false,
                        syncRevision = remote.revision,
                        lastSyncedAtMs = System.currentTimeMillis(),
                        syncStatusText = "Up to date (rev #${remote.revision})"
                    )
                }
            }
            initialSyncDone = true
        }
    }

    private suspend fun pushCurrentSaveInternal(force: Boolean) {
        syncMutex.withLock {
            pushCurrentSaveUnlocked(force)
        }
    }

    private fun pushCurrentSaveUnlocked(force: Boolean) {
        val snapshot = _liveState.value
        val cfg = snapshot.settings
        if (cfg.syncServerUrl.isBlank()) return
        if (!force && !SaveManager.hasMeaningfulProgress(snapshot) && snapshot.syncRevision == 0) {
            updateAction { it.copy(isSyncing = false, syncStatusText = "Ready (local starter untouched)") }
            return
        }

        updateAction { it.copy(isSyncing = true, syncStatusText = "Uploading save...") }
        val stampedMs = if (snapshot.saveUpdatedAtMs > 0L) snapshot.saveUpdatedAtMs else System.currentTimeMillis()
        val json = SaveManager.serializeToJson(snapshot, includeSettings = false)
        val res = CloudSyncClient.uploadSave(
            rawUrl = cfg.syncServerUrl,
            profileId = cfg.syncProfileId,
            syncKey = cfg.syncKey,
            deviceId = cfg.deviceId.ifBlank { "device" },
            baseRevision = snapshot.syncRevision,
            savedAtMs = stampedMs,
            stateJson = json,
            force = force
        )
        if (res.ok) {
            val now = System.currentTimeMillis()
            val updated = _liveState.updateAndGet { s ->
                s.copy(
                    isSyncing = false,
                    syncRevision = res.revision,
                    saveUpdatedAtMs = stampedMs,
                    lastSyncedAtMs = now,
                    syncStatusText = "Synced rev #${res.revision}"
                )
            }
            _state.value = updated
            saveManager.save(updated)
        } else if (res.serverEnvelope != null && res.conflictReason != null) {
            // Server blocked stale, starter, or regression overwrite â€” pull latest server save automatically
            val serverEnv = res.serverEnvelope
            if (serverEnv.stateJson != null && (
                    serverEnv.revision > snapshot.syncRevision ||
                    res.conflictReason == "stale_revision" ||
                    res.conflictReason == "progress_regression_blocked" ||
                    !SaveManager.hasMeaningfulProgress(snapshot)
                )
            ) {
                applyRemoteEnvelope(
                    serverEnv,
                    preferRemoteDirectly = serverEnv.revision > snapshot.syncRevision || res.conflictReason == "stale_revision"
                )
            } else {
                updateAction { s ->
                    s.copy(
                        isSyncing = false,
                        syncStatusText = "Conflict (${res.conflictReason}) â€” server rev #${serverEnv.revision}",
                        logs = appendLog(s.logs, "Sync conflict (${res.conflictReason}). Tap UPLOAD or LOAD in Settings.", 0xFFFAAD3F)
                    )
                }
            }
        } else {
            updateAction { s ->
                s.copy(
                    isSyncing = false,
                    syncStatusText = "Sync failed: ${res.error ?: "Unknown error"}"
                )
            }
        }
    }

    private fun applyRemoteEnvelope(remote: RemoteSaveEnvelope, preferRemoteDirectly: Boolean = false) {
        val stateObj = remote.stateJson ?: return
        val parsed = SaveManager.deserializeFromJson(stateObj) ?: return
        val current = _liveState.value
        val now = System.currentTimeMillis()

        // 1. Calculate offline progress on the remote save up to current time
        val remoteHydrated = hydrateShipAndSystem(
            parsed.copy(syncRevision = maxOf(parsed.syncRevision, remote.revision)),
            warpToBeltOnFreshStart = false
        )
        val remoteProcessed = processOfflineProgress(remoteHydrated, isResumeFromOffline = true)

        // 2. When remote is strictly newer by revision (or explicitly downloaded), adopt it directly so stale autosaves never revert ship/system/spending.
        val adoptDirectly = preferRemoteDirectly || remote.revision > current.syncRevision
        val merged = if (adoptDirectly) {
            remoteProcessed.copy(
                unlockedTrophyIds = current.unlockedTrophyIds + remoteProcessed.unlockedTrophyIds,
                settings = current.settings,
                activeOverlay = current.activeOverlay,
                saveUpdatedAtMs = if (remote.savedAtMs > 0L) remote.savedAtMs else now,
                syncRevision = remote.revision,
                lastSyncedAtMs = now,
                isSyncing = false,
                syncStatusText = "Synced rev #${remote.revision}"
            )
        } else {
            SaveManager.mergeStates(current, remoteProcessed).copy(
                settings = current.settings,
                activeOverlay = current.activeOverlay,
                saveUpdatedAtMs = now,
                syncRevision = maxOf(remote.revision, current.syncRevision),
                lastSyncedAtMs = now,
                isSyncing = false,
                syncStatusText = "Synced rev #${maxOf(remote.revision, current.syncRevision)}"
            )
        }
        val preserveActiveFlight = !adoptDirectly &&
            current.flightMode != FlightMode.DOCKED &&
            merged.currentSystemId == current.currentSystemId
        val finalHydrated = hydrateShipAndSystem(merged, warpToBeltOnFreshStart = false)
        val flightPreserved = if (preserveActiveFlight) {
            finalHydrated.copy(
                currentSiteId = current.currentSiteId,
                currentSiteName = current.currentSiteName,
                entities = current.entities,
                flightMode = current.flightMode,
                shipX = current.shipX,
                shipY = current.shipY,
                shipZ = current.shipZ,
                shipYaw = current.shipYaw,
                shipSpeedMs = current.shipSpeedMs,
                isInCitadelTether = current.isInCitadelTether,
                alignProgress = current.alignProgress,
                warpProgress = current.warpProgress,
                warpDistanceTotalAu = current.warpDistanceTotalAu,
                warpDistanceRemainingAu = current.warpDistanceRemainingAu,
                warpCurrentSpeedAu = current.warpCurrentSpeedAu,
                warpTargetSiteName = current.warpTargetSiteName,
                jumpProgress = current.jumpProgress,
                jumpTargetSystemName = current.jumpTargetSystemName,
                autoDockOnArrival = current.autoDockOnArrival,
                lockedEntityIds = current.lockedEntityIds,
                selectedEntityId = current.selectedEntityId
            )
        } else {
            finalHydrated
        }
        val resolvedOverlay = when {
            current.activeOverlay == ActiveOverlay.STATION && flightPreserved.flightMode != FlightMode.DOCKED -> ActiveOverlay.NONE
            current.activeOverlay == ActiveOverlay.NONE && flightPreserved.flightMode == FlightMode.DOCKED -> ActiveOverlay.STATION
            else -> current.activeOverlay
        }
        val finalState = flightPreserved.copy(
            activeOverlay = resolvedOverlay,
            logs = appendLog(
                flightPreserved.logs,
                if (adoptDirectly)
                    "Cloud sync loaded rev #${remote.revision} (${flightPreserved.currentSystem.name})."
                else
                    "Cloud sync merged rev #${remote.revision} (${flightPreserved.currentSystem.name}).",
                0xFF38BDF8
            )
        )
        _liveState.value = finalState
        _state.value = finalState
        hasUnsavedProgress = !adoptDirectly
        lastAutoSaveMs = now
        initialSyncDone = true
        saveManager.save(finalState)

        // 3. Only push back to server when we actually merged diverged states
        if (!adoptDirectly) {
            scope.launch(Dispatchers.IO) {
                pushCurrentSaveInternal(force = true)
            }
        }
    }

    private class TickCtx(
        val entities: MutableList<SpaceEntity>,
        val beams: MutableList<ActiveBeamVfx>,
        val explosions: MutableList<ExplosionVfx>,
        val floatingTexts: MutableList<FloatingTextVfx>,
        val missiles: MutableList<MissileVfx>,
        val oreHold: MutableMap<OreType, Int>,
        val lootHold: MutableMap<LootItemType, Int>,
        var lockedIds: MutableList<String>,
        var logs: List<CombatLogEntry>,
        var credits: Long,
        var wealth: WealthStats,
        var conqueredSystems: Map<String, ConqueredSystemState>,
        var regionStandings: Map<String, Int>,
        var shipX: Float,
        var shipY: Float,
        var shipZ: Float,
        var shipYaw: Float,
        var shipSpeed: Float,
        var nextCap: Float,
        var nextShield: Float,
        var nextArmor: Float,
        var nextHull: Float,
        var cameraShake: Float,
        var selectedId: String?,
        var cloakSec: Float,
        val isCloaked: Boolean,
        val bastionActive: Boolean,
        var inTether: Boolean,
        val updatedModules: List<FittedModuleState>,
        var nextPlayerPaintedTimer: Float,
        var nextPlayerPaintedStrength: Float,
        var nextPlayerDisruptedTimer: Float,
        var nextPlayerDisruptStrength: Float,
        var nextPlayerJammedTimer: Float,
        var nextPlayerEcmImmunityTimer: Float,
        var nextPlayerEccmTimer: Float,
        val passiveMiningMult: Float,
        val miningSkillMult: Float,
        val stripSkillMult: Float,
        val maxSpeed: Float
    ) {
        fun addFloatText(x: Float, y: Float, z: Float, text: String, r: Float, g: Float, b: Float, isCrit: Boolean = false, isPlayerHit: Boolean = false, maxAge: Float = 1.05f) {
            if (floatingTexts.size >= 24) floatingTexts.removeAt(0)
            val jx = (Random.nextFloat() - 0.5f) * 1.1f
            val jy = Random.nextFloat() * 0.6f
            val jz = (Random.nextFloat() - 0.5f) * 1.1f
            floatingTexts.add(FloatingTextVfx(x + jx, y + jy, z + jz, text, r, g, b, 0f, maxAge, isCrit, isPlayerHit))
        }
        fun addShake(amount: Float) {
            cameraShake = max(cameraShake, amount).coerceAtMost(0.45f)
        }
    }

    private fun tickTimersAndVfx(current: GameState, dt: Float, now: Long): GameState {
        var s = current
        // Passive timers every ~5 seconds
        offlineCheckTimer += dt
        if (offlineCheckTimer >= 5.0f) {
            offlineCheckTimer = 0f
            s = processOfflineProgress(s, isResumeFromOffline = false)
        }

        if (trophyToastTtl > 0f) {
            trophyToastTtl -= dt
            if (trophyToastTtl <= 0f) {
                val nextToast = trophyToastQueue.removeFirstOrNull()
                s = if (nextToast != null) {
                    trophyToastTtl = 4.5f
                    s.copy(trophyToastTitle = nextToast.first, trophyToastDifficulty = nextToast.second)
                } else {
                    s.copy(trophyToastTitle = null)
                }
            }
        } else if (trophyToastQueue.isNotEmpty()) {
            val nextToast = trophyToastQueue.removeFirst()
            trophyToastTtl = 4.5f
            s = s.copy(trophyToastTitle = nextToast.first, trophyToastDifficulty = nextToast.second)
        }

        trophyEvalTimer += dt
        if (trophyEvalTimer >= 2.0f) {
            trophyEvalTimer = 0f
            s = evaluateTrophies(s)
        }

        if (gameJolt.isAuthenticated) {
            gameJoltPingTimer += dt
            if (gameJoltPingTimer >= 30.0f) {
                gameJoltPingTimer = 0f
                scope.launch(Dispatchers.IO) { gameJolt.pingSession() }
            }
            gameJoltScoreSyncTimer += dt
            if (gameJoltScoreSyncTimer >= 60.0f) {
                gameJoltScoreSyncTimer = 0f
                syncGameJoltScores(force = false)
            }
        }

        // Smart timed autosave: only writes & syncs every 2 minutes if progression actually changed
        if (hasUnsavedProgress && now - lastAutoSaveMs >= 120_000L) {
            lastAutoSaveMs = now
            hasUnsavedProgress = false
            s = s.copy(saveUpdatedAtMs = now)
            saveManager.save(s)
            scheduleCloudPush(debounceMs = 1_500L)
        }

        // Decay scan wave
        if (s.movePingAge >= 0f) {
            val nextPing = s.movePingAge + dt
            s = s.copy(movePingAge = if (nextPing >= 1.25f) -1f else nextPing)
        }
        if (s.scanWaveProgress >= 0f) {
            val nextScan = s.scanWaveProgress + dt * 0.42f
            s = if (nextScan >= 1f) {
                revealHiddenStashes(s).copy(scanWaveProgress = -1f)
            } else {
                s.copy(scanWaveProgress = nextScan)
            }
        }

        // Decay VFX
        val nextBeams = s.beams.mapNotNull { b ->
            val rem = b.ttl - dt
            if (rem <= 0f) null else b.copy(ttl = rem)
        }
        val nextExplosions = s.explosions.mapNotNull { ex ->
            val age = ex.age + dt
            if (age >= ex.maxAge) null else ex.copy(age = age)
        }
        val nextFloatingTexts = s.floatingTexts.mapNotNull { ft ->
            val age = ft.age + dt
            if (age >= ft.maxAge) null else ft.copy(age = age)
        }
        val impactExplosions = mutableListOf<ExplosionVfx>()
        val nextMissiles = s.missiles.mapNotNull { ms ->
            val age = ms.age + dt
            val tgt = if (ms.targetEntityId != null) s.entities.firstOrNull { it.id == ms.targetEntityId } else null
            val ex = tgt?.x ?: ms.endX
            val ey = tgt?.y ?: ms.endY
            val ez = tgt?.z ?: ms.endZ
            if (age >= ms.flightDuration) {
                impactExplosions.add(ExplosionVfx(ex, ey, ez, 0.85f, ms.r, ms.g, ms.b, 0f, 0.34f))
                null
            } else {
                ms.copy(endX = ex, endY = ey, endZ = ez, age = age)
            }
        }
        val nextShake = (s.cameraShakeIntensity - dt * 2.8f).coerceAtLeast(0f)
        s = s.copy(
            beams = nextBeams,
            explosions = if (impactExplosions.isEmpty()) nextExplosions else nextExplosions + impactExplosions,
            floatingTexts = nextFloatingTexts,
            missiles = nextMissiles,
            cameraShakeIntensity = nextShake
        )

        if (s.flightMode == FlightMode.DOCKED) return s
        return s
    }

    private fun tickWarpAndTransit(s: GameState, dt: Float, maxSpeed: Float): GameState? {
        // Stage 1: ALIGNING to warp vector (disruptable by scramblers / bubbles!)
        if (s.flightMode == FlightMode.ALIGNING) {
            if (s.warpScrambleStrength > s.playerWarpStability() || s.inWarpBubble) {
                pendingWarpSite = null
                pendingAutoJumpAfterWarp = null
                pendingAutoDockOnWarp = false
                return s.copy(
                    flightMode = FlightMode.IDLE,
                    alignProgress = 0f,
                    warpTargetSiteName = null,
                    autoDockOnArrival = false,
                    autopilotActive = false,
                    dangerAlertText = if (s.inWarpBubble) "WARP BLOCKED BY INTERDICTION BUBBLE!" else "WARP SCRAMBLED BY TACKLER!",
                    logs = appendLog(s.logs, "Warp aborted! Enemy tackle/interdiction collapsed warp alignment!", 0xFFEF4444)
                )
            }
            val alignDur = s.activeShip.alignTimeSec.coerceIn(1.6f, 6.0f)
            val nextAlign = s.alignProgress + dt / alignDur
            val targetSpeed = maxSpeed * 0.78f
            val nextSpd = lerp(s.shipSpeedMs, targetSpeed, dt * 2.2f)
            val nextYaw = lerpAngle(s.shipYaw, atan2(0f - s.shipX, -20f - s.shipZ), dt * 2.5f)
            val move = (nextSpd / 100f) * dt
            val nx = s.shipX + sin(nextYaw) * move
            val nz = s.shipZ + cos(nextYaw) * move
            if (nextAlign >= 1f) {
                return s.copy(
                    flightMode = FlightMode.WARPING,
                    alignProgress = 1f,
                    warpProgress = 0f,
                    warpCurrentSpeedAu = 0.5f,
                    shipX = nx, shipZ = nz, shipYaw = nextYaw,
                    shipSpeedMs = s.activeShip.warpSpeedAu * 1_000_000f * 0.25f,
                    gateCloakRemainingSec = 0f,
                    isInCitadelTether = false,
                    dangerAlertText = null,
                    beams = emptyList(),
                    modules = s.modules.map { m ->
                        val cat = GameCatalog.moduleById[m.moduleId]?.category
                        val keepActive = cat == ModuleCategory.SHIELD_BOOSTER ||
                            cat == ModuleCategory.ARMOR_REPAIRER ||
                            cat == ModuleCategory.CAP_BATTERY ||
                            cat == ModuleCategory.AUTO_LOOT ||
                            cat == ModuleCategory.SECTOR_CLAIM_LINK ||
                            cat == ModuleCategory.ECCM_ARRAY
                        if (keepActive) m.copy(targetEntityId = null)
                        else m.copy(active = false, cycleProgress = 0f, targetEntityId = null)
                    }
                )
            }
            return s.copy(
                alignProgress = nextAlign,
                shipX = nx, shipZ = nz, shipYaw = nextYaw,
                shipSpeedMs = nextSpd,
                gateCloakRemainingSec = 0f
            )
        }

        // Stage 2: WARPING in-system (realistic AU distance scaling: 3.8s to 12.5s)
        if (s.flightMode == FlightMode.WARPING) {
            val totalAu = s.warpDistanceTotalAu.coerceAtLeast(2.0f)
            val totalSec = ((totalAu / s.activeShip.warpSpeedAu.coerceAtLeast(2.0f)) * 2.1f + 2.4f).coerceIn(3.8f, 12.5f)
            val nextProg = (s.warpProgress + dt / totalSec).coerceAtMost(1f)
            val bellCurve = sin(nextProg * PI.toFloat()).coerceAtLeast(0.15f)
            val curAuPerSec = s.activeShip.warpSpeedAu * bellCurve
            val remAu = (totalAu * (1f - nextProg)).coerceAtLeast(0f)
            if (nextProg >= 1f) {
                val dest = pendingWarpSite
                pendingWarpSite = null
                return arriveAtSite(s, dest)
            }
            return s.copy(
                warpProgress = nextProg,
                warpDistanceRemainingAu = remAu,
                warpCurrentSpeedAu = curAuPerSec,
                shipSpeedMs = curAuPerSec * 1_000_000f,
                isInCitadelTether = false
            )
        }

        // Stage 3: STARGATE HYPERSPACE JUMPING (3.2s transit)
        if (s.flightMode == FlightMode.JUMPING) {
            val nextJump = (s.jumpProgress + dt / 3.2f).coerceAtMost(1f)
            if (nextJump >= 1f) {
                val destId = pendingJumpSystemId
                pendingJumpSystemId = null
                return arriveThroughStargate(s, destId)
            }
            return s.copy(
                jumpProgress = nextJump,
                shipSpeedMs = 0f,
                isInCitadelTether = false
            )
        }

        return null
    }

    private fun tickDronesAndWorldSystems(s: GameState, ctx: TickCtx, dt: Float, now: Long) {
        // Drones assist (attack locked/nearby rats within 55 km OR mine selected/locked/nearest asteroid within 34 km every 2.0s)
        if (s.dronesDeployed && s.activeShip.droneBandwidth > 0 && !ctx.isCloaked &&
            s.flightMode != FlightMode.WARPING && s.flightMode != FlightMode.JUMPING) {
            droneAttackTimer += dt
            if (droneAttackTimer >= 2.0f) {
                droneAttackTimer = 0f
                val droneMult = 1f + ((s.skillLevels[SkillType.DRONE_OPS] ?: 1) - 1) * 0.10f
                val droneCombatRangeKm = 55f
                val droneMiningRangeKm = 34f
                fun droneDistKm(e: SpaceEntity): Float {
                    val dx = e.x - ctx.shipX
                    val dy = e.y - ctx.shipY
                    val dz = e.z - ctx.shipZ
                    return (sqrt(dx * dx + dy * dy + dz * dz) - e.radius).coerceAtLeast(0f)
                }
                fun isDroneHostile(e: SpaceEntity): Boolean =
                    e.type == EntityType.PIRATE_RAT || e.type == EntityType.WARP_BUBBLE

                val targetRat = ctx.entities
                    .firstOrNull { it.id == s.selectedEntityId && isDroneHostile(it) && droneDistKm(it) <= droneCombatRangeKm }
                    ?: ctx.entities
                        .filter { it.id in ctx.lockedIds && isDroneHostile(it) && droneDistKm(it) <= droneCombatRangeKm }
                        .minByOrNull { droneDistKm(it) }
                    ?: if (!s.isInCitadelTether && !ctx.isCloaked) {
                        ctx.entities
                            .filter { isDroneHostile(it) && droneDistKm(it) <= droneCombatRangeKm }
                            .minByOrNull { droneDistKm(it) }
                    } else null
                if (targetRat != null) {
                    val dmg = 28f * s.activeShip.droneBandwidth * droneMult
                    for (di in 0 until s.activeShip.droneBandwidth) {
                        ctx.beams.add(
                            ActiveBeamVfx(
                                id = "drone_atk_${di}_${tickCounter}",
                                fromX = ctx.shipX, fromY = ctx.shipY, fromZ = ctx.shipZ,
                                toX = targetRat.x, toY = targetRat.y, toZ = targetRat.z,
                                r = 0.22f, g = 0.85f, b = 0.95f, width = 1.0f, isMining = false, ttl = 0.35f
                            )
                        )
                    }
                    if ((targetRat.type == EntityType.NPC_MINER || targetRat.type == EntityType.NPC_ALLY) && attackedFriendlyIds.add(targetRat.id)) {
                        val (nextSt, nextLogs) = recordFriendlyCrime(s.currentSystem, ctx.regionStandings, ctx.entities, ctx.logs, ctx.shipX, ctx.shipY, ctx.shipZ, killed = false)
                        ctx.regionStandings = nextSt
                        ctx.logs = nextLogs
                    }
                    val killRes = applyDamageToRat(ctx.entities, targetRat.id, dmg, ctx.explosions, ctx.lockedIds, ctx.floatingTexts, ctx::addShake)
                    if (killRes != null) {
                        if (killRes.type == EntityType.NPC_MINER || killRes.type == EntityType.NPC_ALLY) {
                            val (nextSt, nextLogs) = recordFriendlyCrime(s.currentSystem, ctx.regionStandings, ctx.entities, ctx.logs, ctx.shipX, ctx.shipY, ctx.shipZ, killed = true)
                            ctx.regionStandings = nextSt
                            ctx.logs = nextLogs
                        }
                        if (killRes.type == EntityType.WARP_BUBBLE) {
                            ctx.logs = appendLog(ctx.logs, "Drones destroyed ${killRes.name}! Interdiction collapsed.", 0xFF22C55E)
                        } else {
                            var earned = killRes.bountyCr
                            ctx.logs = appendLog(ctx.logs, "Drones destroyed ${killRes.name}! +${formatCr(killRes.bountyCr)}", 0xFF22C55E)
                            if (s.currentSiteId.startsWith("anom_") && ctx.entities.none { it.type == EntityType.PIRATE_RAT }) {
                                val siteTier = s.warpSites.firstOrNull { it.id == s.currentSiteId }?.difficultyTier ?: 2
                                val clearBonus = 45_000L * siteTier * siteTier
                                earned += clearBonus
                                if (siteTier >= 3) {
                                    val drop = if (siteTier >= 4 && Random.nextFloat() < 0.45f) LootItemType.FACTION_DATACORE else LootItemType.ANCIENT_CORE
                                    ctx.lootHold[drop] = (ctx.lootHold[drop] ?: 0) + 1
                                    ctx.logs = appendLog(ctx.logs, "ANOMALY CLEARED! Bonus: +${formatCr(clearBonus)} + 1x ${drop.displayName}!", 0xFFFAAD3F)
                                } else {
                                    ctx.logs = appendLog(ctx.logs, "ANOMALY CLEARED! Completion Bonus: +${formatCr(clearBonus)}!", 0xFFFAAD3F)
                                }
                            }
                            ctx.credits += earned
                            ctx.wealth = ctx.wealth.copy(
                                lifetimeRattingCr = ctx.wealth.lifetimeRattingCr + earned,
                                sessionEarnedCr = ctx.wealth.sessionEarnedCr + earned,
                                totalRatsDestroyed = ctx.wealth.totalRatsDestroyed + 1
                            )
                        }
                    }
                } else {
                    val lockedRock = ctx.entities.firstOrNull { it.id in ctx.lockedIds && it.type == EntityType.ASTEROID && droneDistKm(it) <= droneMiningRangeKm }
                        ?: ctx.entities.firstOrNull { it.id == s.selectedEntityId && it.type == EntityType.ASTEROID && droneDistKm(it) <= droneMiningRangeKm }
                        ?: ctx.entities.filter { it.type == EntityType.ASTEROID && droneDistKm(it) <= droneMiningRangeKm }
                            .minByOrNull { droneDistKm(it) }
                    if (lockedRock != null && lockedRock.oreType != null) {
                        val usedM3 = ctx.oreHold.entries.sumOf { (o, q) -> o.volumeM3 * q } +
                            s.moonHold.entries.sumOf { (m, q) -> m.volumeM3 * q } +
                            ctx.lootHold.values.sum() * 2.0
                        val freeM3 = (s.oreHoldCapacityM3() - usedM3).coerceAtLeast(0.0)
                        val yieldM3 = 5.0 * s.activeShip.droneBandwidth * droneMult
                        val minedUnits = (yieldM3 / lockedRock.oreType.volumeM3).toInt()
                            .coerceAtLeast(if (freeM3 >= lockedRock.oreType.volumeM3) 1 else 0)
                            .coerceAtMost(lockedRock.remainingUnits)
                            .coerceAtMost((freeM3 / lockedRock.oreType.volumeM3).toInt())
                        if (minedUnits > 0) {
                            ctx.oreHold[lockedRock.oreType] = (ctx.oreHold[lockedRock.oreType] ?: 0) + minedUnits
                            ctx.wealth = ctx.wealth.copy(totalOreMinedM3 = ctx.wealth.totalOreMinedM3 + minedUnits * lockedRock.oreType.volumeM3)
                            for (di in 0 until s.activeShip.droneBandwidth) {
                                ctx.beams.add(
                                    ActiveBeamVfx(
                                        id = "drone_mine_${di}_${tickCounter}",
                                        fromX = ctx.shipX, fromY = ctx.shipY, fromZ = ctx.shipZ,
                                        toX = lockedRock.x, toY = lockedRock.y, toZ = lockedRock.z,
                                        r = 0.22f, g = 0.90f, b = 1.0f, width = 0.95f, isMining = true, ttl = 0.40f
                                    )
                                )
                            }
                            val idx = ctx.entities.indexOfFirst { it.id == lockedRock.id }
                            if (idx >= 0) {
                                val rem = lockedRock.remainingUnits - minedUnits
                                if (rem <= 0) {
                                    ctx.entities.removeAt(idx)
                                    ctx.lockedIds.remove(lockedRock.id)
                                    ctx.explosions.add(ExplosionVfx(lockedRock.x, lockedRock.y, lockedRock.z, lockedRock.radius * 1.4f, lockedRock.oreType.colorR, lockedRock.oreType.colorG, lockedRock.oreType.colorB, 0f, 0.8f))
                                } else {
                                    ctx.entities[idx] = lockedRock.copy(remainingUnits = rem)
                                }
                            }
                        }
                    }
                }
            }
        }

        // Check Safe Citadel Tether Sanctuary (covers 45km undock spawn safely)
        val nearbyCitadel = ctx.entities.firstOrNull {
            it.type == EntityType.STATION && hypot(it.x - ctx.shipX, it.z - ctx.shipZ) <= maxOf(55f, it.radius * 7.5f + 26f)
        }
        ctx.inTether = nearbyCitadel != null
        if (ctx.inTether && nearbyCitadel != null) {
            ctx.nextShield = (ctx.nextShield + s.maxShield * 0.18f * dt).coerceAtMost(s.maxShield)
            ctx.nextArmor = (ctx.nextArmor + s.maxArmor * 0.18f * dt).coerceAtMost(s.maxArmor)
            ctx.nextCap = (ctx.nextCap + s.maxCapacitor * 0.18f * dt).coerceAtMost(s.maxCapacitor)
            ctx.beams.removeAll { it.id == "tether" }
            ctx.beams.add(
                ActiveBeamVfx(
                    id = "tether",
                    fromX = nearbyCitadel.x, fromY = nearbyCitadel.y, fromZ = nearbyCitadel.z,
                    toX = ctx.shipX, toY = ctx.shipY, toZ = ctx.shipZ,
                    r = 0.18f, g = 0.88f, b = 0.72f, width = 2.0f, isMining = true, ttl = 0.06f
                )
            )
        }

        // Periodic belt pirate respawn while mining in asteroid belts so drones actively defend!
        if (s.currentSiteId.startsWith("belt_") && s.flightMode != FlightMode.WARPING && s.flightMode != FlightMode.JUMPING) {
            beltRatRespawnTimer += dt
            val respawnInterval = 150f + (Random.nextFloat() * 120f)
            if (beltRatRespawnTimer >= respawnInterval) {
                beltRatRespawnTimer = 0f
                val activeRats = ctx.entities.count { it.type == EntityType.PIRATE_RAT }
                val maxRats = if (s.currentSystem.security >= 0.5) 1 else 2
                if (activeRats < maxRats) {
                    val spawnCount = if (maxRats > 1 && Random.nextFloat() < 0.45f) 2 else 1
                    val tier = if (s.currentSystem.security <= 0.0) 3 else if (s.currentSystem.security <= 0.4) 2 else 1
                    for (k in 0 until spawnCount) {
                        if (activeRats + k >= maxRats) break
                        val ang = Random.nextFloat() * (PI * 2f).toFloat()
                        val dist = 14f + Random.nextFloat() * 6f
                        val newRat = createPirateRat("belt_wave_${now}_$k", tier, ctx.shipX + cos(ang) * dist, ctx.shipZ + sin(ang) * dist, Random(now + k))
                        ctx.entities.add(newRat)
                        spawnWormholeVfx(ctx.explosions, newRat.x, newRat.y, newRat.z, isHostile = true, scale = newRat.radius * 3.8f)
                        val caller = ctx.entities.firstOrNull { it.type == EntityType.NPC_MINER || it.type == EntityType.NPC_ALLY }?.name ?: "Local Patrol"
                        val callouts = listOf(
                            "CONTACT! Hostile ${newRat.name} just landed on grid â€” weapons hot!",
                            "HEADS UP! ${newRat.name} just dropped out of warp right on top of us!",
                            "RED ON GRID! ${newRat.name} just landed in the belt â€” watch your shields!",
                            "INCOMING! ${newRat.name} warped in on grid! Engage or align out!"
                        )
                        ctx.logs = appendLog(ctx.logs, "[LOCAL] $caller: ${callouts[Random.nextInt(callouts.size)]}", 0xFFEF4444)
                    }
                }
            }
        } else {
            beltRatRespawnTimer = 0f
        }

        // Friendly Sentry Turrets assist against nearby hostile pirates (or fire on player at -5 standing unless tethered!)
        sentryFireTimer += dt
        if (sentryFireTimer >= 1.8f) {
            sentryFireTimer = 0f
            val regStanding = s.getRegionStanding()
            val sentries = ctx.entities.filter { it.type == EntityType.SENTRY_TURRET }
            if (sentries.isNotEmpty()) {
                if (regStanding <= -5 && !ctx.inTether && !ctx.isCloaked) {
                    for (sentry in sentries) {
                        if (hypot(sentry.x - ctx.shipX, sentry.z - ctx.shipZ) <= 55f) {
                            ctx.beams.add(
                                ActiveBeamVfx(
                                    id = "sentry_${sentry.id}_$tickCounter",
                                    fromX = sentry.x, fromY = sentry.y, fromZ = sentry.z,
                                    toX = ctx.shipX, toY = ctx.shipY, toZ = ctx.shipZ,
                                    r = 1.0f, g = 0.22f, b = 0.22f, width = 1.9f, isMining = false, ttl = 0.30f
                                )
                            )
                            var remDmg = 110f
                            if (ctx.nextShield > 0f) { val a = min(ctx.nextShield, remDmg); ctx.nextShield -= a; remDmg -= a }
                            if (remDmg > 0f && ctx.nextArmor > 0f) { val a = min(ctx.nextArmor, remDmg); ctx.nextArmor -= a; remDmg -= a }
                            if (remDmg > 0f) { ctx.nextHull = (ctx.nextHull - remDmg).coerceAtLeast(0f) }
                        }
                    }
                } else {
                    val sentry = sentries.first()
                    val hostile = ctx.entities.firstOrNull { it.type == EntityType.PIRATE_RAT && !it.isPolice }
                    if (hostile != null) {
                        ctx.beams.add(
                            ActiveBeamVfx(
                                id = "sentry_${tickCounter}",
                                fromX = sentry.x, fromY = sentry.y, fromZ = sentry.z,
                                toX = hostile.x, toY = hostile.y, toZ = hostile.z,
                                r = 0.25f, g = 0.75f, b = 1.0f, width = 1.8f, isMining = false, ttl = 0.25f
                            )
                        )
                        applyDamageToRat(ctx.entities, hostile.id, 110f, ctx.explosions, ctx.lockedIds)
                    }
                }
            }
        }

        // At -5 standing, every NPC miner & ally fires on the player unless tethered!
        if (s.getRegionStanding() <= -5 && !ctx.inTether && !ctx.isCloaked && npcMinerBeamTimer <= dt) {
            for (npc in ctx.entities) {
                if ((npc.type == EntityType.NPC_MINER && npc.aiState == 0) || npc.type == EntityType.NPC_ALLY) {
                    if (hypot(npc.x - ctx.shipX, npc.z - ctx.shipZ) <= 55f) {
                        ctx.beams.add(
                            ActiveBeamVfx(
                                id = "npc_kos_${npc.id}_$tickCounter",
                                fromX = npc.x, fromY = npc.y, fromZ = npc.z,
                                toX = ctx.shipX, toY = ctx.shipY, toZ = ctx.shipZ,
                                r = 1.0f, g = 0.24f, b = 0.18f, width = 1.4f, isMining = false, ttl = 0.40f
                            )
                        )
                        var remDmg = if (npc.type == EntityType.NPC_ALLY) 55f else 28f
                        if (ctx.nextShield > 0f) { val a = min(ctx.nextShield, remDmg); ctx.nextShield -= a; remDmg -= a }
                        if (remDmg > 0f && ctx.nextArmor > 0f) { val a = min(ctx.nextArmor, remDmg); ctx.nextArmor -= a; remDmg -= a }
                        if (remDmg > 0f) { ctx.nextHull = (ctx.nextHull - remDmg).coerceAtLeast(0f) }
                    }
                }
            }
        }

        // Player solid boundary bumping (disabled only while actively in warp/jump)
        if (s.flightMode != FlightMode.WARPING && s.flightMode != FlightMode.JUMPING && s.flightMode != FlightMode.DOCKED && !ctx.isCloaked) {
            val playerR = if (s.activeShip.hullShapeId >= 5) 3.2f else 1.35f
            for (e in ctx.entities) {
                if (e.type != EntityType.PIRATE_RAT && e.type != EntityType.NPC_MINER && e.type != EntityType.NPC_ALLY && e.type != EntityType.STATION) continue
                val minSep = playerR + e.radius.coerceAtLeast(0.8f) + 1.1f
                var dx = ctx.shipX - e.x; var dy = ctx.shipY - e.y; var dz = ctx.shipZ - e.z
                val d2 = dx * dx + dy * dy + dz * dz
                if (d2 < minSep * minSep) {
                    var d = sqrt(d2)
                    if (d < 0.01f) { dx = 1f; dy = 0f; dz = 0f; d = 1f }
                    val push = minSep - d
                    ctx.shipX += (dx / d) * push
                    ctx.shipY += (dy / d) * push * 0.4f
                    ctx.shipZ += (dz / d) * push
                }
            }
        }

        // Outer-rim NPC miners, ambient gankers, and Allied Defense Response
        val chatTickLogs = tickNpcMinersAndAllies(ctx.entities, ctx.beams, ctx.explosions, ctx.lockedIds, dt, ctx.shipX, ctx.shipY, ctx.shipZ)
        for ((msg, col) in chatTickLogs) {
            ctx.logs = appendLog(ctx.logs, msg, col)
        }
        if (minerUnderAttackRewardPending && ctx.entities.none { it.type == EntityType.PIRATE_RAT && it.isGanker }) {
            minerUnderAttackRewardPending = false
            val survivor = ctx.entities.firstOrNull { it.type == EntityType.NPC_MINER }
            if (survivor != null) {
                val reward = 250_000L
                ctx.credits += reward
                ctx.wealth = ctx.wealth.copy(sessionEarnedCr = ctx.wealth.sessionEarnedCr + reward)
                ctx.logs = appendLog(ctx.logs, "[LOCAL] ${survivor.name}: Holy shit, you actually wasted them! Thank you! Sending ${formatCr(reward)} to your wallet!", 0xFF22C55E)
                hasUnsavedProgress = true
            }
        }

    }

    private fun tickPirateAiAndFinalize(s: GameState, ctx: TickCtx, dt: Float, now: Long): GameState {
        // Tactical Pirate Rats AI: Intercept (0), Flank (1), AttackRun (2), Evade (3), Kite (4)
        var shipDestroyed = false
        var scramTotal = 0
        var ratIndex = 0
        val hasCommander = ctx.entities.any { it.type == EntityType.PIRATE_RAT && it.role == EnemyRole.COMMANDER && it.ecmJammedTimer <= 0f }
        for (i in ctx.entities.indices) {
            val e = ctx.entities[i]
            if (e.type != EntityType.PIRATE_RAT) continue
            if (stationWarActive && e.isGanker) continue
            if (e.isPolice) {
                val regStanding = ctx.regionStandings[s.currentSystem.region] ?: 0
                if (s.currentSystem.security <= 0.0 && regStanding > -5) continue
                if (regStanding >= 1) continue
                if (regStanding == 0) {
                    if (warnedPoliceRegion != s.currentSystem.region) {
                        warnedPoliceRegion = s.currentSystem.region
                        ctx.logs = appendLog(ctx.logs, "[LOCAL] AEGIS Police: WARNING! Your standing in ${s.currentSystem.region} is 0. Any further infraction will be met with lethal force!", 0xFFFAAD3F)
                    }
                    continue
                }
                if (ctx.inTether) continue
                if (escalatedPoliceSiteId != s.currentSiteId) {
                    escalatedPoliceSiteId = s.currentSiteId
                    ctx.logs = spawnPoliceResponse(s.currentSystem, ctx.regionStandings, ctx.entities, ctx.logs, ctx.shipX, ctx.shipY, ctx.shipZ, forceImmediate = false)
                }
                // Anti-kite & anti-lure: prevent player from luring police far away or staying out of firing range
                val pDistToPlayer = hypot(e.x - ctx.shipX, e.z - ctx.shipZ)
                val pDistFromCenter = hypot(e.x, e.z)
                if (pDistFromCenter > 75f) {
                    val guardTarget = ctx.entities.firstOrNull { it.type == EntityType.NPC_MINER }
                    val gx = if (guardTarget != null) guardTarget.x + 8f else 10f
                    val gy = guardTarget?.y ?: 0f
                    val gz = if (guardTarget != null) guardTarget.z - 8f else -10f
                    ctx.entities[i] = e.copy(x = gx, y = gy, z = gz)
                    npcWarpInSfxCounter++
                    continue
                } else if (pDistToPlayer > 38f && !ctx.isCloaked) {
                    val angle = atan2(e.z - ctx.shipZ, e.x - ctx.shipX)
                    val wx = ctx.shipX + cos(angle) * 11f
                    val wz = ctx.shipZ + sin(angle) * 11f
                    ctx.entities[i] = e.copy(x = wx, y = ctx.shipY, z = wz)
                    npcWarpInSfxCounter++
                    continue
                }
            }
            ratIndex++

            val nextPainted = (e.targetPaintedTimer - dt).coerceAtLeast(0f)
            val nextDisrupted = (e.sensorDisruptedTimer - dt).coerceAtLeast(0f)
            val nextJammed = (e.ecmJammedTimer - dt).coerceAtLeast(0f)
            val nextEcmImm = (e.ecmImmunityTimer - dt).coerceAtLeast(0f)
            if (nextJammed > 0f && !e.isFinalBossStructure) {
                ctx.entities[i] = e.copy(
                    targetPaintedTimer = nextPainted,
                    sensorDisruptedTimer = nextDisrupted,
                    ecmJammedTimer = nextJammed,
                    ecmImmunityTimer = nextEcmImm,
                    lastVx = 0f,
                    lastVz = 0f
                )
                continue
            }
            var nextEwarCd = e.ewarCooldown - dt
            var nextRepCd = e.repairCooldown - dt

            val dx = ctx.shipX - e.x
            val dy = ctx.shipY - e.y
            val dz = ctx.shipZ - e.z
            val dist = sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.1f)
            val dirX = dx / dist
            val dirY = dy / dist
            val dirZ = dz / dist

            val optRange = when {
                e.scramStrength > 0 -> 5.5f
                e.role == EnemyRole.INTERCEPTOR -> (e.attackRangeKm * 0.30f).coerceIn(5.0f, 8.0f)
                e.role == EnemyRole.SKIRMISHER -> (e.attackRangeKm * 0.48f).coerceIn(8.5f, 14f)
                e.role == EnemyRole.SNIPER -> (e.attackRangeKm * 0.62f).coerceIn(15f, 23f)
                e.role == EnemyRole.EWAR -> (e.attackRangeKm * 0.56f).coerceIn(12f, 19f)
                e.role == EnemyRole.LOGISTICS -> (e.attackRangeKm * 0.55f).coerceIn(12f, 18f)
                else -> (e.attackRangeKm * 0.42f).coerceAtLeast(6.5f)
            }
            val roleSpdFactor = when (e.role) {
                EnemyRole.INTERCEPTOR -> 1.24f
                EnemyRole.SKIRMISHER -> 1.08f
                EnemyRole.SNIPER -> 0.92f
                EnemyRole.LOGISTICS -> 0.95f
                else -> 1.0f
            }
            val baseSpd = e.speedMs * 0.0042f * roleSpdFactor

            val maxTotalHp = (e.maxShield + e.maxArmor + e.maxHull).coerceAtLeast(1f)
            val curHpRatio = (e.shield + e.armor + e.hull) / maxTotalHp

            var aiState = e.aiState
            var aiTimer = e.aiTimer - dt
            var aiStrafeDir = if (e.aiStrafeDir == 0f) 1f else e.aiStrafeDir
            var aiBurst = e.aiBurstRemaining
            var aiVert = e.aiVertOffset

            if (aiTimer <= 0f) {
                val distKm = dist * 1.6f
                aiState = when {
                    distKm > e.attackRangeKm * 0.95f -> 0
                    (e.role == EnemyRole.SNIPER || e.role == EnemyRole.EWAR || e.role == EnemyRole.LOGISTICS) && dist < optRange - 3.0f -> 4
                    else -> 1
                }
                if (e.role == EnemyRole.SKIRMISHER && Random.nextFloat() < 0.45f) aiStrafeDir = -aiStrafeDir
                if (e.role == EnemyRole.INTERCEPTOR && dist <= optRange + 4f && Random.nextFloat() < 0.35f) {
                    aiState = 2
                    aiBurst = 2
                }
                aiTimer = (if (e.role == EnemyRole.INTERCEPTOR) 3.0f else 4.5f) + Random.nextFloat() * 3.0f
                aiVert = (Random.nextFloat() - 0.5f) * (if (e.role == EnemyRole.INTERCEPTOR) 5.0f else 3.0f)
            }

            val tanX = -dirZ * aiStrafeDir
            val tanZ = dirX * aiStrafeDir

            var vx: Float
            var vy: Float
            var vz: Float
            var targetBank: Float
            var nextRatShield = e.shield

            if (e.isDreadnought && !e.isPolice) {
                vx = 0f; vy = 0f; vz = 0f; targetBank = 0f
                if (nextRatShield > 0f && nextRatShield < e.maxShield) {
                    nextRatShield = min(e.maxShield, nextRatShield + e.maxShield * 0.012f * dt)
                }
            } else if (aiState == 4) {
                vx = (-dirX * 0.75f + tanX * 0.50f) * baseSpd
                vy = (((ctx.shipY + aiVert) - e.y) * 0.14f).coerceIn(-0.35f, 0.35f) * baseSpd
                vz = (-dirZ * 0.75f + tanZ * 0.50f) * baseSpd
                targetBank = aiStrafeDir * 0.16f
            } else if (aiState == 0) {
                vx = (dirX * 0.72f + tanX * 0.45f) * baseSpd
                vy = (dirY * 0.25f) * baseSpd
                vz = (dirZ * 0.72f + tanZ * 0.45f) * baseSpd
                targetBank = aiStrafeDir * 0.14f
            } else {
                val radial = if (dist > optRange + 2.5f) 0.30f else if (dist < optRange - 2.2f) -0.45f else 0.0f
                val vertTarget = (ctx.shipY + aiVert) - e.y
                vx = (tanX * 0.85f + dirX * radial) * baseSpd
                vy = (vertTarget * 0.16f).coerceIn(-0.38f, 0.38f) * baseSpd
                vz = (tanZ * 0.85f + dirZ * radial) * baseSpd
                targetBank = aiStrafeDir * (if (e.role == EnemyRole.INTERCEPTOR) 0.28f else 0.18f)
            }

            val nx = e.x + vx * dt
            val ny = e.y + vy * dt
            val nz = e.z + vz * dt

            var nextYaw = e.headingYaw
            if (e.isDreadnought && !e.isPolice) {
                val desiredYaw = atan2(dirX, dirZ)
                var diff = desiredYaw - nextYaw
                while (diff > PI.toFloat()) diff -= (PI * 2.0).toFloat()
                while (diff < -PI.toFloat()) diff += (PI * 2.0).toFloat()
                nextYaw += diff * min(1f, dt * 0.45f)
            } else if (vx * vx + vz * vz > 0.0001f) {
                val desiredYaw = atan2(vx, vz)
                var diff = desiredYaw - nextYaw
                while (diff > PI.toFloat()) diff -= (PI * 2.0).toFloat()
                while (diff < -PI.toFloat()) diff += (PI * 2.0).toFloat()
                nextYaw += diff * min(1f, dt * 4.5f)
            }
            val nextBank = e.bankRoll + (targetBank - e.bankRoll) * min(1f, dt * 4.0f)

            var nextCooldown = e.aiFireCooldown - dt
            val distKm = dist * 1.6f

            if (nextJammed <= 0f) {
                // Enemy Logistics & Repair Ship behavior
                if (e.role == EnemyRole.LOGISTICS && nextRepCd <= 0f) {
                    nextRepCd = 2.2f
                    val allyIdx = ctx.entities.indices
                        .filter { j ->
                            j != i && ctx.entities[j].type == EntityType.PIRATE_RAT && ctx.entities[j].hull > 0f &&
                                (ctx.entities[j].shield < ctx.entities[j].maxShield * 0.96f || ctx.entities[j].armor < ctx.entities[j].maxArmor * 0.96f) &&
                                hypot(nx - ctx.entities[j].x, nz - ctx.entities[j].z) <= 28f
                        }
                        .minWithOrNull(compareBy<Int>({ if (ctx.entities[it].role == EnemyRole.COMMANDER) 0 else 1 }, { (ctx.entities[it].shield + ctx.entities[it].armor) / (ctx.entities[it].maxShield + ctx.entities[it].maxArmor).coerceAtLeast(1f) }))
                    if (allyIdx != null) {
                        val ally = ctx.entities[allyIdx]
                        val repAmt = 65f + e.dps * 2.4f
                        val sRep = min((ally.maxShield - ally.shield).coerceAtLeast(0f), repAmt * 0.6f)
                        val aRep = min((ally.maxArmor - ally.armor).coerceAtLeast(0f), repAmt - sRep)
                        ctx.entities[allyIdx] = ally.copy(shield = ally.shield + sRep, armor = ally.armor + aRep)
                        val totalRep = (sRep + aRep).toInt().coerceAtLeast(1)
                        ctx.beams.add(ActiveBeamVfx("logi_${e.id}_$tickCounter", nx, ny, nz, ally.x, ally.y, ally.z, 0.16f, 0.96f, 0.56f, 1.5f, true, 0.75f))
                        ctx.floatingTexts.add(FloatingTextVfx(ally.x, ally.y + ally.radius + 0.6f, ally.z, "+$totalRep REP", 0.20f, 0.95f, 0.55f, 0f, 0.95f))
                    }
                }

                // Enemy EWAR Specialist behavior
                if (e.role == EnemyRole.EWAR && !ctx.isCloaked && !ctx.inTether && nextEwarCd <= 0f && distKm <= 34f) {
                    nextEwarCd = 5.5f + Random.nextFloat() * 2.0f
                    val eccmResist = if (ctx.nextPlayerEccmTimer > 0f) 0.65f else 0f
                    if (Random.nextFloat() < eccmResist) {
                        ctx.floatingTexts.add(FloatingTextVfx(ctx.shipX, ctx.shipY + 1.8f, ctx.shipZ, "ECCM RESIST", 0.25f, 0.95f, 0.75f, 0f, 0.95f))
                    } else {
                        val roll = Random.nextFloat()
                        if (roll < 0.40f) {
                            ctx.nextPlayerPaintedTimer = 7.0f
                            ctx.nextPlayerPaintedStrength = 0.35f
                            ctx.beams.add(ActiveBeamVfx("rewar_${e.id}_$tickCounter", nx, ny, nz, ctx.shipX, ctx.shipY, ctx.shipZ, 1.0f, 0.25f, 0.82f, 1.3f, true, 0.65f))
                            ctx.floatingTexts.add(FloatingTextVfx(ctx.shipX, ctx.shipY + 1.8f, ctx.shipZ, "TARGET PAINTED!", 1.0f, 0.35f, 0.85f, 0f, 1.05f, false, true))
                        } else if (roll < 0.80f || ctx.nextPlayerEcmImmunityTimer > 0f) {
                            ctx.nextPlayerDisruptedTimer = 7.0f
                            ctx.nextPlayerDisruptStrength = 0.28f
                            ctx.beams.add(ActiveBeamVfx("rewar_${e.id}_$tickCounter", nx, ny, nz, ctx.shipX, ctx.shipY, ctx.shipZ, 0.55f, 0.35f, 1.0f, 1.3f, true, 0.65f))
                            ctx.floatingTexts.add(FloatingTextVfx(ctx.shipX, ctx.shipY + 1.8f, ctx.shipZ, "SENSORS DISRUPTED!", 0.62f, 0.48f, 1.0f, 0f, 1.05f, false, true))
                        } else {
                            ctx.nextPlayerJammedTimer = 3.0f
                            ctx.nextPlayerEcmImmunityTimer = 11.0f
                            ctx.beams.add(ActiveBeamVfx("rewar_${e.id}_$tickCounter", nx, ny, nz, ctx.shipX, ctx.shipY, ctx.shipZ, 0.20f, 0.92f, 0.98f, 1.6f, true, 0.55f))
                            ctx.floatingTexts.add(FloatingTextVfx(ctx.shipX, ctx.shipY + 1.8f, ctx.shipZ, "ECM JAMMED!", 0.22f, 0.95f, 1.0f, 0f, 1.15f, true, true))
                            ctx.logs = appendLog(ctx.logs, "WARNING: ${e.name} jammed your targeting computers for 3.0s!", 0xFF38BDF8)
                        }
                    }
                }

                if (!ctx.isCloaked && !ctx.inTether) {
                    if (e.scramStrength > 0 && dist <= 10.5f) {
                        scramTotal += e.scramStrength
                    }

                    val ratRangeMult = if (nextDisrupted > 0f) (1f - e.sensorDisruptStrength) else 1f
                    if (nextCooldown <= 0f && distKm <= e.attackRangeKm * ratRangeMult + 6f) {
                        val interval = if (aiState == 2 && aiBurst > 0) {
                            aiBurst--
                            0.75f
                        } else if (e.role == EnemyRole.SNIPER) {
                            2.4f + Random.nextFloat() * 0.5f
                        } else {
                            1.35f + Random.nextFloat() * 0.5f
                        }
                        nextCooldown = interval
                        val playerSig = s.activeShip.baseSignatureRadius * (if (ctx.nextPlayerPaintedTimer > 0f) (1f + ctx.nextPlayerPaintedStrength) else 1f)
                        var enemyAcc = 1.0f
                        if (nextDisrupted > 0f) enemyAcc *= (1f - e.sensorDisruptStrength * 0.85f)
                        if (hasCommander) enemyAcc *= 1.12f
                        val speedEvade = ((ctx.shipSpeed / (playerSig * 2.4f).coerceAtLeast(40f)) * (if (e.role == EnemyRole.SNIPER) 0.30f else 0.14f)).coerceIn(0f, 0.25f)
                        enemyAcc = (enemyAcc - speedEvade).coerceIn(0.55f, 1.15f)

                        val incoming = e.dps * interval * (if (hasCommander) 1.12f else 1.0f) * enemyAcc.coerceIn(0.55f, 1.12f)
                        val fireMissile = (e.radius >= 1.25f || e.isDreadnought) && Random.nextFloat() < 0.42f
                        if (fireMissile) {
                            val midX = (nx + ctx.shipX) * 0.5f + (Random.nextFloat() - 0.5f) * 6f
                            val midY = (ny + ctx.shipY) * 0.5f + 2.0f + Random.nextFloat() * 2.5f
                            val midZ = (nz + ctx.shipZ) * 0.5f + (Random.nextFloat() - 0.5f) * 6f
                            ctx.missiles.add(
                                MissileVfx(
                                    startX = nx, startY = ny, startZ = nz,
                                    ctrlX = midX, ctrlY = midY, ctrlZ = midZ,
                                    endX = ctx.shipX, endY = ctx.shipY, endZ = ctx.shipZ,
                                    r = 1.0f, g = 0.42f, b = 0.18f,
                                    flightDuration = 0.65f
                                )
                            )
                        } else {
                            val (br, bg, bb) = when (e.weaponDamageType) {
                                DamageType.EM -> floatArrayOf(0.35f, 0.78f, 1.0f)
                                DamageType.KINETIC -> floatArrayOf(0.95f, 0.85f, 0.40f)
                                DamageType.EXPLOSIVE -> floatArrayOf(1.0f, 0.48f, 0.16f)
                                else -> floatArrayOf(0.98f, 0.24f, 0.20f)
                            }
                            ctx.beams.add(
                                ActiveBeamVfx(
                                    id = "rat_${e.id}_${tickCounter}",
                                    fromX = nx, fromY = ny, fromZ = nz,
                                    toX = ctx.shipX, toY = ctx.shipY, toZ = ctx.shipZ,
                                    r = br, g = bg, b = bb,
                                    width = if (e.isDreadnought) 3.0f else 1.2f, isMining = false, ttl = 0.28f
                                )
                            )
                        }
                        if (ctx.shipSpeed > 15f && Random.nextFloat() > min(0.96f, enemyAcc + 0.22f)) {
                            ctx.floatingTexts.add(FloatingTextVfx(ctx.shipX, ctx.shipY + 1.4f, ctx.shipZ, "EVADED", 0.55f, 0.85f, 0.95f, 0f, 0.75f))
                        } else {
                            val shieldMult = when (e.weaponDamageType) {
                                DamageType.EM -> 1.15f; DamageType.THERMAL -> 1.04f; DamageType.KINETIC -> 0.92f; DamageType.EXPLOSIVE -> 0.88f
                            }
                            val armorMult = when (e.weaponDamageType) {
                                DamageType.EM -> 0.88f; DamageType.THERMAL -> 1.04f; DamageType.KINETIC -> 1.12f; DamageType.EXPLOSIVE -> 1.15f
                            }
                            var rem = incoming
                            if (ctx.nextShield > 0f) {
                                val sd = rem * shieldMult
                                val absorbed = min(ctx.nextShield, sd)
                                ctx.nextShield -= absorbed
                                rem = ((sd - absorbed) / shieldMult).coerceAtLeast(0f)
                            }
                            if (rem > 0f && ctx.nextArmor > 0f) {
                                val ad = rem * armorMult * (1f + e.armorPenetration * 0.25f)
                                val absorbed = min(ctx.nextArmor, ad)
                                ctx.nextArmor -= absorbed
                                rem = ((ad - absorbed) / armorMult).coerceAtLeast(0f)
                            }
                            if (rem > 0f) {
                                ctx.nextHull -= rem
                                if (ctx.nextHull <= 0f) {
                                    shipDestroyed = true
                                }
                            }
                        }
                    }
                }
            }

            ctx.entities[i] = e.copy(
                x = nx, y = ny, z = nz,
                aiState = aiState, aiTimer = aiTimer, aiStrafeDir = aiStrafeDir,
                aiFireCooldown = nextCooldown, aiBurstRemaining = aiBurst,
                aiVertOffset = aiVert, headingYaw = nextYaw, bankRoll = nextBank,
                shield = nextRatShield, aiLastHpRatio = curHpRatio,
                lastVx = vx, lastVz = vz,
                targetPaintedTimer = nextPainted, sensorDisruptedTimer = nextDisrupted,
                ecmJammedTimer = nextJammed, ecmImmunityTimer = nextEcmImm,
                ewarCooldown = nextEwarCd, repairCooldown = nextRepCd
            )
        }

        // Collapse Interdiction Warp Bubbles once all hostiles on grid are cleared
        val anyRatsLeft = ctx.entities.any { it.type == EntityType.PIRATE_RAT }
        if (!anyRatsLeft && ctx.entities.any { it.type == EntityType.WARP_BUBBLE }) {
            ctx.entities.removeAll { it.type == EntityType.WARP_BUBBLE }
            ctx.logs = appendLog(ctx.logs, "Hostiles cleared â€” Warp Disruption Bubble collapsed!", 0xFF22C55E)
        }

        // Final Boss Arena: Stationary Structure + 5-min wave spawner + massive inescapable forcefield + bubble/tackle/web
        val bossIdx = ctx.entities.indexOfFirst { it.isFinalBossStructure }
        var nextBossArena = s.finalBossArenaActive
        var nextBossTimer = s.finalBossWaveTimer
        var nextBossSpawnCd = s.finalBossSpawnCooldown
        var nextBossWaves = s.finalBossWavesSpawned
        var nextBossWebbed = false
        var nextBossDefeated = s.finalBossDefeated
        val ffRadius = s.finalBossForcefieldRadius

        if (bossIdx >= 0) {
            val boss = ctx.entities[bossIdx]
            if (!nextBossArena) {
                nextBossArena = true
                nextBossTimer = 300f // Solid 5 minutes of enemy waves
                nextBossSpawnCd = 6f
                nextBossWaves = 0
                ctx.logs = appendLog(ctx.logs, "FINAL BOSS ARENA LOCKED! Inescapable forcefield, bubble, tackle & web active — survive 5 min & destroy The Obsidian Sovereign!", 0xFFEF4444)
            }
            // Keep boss permanently stationary
            ctx.entities[bossIdx] = boss.copy(x = s.finalBossCenterX, y = s.finalBossCenterY, z = s.finalBossCenterZ, lastVx = 0f, lastVz = 0f)
            nextBossWebbed = true
            // Clamp player inside massive inescapable forcefield
            val fdx = ctx.shipX - s.finalBossCenterX
            val fdy = ctx.shipY - s.finalBossCenterY
            val fdz = ctx.shipZ - s.finalBossCenterZ
            val fdist = sqrt(fdx * fdx + fdy * fdy + fdz * fdz)
            val maxR = ffRadius - 2.0f
            if (fdist > maxR && fdist > 0.001f) {
                val sc = maxR / fdist
                ctx.shipX = s.finalBossCenterX + fdx * sc
                ctx.shipY = s.finalBossCenterY + fdy * sc
                ctx.shipZ = s.finalBossCenterZ + fdz * sc
            }
            // 5-minute continuous enemy wave spawner
            if (nextBossTimer > 0f) {
                val prevT = nextBossTimer
                nextBossTimer = (nextBossTimer - dt).coerceAtLeast(0f)
                nextBossSpawnCd -= dt
                val activeAdds = ctx.entities.count { it.type == EntityType.PIRATE_RAT && !it.isFinalBossStructure }
                if (nextBossSpawnCd <= 0f && activeAdds < 10) {
                    nextBossSpawnCd = 18f
                    nextBossWaves++
                    val waveRoles = listOf(EnemyRole.INTERCEPTOR, EnemyRole.BRAWLER, EnemyRole.EWAR, EnemyRole.LOGISTICS, EnemyRole.SNIPER)
                    val count = minOf(4, 10 - activeAdds)
                    val rng = Random(System.nanoTime())
                    for (wi in 0 until count) {
                        val ang = rng.nextFloat() * (PI * 2f).toFloat()
                        val spR = boss.radius + 10f + rng.nextFloat() * 8f
                        val wRole = waveRoles[(nextBossWaves + wi) % waveRoles.size]
                        ctx.entities.add(createPirateRat("boss_wave_${nextBossWaves}_$wi", 5, boss.x + cos(ang) * spR, boss.z + sin(ang) * spR, rng, isApexBoss = false, roleOverride = wRole))
                    }
                    ctx.logs = appendLog(ctx.logs, "FINAL BOSS WAVE #$nextBossWaves: $count Void-Sec warships launched from The Obsidian Sovereign!", 0xFFFAAD3F)
                }
                if (prevT > 0f && nextBossTimer <= 0f) {
                    ctx.logs = appendLog(ctx.logs, "5-MINUTE ASSAULT SURVIVED! Boss hangars exhausted — destroy The Obsidian Sovereign!", 0xFF22C55E)
                }
            }
        } else if (nextBossArena) {
            // Boss destroyed! Victory!
            nextBossArena = false
            nextBossWebbed = false
            nextBossDefeated = true
            ctx.credits += 250_000_000L
            ctx.logs = appendLog(ctx.logs, "FINAL BOSS DEFEATED! The Obsidian Sovereign's forcefield collapsed! +250,000,000 CR!", 0xFFFFD700)
        }

        val inBubble = nextBossArena || (!ctx.inTether && ctx.entities.any { e ->
            e.type == EntityType.WARP_BUBBLE && hypot(ctx.shipX - e.x, ctx.shipZ - e.z) <= e.bubbleRadius
        })
        val finalScram = if (nextBossArena) maxOf(scramTotal, 99) else scramTotal

        val alertMsg = when {
            nextBossArena -> {
                val m = (nextBossTimer / 60f).toInt()
                val sec = (nextBossTimer % 60f).toInt()
                if (nextBossTimer > 0f) "FINAL BOSS ARENA LOCKED • BUBBLED/TACKLED/WEBBED • WAVES: %02d:%02d".format(m, sec)
                else "FINAL BOSS ARENA LOCKED • BUBBLED/TACKLED/WEBBED • FINISH THE STRUCTURE!"
            }
            ctx.isCloaked && anyRatsLeft -> "GATECAMP! Cloak ${ctx.cloakSec.toInt() + 1}s â€” Crash gate or engage Surge Drive!"
            inBubble -> "INTERDICTION BUBBLE! Burn past perimeter or crash gate!"
            finalScram > s.playerWarpStability() -> "WARP SCRAMBLED ($finalScram vs ${s.playerWarpStability()} stab)! Destroy tackler!"
            else -> null
        }

        if (shipDestroyed) {
            return handlePodEscape(s, ctx.logs)
        }

        return s.copy(
            credits = ctx.credits,
            modules = ctx.updatedModules,
            shipX = ctx.shipX,
            shipY = ctx.shipY,
            shipZ = ctx.shipZ,
            shipYaw = ctx.shipYaw,
            shipSpeedMs = ctx.shipSpeed,
            shield = ctx.nextShield,
            armor = ctx.nextArmor,
            hull = ctx.nextHull,
            capacitor = ctx.nextCap,
            entities = ctx.entities,
            beams = ctx.beams,
            explosions = ctx.explosions,
            floatingTexts = ctx.floatingTexts,
            missiles = ctx.missiles,
            cameraShakeIntensity = ctx.cameraShake,
            npcWarpInSfxCounter = npcWarpInSfxCounter,
            npcWarpOutSfxCounter = npcWarpOutSfxCounter,
            oreHold = ctx.oreHold,
            lootHold = ctx.lootHold,
            lockedEntityIds = ctx.lockedIds,
            selectedEntityId = ctx.selectedId,
            conqueredSystems = ctx.conqueredSystems,
            regionStandings = ctx.regionStandings,
            gateCloakRemainingSec = ctx.cloakSec,
            isInCitadelTether = ctx.inTether,
            warpScrambleStrength = finalScram,
            playerTargetPaintedTimer = ctx.nextPlayerPaintedTimer,
            playerTargetPaintStrength = ctx.nextPlayerPaintedStrength,
            playerSensorDisruptedTimer = ctx.nextPlayerDisruptedTimer,
            playerSensorDisruptStrength = ctx.nextPlayerDisruptStrength,
            playerEcmJammedTimer = ctx.nextPlayerJammedTimer,
            playerEcmImmunityTimer = ctx.nextPlayerEcmImmunityTimer,
            playerEccmActiveTimer = ctx.nextPlayerEccmTimer,
            inWarpBubble = inBubble,
            dangerAlertText = alertMsg,
            finalBossArenaActive = nextBossArena,
            finalBossWaveTimer = nextBossTimer,
            finalBossSpawnCooldown = nextBossSpawnCd,
            finalBossWavesSpawned = nextBossWaves,
            finalBossWebbed = nextBossWebbed,
            finalBossDefeated = nextBossDefeated,
            wealth = ctx.wealth,
            logs = ctx.logs
        )
    }

    private fun tick(dt: Float, now: Long, nowNs: Long) {
        tickCounter++
        val prev = _liveState.value
        val next = _liveState.updateAndGet { current ->
            var s = tickTimersAndVfx(current, dt, now)

            // Active speed multipliers (Afterburner +75%, Microwarpdrive +220%)
            val abActive = s.modules.any { m ->
                m.active && GameCatalog.moduleById[m.moduleId]?.category == ModuleCategory.AFTERBURNER
            }
            val mwdActive = s.modules.any { m ->
                m.active && GameCatalog.moduleById[m.moduleId]?.category == ModuleCategory.MICROWARPDRIVE
            }
            val maxSpeed = s.activeShip.maxSpeedMs * (if (mwdActive) 3.2f else if (abActive) 1.75f else 1f) * (if (s.finalBossWebbed) 0.45f else 1f)

            // Gate Cloak decay & danger evaluation
            var cloakSec = (s.gateCloakRemainingSec - dt).coerceAtLeast(0f)
            val isCloaked = cloakSec > 0f

            // Auto-advance autopilot safely after brief arrival check if gate is clear
            if (s.autopilotActive && s.autopilotRoute.isNotEmpty() && s.flightMode == FlightMode.IDLE) {
                val hasThreat = s.entities.any { it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE }
                if (hasThreat) {
                    s = s.copy(
                        autopilotActive = false,
                        dangerAlertText = "GATECAMP! Autopilot disengaged â€” burn out or crash gate!",
                        logs = appendLog(s.logs, "Autopilot paused: Hostile gatecamp / bubble detected on gate!", 0xFFEF4444)
                    )
                } else if (cloakSec <= 4.0f) {
                    val nextSysId = s.autopilotRoute.first()
                    val gateSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STARGATE && it.targetSystemId == nextSysId }
                    if (gateSite != null) {
                        cloakSec = 0f
                        pendingWarpSite = gateSite
                        pendingAutoJumpAfterWarp = nextSysId
                        pendingAutoDockOnWarp = false
                        return@updateAndGet s.copy(
                            flightMode = FlightMode.ALIGNING,
                            alignProgress = 0f,
                            warpProgress = 0f,
                            warpDistanceTotalAu = gateSite.distanceAu,
                            warpDistanceRemainingAu = gateSite.distanceAu,
                            warpTargetSiteName = gateSite.name,
                            gateCloakRemainingSec = 0f,
                            dangerAlertText = null
                        )
                    }
                }
            }

            tickWarpAndTransit(s, dt, maxSpeed)?.let { return@updateAndGet it }
            // Capacitor recharge (EVE peak-recharge curve + 1.45x boost during 30s gate-entry invuln)
            val capFrac = (s.capacitor / s.maxCapacitor).coerceIn(0f, 1f)
            val invulnCapBoost = if (cloakSec > 0f) 1.45f else 1.0f
            val baseCapPerSec = (s.maxCapacitor / s.activeShip.capRechargeSec.coerceAtLeast(10f))
            val capRechargeRate = baseCapPerSec * (2.5f * sqrt(capFrac.coerceAtLeast(0.04f)) * (1f - capFrac * 0.65f) + 0.35f) * invulnCapBoost
            var nextCap = (s.capacitor + capRechargeRate * dt).coerceAtMost(s.maxCapacitor)

            // Passive shield regeneration
            val shieldRegen = s.maxShield * 0.012f * dt
            var nextShield = (s.shield + shieldRegen).coerceAtMost(s.maxShield)
            var nextPlayerPaintedTimer = (s.playerTargetPaintedTimer - dt).coerceAtLeast(0f)
            var nextPlayerPaintedStrength = if (nextPlayerPaintedTimer > 0f) s.playerTargetPaintStrength else 0f
            var nextPlayerDisruptedTimer = (s.playerSensorDisruptedTimer - dt).coerceAtLeast(0f)
            var nextPlayerDisruptStrength = if (nextPlayerDisruptedTimer > 0f) s.playerSensorDisruptStrength else 0f
            var nextPlayerJammedTimer = (s.playerEcmJammedTimer - dt).coerceAtLeast(0f)
            var nextPlayerEcmImmunityTimer = (s.playerEcmImmunityTimer - dt).coerceAtLeast(0f)
            var nextPlayerEccmTimer = (s.playerEccmActiveTimer - dt).coerceAtLeast(0f)
            var nextArmor = s.armor
            var nextHull = s.hull

            // Ship movement (approach / orbit / keep at range)
            val bastionActive = s.modules.any { it.active && it.moduleId == "bastion_mk1" }
            var shipX = s.shipX
            var shipY = s.shipY
            var shipZ = s.shipZ
            var shipYaw = s.shipYaw
            var shipSpeed = if (bastionActive) 0f else s.shipSpeedMs
            val target = s.entities.firstOrNull { it.id == s.selectedEntityId }
                ?: s.entities.firstOrNull { it.id in s.lockedEntityIds }

            if (bastionActive) {
                shipSpeed = 0f
            } else when (s.flightMode) {
                FlightMode.APPROACH -> {
                    if (target != null) {
                        val dx = target.x - shipX
                        val dz = target.z - shipZ
                        val dist = hypot(dx, dz).coerceAtLeast(0.01f)
                        val desiredStop = target.radius + 1.8f
                        if (dist > desiredStop) {
                            shipYaw = lerpAngle(shipYaw, atan2(dx, dz), (dt * 7.5f).coerceAtMost(1f))
                            shipSpeed = lerp(shipSpeed, maxSpeed, dt * 2.5f)
                            val move = (shipSpeed / 100f) * dt
                            shipX += (dx / dist) * move
                            shipZ += (dz / dist) * move
                        } else {
                            shipSpeed = lerp(shipSpeed, 0f, dt * 3f)
                        }
                    } else {
                        shipSpeed = lerp(shipSpeed, 0f, dt * 2f)
                    }
                }
                FlightMode.ORBIT -> {
                    if (target != null) {
                        val dx = shipX - target.x
                        val dz = shipZ - target.z
                        val dist = hypot(dx, dz).coerceAtLeast(0.1f)
                        val desiredOrbit = (s.settings.orbitRangeKm * 0.65f).coerceAtLeast(target.radius + 2.8f)
                        val radialErr = (desiredOrbit - dist).coerceIn(-3f, 3f)
                        val tx = -dz / dist
                        val tz = dx / dist
                        val rx = dx / dist
                        val rz = dz / dist
                        val vx = tx + rx * (radialErr * 0.35f)
                        val vz = tz + rz * (radialErr * 0.35f)
                        val vn = hypot(vx, vz).coerceAtLeast(0.01f)
                        shipYaw = lerpAngle(shipYaw, atan2(vx, vz), (dt * 7.5f).coerceAtMost(1f))
                        shipSpeed = lerp(shipSpeed, maxSpeed * 0.9f, dt * 2.5f)
                        val move = (shipSpeed / 100f) * dt
                        shipX += (vx / vn) * move
                        shipZ += (vz / vn) * move
                    } else {
                        shipSpeed = lerp(shipSpeed, 0f, dt * 2f)
                    }
                }
                FlightMode.KEEP_AT_RANGE -> {
                    if (target != null) {
                        val dx = target.x - shipX
                        val dz = target.z - shipZ
                        val dist = hypot(dx, dz).coerceAtLeast(0.01f)
                        val desired = s.settings.orbitRangeKm * 0.7f
                        val err = dist - desired
                        if (abs(err) > 0.8f) {
                            val dir = if (err > 0) 1f else -1f
                            shipYaw = lerpAngle(shipYaw, atan2(dx * dir, dz * dir), (dt * 7.5f).coerceAtMost(1f))
                            shipSpeed = lerp(shipSpeed, maxSpeed * 0.85f, dt * 2.5f)
                            val move = (shipSpeed / 100f) * dt
                            shipX += (dx / dist) * dir * move
                            shipZ += (dz / dist) * dir * move
                        } else {
                            shipSpeed = lerp(shipSpeed, 0f, dt * 3f)
                        }
                    }
                }
                FlightMode.MOVE_TO_POINT -> {
                    val dx = s.moveTargetX - shipX
                    val dz = s.moveTargetZ - shipZ
                    val dist = hypot(dx, dz)
                    if (dist < 1.2f) {
                        s = s.copy(flightMode = FlightMode.IDLE)
                        shipSpeed = lerp(shipSpeed, 0f, dt * 3f)
                    } else {
                        val desiredYaw = atan2(dx, dz)
                        var diff = desiredYaw - shipYaw
                        while (diff > PI.toFloat()) diff -= (PI * 2.0).toFloat()
                        while (diff < -PI.toFloat()) diff += (PI * 2.0).toFloat()
                        shipYaw += diff * min(1f, dt * 3.8f)
                        val targetSpd = if (dist < 4.0f) maxSpeed * (dist / 4.0f).coerceIn(0.25f, 1f) else maxSpeed
                        shipSpeed = lerp(shipSpeed, targetSpd, dt * 2.5f)
                        val move = (shipSpeed / 100f) * dt
                        shipX += sin(shipYaw) * move
                        shipZ += cos(shipYaw) * move
                    }
                }
                FlightMode.MANUAL_FORWARD -> {
                    shipSpeed = lerp(shipSpeed, maxSpeed, dt * 2.5f)
                    val move = (shipSpeed / 100f) * dt
                    shipX += sin(shipYaw) * move
                    shipZ += cos(shipYaw) * move
                }
                else -> {
                    shipSpeed = lerp(shipSpeed, 0f, dt * 2.5f)
                }
            }

            // Mutable working copies for entities, beams, explosions, cargo, credits, wealth, logs
            val entities = s.entities.toMutableList()
            val beams = s.beams.toMutableList()
            val explosions = s.explosions.toMutableList()
            val floatingTexts = s.floatingTexts.toMutableList()
            val missiles = s.missiles.toMutableList()
            var cameraShake = s.cameraShakeIntensity
            fun addFloatText(x: Float, y: Float, z: Float, text: String, r: Float, g: Float, b: Float, isCrit: Boolean = false, isPlayerHit: Boolean = false, maxAge: Float = 1.05f) {
                if (floatingTexts.size >= 24) floatingTexts.removeAt(0)
                val jx = (Random.nextFloat() - 0.5f) * 1.1f
                val jy = Random.nextFloat() * 0.6f
                val jz = (Random.nextFloat() - 0.5f) * 1.1f
                floatingTexts.add(FloatingTextVfx(x + jx, y + jy, z + jz, text, r, g, b, 0f, maxAge, isCrit, isPlayerHit))
            }
            fun addShake(amount: Float) {
                cameraShake = max(cameraShake, amount).coerceAtMost(0.45f)
            }
            val oreHold = s.oreHold.toMutableMap()
            val lootHold = s.lootHold.toMutableMap()
            var credits = s.credits
            var wealth = s.wealth
            var logs = s.logs
            var lockedIds = s.lockedEntityIds.toMutableList()
            var selectedId = s.selectedEntityId
            var conqueredSystems = s.conqueredSystems
            var regionStandings = s.regionStandings

            // Skill & passive module multipliers
            val passiveMiningMult = 1f + s.modules.sumOf { m ->
                val def = GameCatalog.moduleById[m.moduleId]
                if (def?.category == ModuleCategory.MINING_UPGRADE) def.powerValue.toDouble() else 0.0
            }.toFloat()
            val passiveWeaponMult = 1f + s.modules.sumOf { m ->
                val def = GameCatalog.moduleById[m.moduleId]
                if (def?.category == ModuleCategory.WEAPON_UPGRADE) def.powerValue.toDouble() else 0.0
            }.toFloat()
            val miningSkillMult = 1f + ((s.skillLevels[SkillType.MINING] ?: 1) - 1) * 0.10f
            val stripSkillMult = 1f + ((s.skillLevels[SkillType.STRIP_MINING] ?: 1) - 1) * 0.12f
            val gunnerySkillMult = 1f + ((s.skillLevels[SkillType.GUNNERY] ?: 1) - 1) * 0.08f
            val shieldSkillMult = 1f + ((s.skillLevels[SkillType.SHIELD_OPS] ?: 1) - 1) * 0.08f
            val armorSkillMult = 1f + ((s.skillLevels[SkillType.ARMOR_OPS] ?: 1) - 1) * 0.08f
            val sovSkillMult = 1f + ((s.skillLevels[SkillType.SOVEREIGNTY] ?: 1) - 1) * 0.15f

            val updatedModules = s.modules.map { modState ->
                val def = GameCatalog.moduleById[modState.moduleId] ?: return@map modState
                if (def.cycleSeconds <= 0f || !modState.active) {
                    return@map modState.copy(cycleProgress = 0f)
                }

                // Target validation for targeted modules
                var modTarget: SpaceEntity? = null
                when (def.category) {
                    ModuleCategory.MINING_LASER, ModuleCategory.STRIP_MINER, ModuleCategory.ICE_HARVESTING -> {
                        modTarget = entities.firstOrNull { it.id == modState.targetEntityId && it.type == EntityType.ASTEROID }
                            ?: entities.firstOrNull { it.id == selectedId && it.type == EntityType.ASTEROID && it.id in lockedIds }
                            ?: entities.firstOrNull { it.id in lockedIds && it.type == EntityType.ASTEROID }
                            ?: entities.filter { it.type == EntityType.ASTEROID }.minByOrNull { hypot(it.x - shipX, it.z - shipZ) }
                        if (modTarget == null) {
                            return@map modState.copy(active = false, cycleProgress = 0f, targetEntityId = null)
                        }
                        if (modTarget.id !in lockedIds && lockedIds.size < s.activeShip.maxTargets) {
                            lockedIds.add(modTarget.id)
                        }
                        if (selectedId == null) selectedId = modTarget.id
                        // Continuous mining / cryo-harvesting beam stream VFX while active
                        val isIceBeam = def.category == ModuleCategory.ICE_HARVESTING
                        val beamId = "mine_${modState.slotIndex}"
                        beams.removeAll { it.id == beamId }
                        beams.add(
                            ActiveBeamVfx(
                                id = beamId,
                                fromX = shipX, fromY = shipY, fromZ = shipZ,
                                toX = modTarget.x, toY = modTarget.y, toZ = modTarget.z,
                                r = if (isIceBeam) 0.20f else 1.00f,
                                g = if (isIceBeam) 0.88f else 0.78f,
                                b = if (isIceBeam) 1.00f else 0.12f,
                                width = if (isIceBeam) 2.6f else if (def.category == ModuleCategory.STRIP_MINER) 2.4f else 1.6f,
                                isMining = true,
                                ttl = 0.06f,
                                isSwirl = true
                            )
                        )
                    }
                    ModuleCategory.TURRET, ModuleCategory.MISSILE,
                    ModuleCategory.TARGET_PAINTER, ModuleCategory.SENSOR_DISRUPTOR, ModuleCategory.ECM_JAMMER -> {
                        fun isFriendly(e: SpaceEntity) = e.type == EntityType.NPC_MINER || e.type == EntityType.NPC_ALLY
                        fun isHostile(e: SpaceEntity) = e.type == EntityType.PIRATE_RAT || e.type == EntityType.WARP_BUBBLE
                        modTarget = entities.firstOrNull { it.id == modState.targetEntityId && (isHostile(it) || (s.friendlyFireWarningAccepted && isFriendly(it))) }
                            ?: entities.firstOrNull { it.id == selectedId && (isHostile(it) || (s.friendlyFireWarningAccepted && isFriendly(it))) && it.id in lockedIds }
                            ?: entities.firstOrNull { it.id in lockedIds && isHostile(it) }
                            ?: entities.filter { isHostile(it) }.minByOrNull { hypot(it.x - shipX, it.z - shipZ) }
                        if (modTarget == null) {
                            return@map modState.copy(active = false, cycleProgress = 0f, targetEntityId = null)
                        }
                        if (modTarget.id !in lockedIds && lockedIds.size < s.activeShip.maxTargets) {
                            lockedIds.add(modTarget.id)
                        }
                        if (selectedId == null) selectedId = modTarget.id
                    }
                    ModuleCategory.STASH_ANALYZER -> {
                        modTarget = entities.firstOrNull { it.id == selectedId && it.type == EntityType.STASH }
                            ?: entities.firstOrNull { it.type == EntityType.STASH }
                        if (modTarget == null) {
                            return@map modState.copy(active = false, cycleProgress = 0f)
                        }
                    }
                    ModuleCategory.SECTOR_CLAIM_LINK -> {
                        val beacon = entities.firstOrNull { it.type == EntityType.SOV_BEACON && it.crackProgress < 1f }
                        val ratsAlive = entities.any { it.type == EntityType.PIRATE_RAT }
                        val alreadyOwned = conqueredSystems.containsKey(s.currentSystemId)
                        val beamId = "claim_${modState.slotIndex}"
                        if (beacon == null || ratsAlive || alreadyOwned) {
                            beams.removeAll { it.id == beamId }
                            return@map modState.copy(cycleProgress = 0f)
                        }
                        val dBeacon = (hypot(beacon.x - shipX, beacon.z - shipZ) - beacon.radius).coerceAtLeast(0f)
                        val claimRange = maxOf(25f, def.rangeKm)
                        if (dBeacon > claimRange) {
                            beams.removeAll { it.id == beamId }
                            return@map modState.copy(cycleProgress = 0f)
                        }
                        beams.removeAll { it.id == beamId }
                        beams.add(
                            ActiveBeamVfx(
                                id = beamId,
                                fromX = shipX, fromY = shipY, fromZ = shipZ,
                                toX = beacon.x, toY = beacon.y, toZ = beacon.z,
                                r = 1.00f, g = 0.78f, b = 0.12f,
                                width = 2.4f,
                                isMining = true,
                                ttl = 0.25f,
                                isSwirl = true
                            )
                        )
                        val idx = entities.indexOfFirst { it.id == beacon.id }
                        if (idx >= 0) {
                            val np = (beacon.crackProgress + 0.25f * sovSkillMult * dt).coerceAtMost(1f)
                            if (np >= 1f) {
                                entities[idx] = beacon.copy(crackProgress = 1f, name = "${s.currentSystem.name} Sovereignty [CLAIMED]")
                                beams.removeAll { it.id == beamId }
                                if (!conqueredSystems.containsKey(s.currentSystemId)) {
                                    conqueredSystems = conqueredSystems + (s.currentSystemId to ConqueredSystemState(s.currentSystemId))
                                    logs = appendLog(logs, "CONQUEST COMPLETE! ${s.currentSystem.name} is now under your sovereignty!", 0xFFF38020)
                                }
                                return@map modState.copy(cycleProgress = 0f)
                            } else {
                                entities[idx] = beacon.copy(crackProgress = np)
                                return@map modState.copy(cycleProgress = np)
                            }
                        }
                        return@map modState.copy(cycleProgress = 0f)
                    }
                    else -> {}
                }

                // Advance cycle
                var nextProg = modState.cycleProgress + dt / def.cycleSeconds
                if (nextProg >= 1f) {
                    // Smart shield booster: stays online at 0 cap cost when shields are already full
                    if (def.category == ModuleCategory.SHIELD_BOOSTER && nextShield >= s.maxShield - 0.5f) {
                        return@map modState.copy(active = true, cycleProgress = 0f)
                    }
                    // Scaled cap drain: 2 shields tight (96%), all shields + AB/MWD drains any ship
                    val effectiveCapCost = when (def.category) {
                        ModuleCategory.SHIELD_BOOSTER -> maxOf(def.capCost, baseCapPerSec * def.cycleSeconds * 0.48f)
                        ModuleCategory.AFTERBURNER    -> maxOf(def.capCost, baseCapPerSec * def.cycleSeconds * 0.42f)
                        ModuleCategory.MICROWARPDRIVE -> maxOf(def.capCost, baseCapPerSec * def.cycleSeconds * 0.68f)
                        else                          -> def.capCost
                    }
                    // Check capacitor
                    if (nextCap < effectiveCapCost) {
                        return@map modState.copy(active = false, cycleProgress = 0f)
                    }
                    nextCap = (nextCap - effectiveCapCost).coerceAtLeast(0f)
                    nextProg -= 1f

                    when (def.category) {
                        ModuleCategory.MINING_LASER, ModuleCategory.STRIP_MINER, ModuleCategory.ICE_HARVESTING -> {
                            val rock = modTarget
                            if (rock != null && rock.oreType != null) {
                                val usedM3 = oreHold.entries.sumOf { (o, q) -> o.volumeM3 * q } +
                                    s.moonHold.entries.sumOf { (m, q) -> m.volumeM3 * q } +
                                    lootHold.values.sum() * 2.0
                                val freeM3 = (s.oreHoldCapacityM3() - usedM3).coerceAtLeast(0.0)
                                if (freeM3 < rock.oreType.volumeM3) {
                                    logs = appendLog(logs, "Ore Hold FULL! Return to station to sell or refine.", 0xFFFAAD3F)
                                    return@map modState.copy(active = false, cycleProgress = 0f)
                                }
                                val shipBonus = 1f + s.activeShip.miningBonusPct / 100f
                                val skMult = if (def.category == ModuleCategory.STRIP_MINER) stripSkillMult else miningSkillMult
                                // Cryo Harvesters can still mine regular ore, but at reduced yield (55%) compared to Ice
                                val cryoOrePenalty = if (def.category == ModuleCategory.ICE_HARVESTING && !rock.oreType.isIce) 0.55f else 1f
                                val yieldM3 = def.powerValue * shipBonus * skMult * passiveMiningMult * cryoOrePenalty
                                val maxByHold = (freeM3 / rock.oreType.volumeM3).toInt()
                                val minedUnits = (yieldM3 / rock.oreType.volumeM3).toInt()
                                    .coerceAtLeast(1)
                                    .coerceAtMost(rock.remainingUnits)
                                    .coerceAtMost(maxByHold)
                                if (minedUnits > 0) {
                                    oreHold[rock.oreType] = (oreHold[rock.oreType] ?: 0) + minedUnits
                                    val actualM3 = minedUnits * rock.oreType.volumeM3
                                    wealth = wealth.copy(totalOreMinedM3 = wealth.totalOreMinedM3 + actualM3)
                                    addFloatText(
                                        rock.x, rock.y + rock.radius * 0.6f, rock.z,
                                        "+$minedUnits ${rock.oreType.displayName}",
                                        (rock.oreType.colorR + 0.25f).coerceAtMost(1f),
                                        (rock.oreType.colorG + 0.25f).coerceAtMost(1f),
                                        (rock.oreType.colorB + 0.25f).coerceAtMost(1f),
                                        maxAge = 1.15f
                                    )
                                    val idx = entities.indexOfFirst { it.id == rock.id }
                                    if (idx >= 0) {
                                        val rem = rock.remainingUnits - minedUnits
                                        if (rem <= 0) {
                                            addShake(0.16f)
                                            entities.removeAt(idx)
                                            lockedIds.remove(rock.id)
                                            explosions.add(ExplosionVfx(rock.x, rock.y, rock.z, rock.radius * 1.4f, rock.oreType.colorR, rock.oreType.colorG, rock.oreType.colorB, 0f, 0.8f))
                                            logs = appendLog(logs, "Depleted ${rock.name} (+$minedUnits ${rock.oreType.displayName}).", 0xFFFAAD3F)
                                            // Auto-lock next asteroid if enabled!
                                            if (s.settings.autoMineNext) {
                                                val nextRock = entities
                                                    .filter { it.type == EntityType.ASTEROID && it.id !in lockedIds }
                                                    .minByOrNull { hypot(it.x - shipX, it.z - shipZ) }
                                                if (nextRock != null) {
                                                    lockedIds.add(nextRock.id)
                                                    selectedId = nextRock.id
                                                }
                                            }
                                        } else {
                                            entities[idx] = rock.copy(remainingUnits = rem)
                                        }
                                    }
                                }
                            }
                        }

                        ModuleCategory.SMARTBOMB -> {
                            if (!isCloaked) {
                                val shipBonus = 1f + s.activeShip.combatBonusPct / 100f
                                val aoeDmg = def.powerValue * shipBonus * gunnerySkillMult * passiveWeaponMult
                                val aoeRange = def.rangeKm
                                val targets = entities.filter {
                                    (it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE) &&
                                        hypot(it.x - shipX, it.z - shipZ) <= aoeRange
                                }
                                explosions.add(ExplosionVfx(shipX, shipY, shipZ, aoeRange * 0.75f, 1.0f, 0.62f, 0.16f, 0f, 1.15f))
                                addShake(0.28f)
                                for (t in targets) {
                                    beams.add(
                                        ActiveBeamVfx(
                                            id = "nova_${t.id}_$tickCounter",
                                            fromX = shipX, fromY = shipY, fromZ = shipZ,
                                            toX = t.x, toY = t.y, toZ = t.z,
                                            r = 1.0f, g = 0.58f, b = 0.16f, width = 3.2f, isMining = false, ttl = 0.45f
                                        )
                                    )
                                    applyDamageToRat(entities, t.id, aoeDmg, explosions, lockedIds, floatingTexts, ::addShake, DamageType.EXPLOSIVE, def.armorPenetration, "NOVA")
                                }
                                if (targets.isNotEmpty()) {
                                    logs = appendLog(logs, "NOVA SMARTBOMB DETONATED! Blasted ${targets.size} ship(s) within ${aoeRange.toInt()} km for ~${aoeDmg.toInt()} Explosive dmg!", 0xFFFAAD3F)
                                }
                            }
                        }

                        ModuleCategory.TURRET, ModuleCategory.MISSILE -> {
                            if (s.playerEcmJammedTimer <= 0f) {
                                val rat = modTarget
                                if (rat != null) {
                                    val distKm = (hypot(rat.x - shipX, rat.z - shipZ) - rat.radius).coerceAtLeast(0f) * 1.6f
                                    val rangeMult = if (s.playerSensorDisruptedTimer > 0f) (1f - s.playerSensorDisruptStrength) else 1f
                                    val effectiveRange = def.rangeKm * rangeMult
                                    val shipBonus = 1f + s.activeShip.combatBonusPct / 100f
                                    val baseDmg = def.powerValue * shipBonus * gunnerySkillMult * passiveWeaponMult
                                    val (hitMult, hitLabel) = computePlayerWeaponAccuracy(s, def, rat, distKm, effectiveRange)
                                    if (def.category == ModuleCategory.MISSILE) {
                                        val midX = (shipX + rat.x) * 0.5f
                                        val midY = (shipY + rat.y) * 0.5f
                                        val midZ = (shipZ + rat.z) * 0.5f
                                        val dx = rat.x - shipX
                                        val dz = rat.z - shipZ
                                        val len = hypot(dx, dz).coerceAtLeast(0.1f)
                                        val perpX = -dz / len
                                        val perpZ = dx / len
                                        val spread = (len * 0.24f).coerceIn(1.8f, 6.5f)
                                        for (k in 0 until 3) {
                                            val side = if (k == 0) -1f else if (k == 1) 1f else 0f
                                            val arcY = if (k == 2) spread * 0.72f else spread * 0.32f
                                            if (missiles.size >= 36) missiles.removeAt(0)
                                            missiles.add(
                                                MissileVfx(
                                                    startX = shipX + perpX * side * 0.45f,
                                                    startY = shipY + (if (k == 2) 0.35f else 0f),
                                                    startZ = shipZ + perpZ * side * 0.45f,
                                                    ctrlX = midX + perpX * side * spread,
                                                    ctrlY = midY + arcY,
                                                    ctrlZ = midZ + perpZ * side * spread,
                                                    endX = rat.x, endY = rat.y, endZ = rat.z,
                                                    targetEntityId = rat.id,
                                                    age = 0f,
                                                    flightDuration = 0.54f + k * 0.09f,
                                                    r = 1.0f, g = 0.56f, b = 0.16f
                                                )
                                            )
                                        }
                                    } else {
                                        val (br, bg, bb, bw, bttl) = when (def.id) {
                                            "rail_mk2" -> floatArrayOf(0.45f, 0.88f, 1.0f, 0.9f, 0.22f)
                                            "tachyon_mk3" -> floatArrayOf(0.86f, 0.36f, 1.0f, 2.6f, 0.56f)
                                            "capital_siege_mk1" -> floatArrayOf(1.0f, 0.40f, 0.08f, 4.8f, 0.72f)
                                            else -> floatArrayOf(1.0f, 0.28f, 0.18f, 1.5f, 0.28f)
                                        }
                                        beams.add(
                                            ActiveBeamVfx(
                                                id = "wpn_${modState.slotIndex}_${tickCounter}",
                                                fromX = shipX, fromY = shipY, fromZ = shipZ,
                                                toX = rat.x, toY = rat.y, toZ = rat.z,
                                                r = br, g = bg, b = bb,
                                                width = bw,
                                                isMining = false,
                                                ttl = bttl
                                            )
                                        )
                                        if (def.id == "rail_mk2" && hitMult > 0f) {
                                            explosions.add(ExplosionVfx(rat.x, rat.y, rat.z, 0.55f, 0.55f, 0.92f, 1.0f, 0f, 0.20f))
                                        } else if (def.id == "capital_siege_mk1") {
                                            addShake(0.12f)
                                        }
                                    }
                                    if (hitMult <= 0f) {
                                        if (floatingTexts.size >= 24) floatingTexts.removeAt(0)
                                        floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius * 0.7f, rat.z, "MISS", 0.65f, 0.68f, 0.74f, 0f, 0.75f, false, false))
                                    } else {
                                        if ((rat.type == EntityType.NPC_MINER || rat.type == EntityType.NPC_ALLY) && attackedFriendlyIds.add(rat.id)) {
                                            val (nextSt, nextLogs) = recordFriendlyCrime(s.currentSystem, regionStandings, entities, logs, shipX, shipY, shipZ, killed = false)
                                            regionStandings = nextSt
                                            logs = nextLogs
                                        }
                                        val killRes = applyDamageToRat(entities, rat.id, baseDmg * hitMult, explosions, lockedIds, floatingTexts, ::addShake, def.damageType, def.armorPenetration, hitLabel)
                                        if (killRes != null) {
                                            if (killRes.type == EntityType.NPC_MINER || killRes.type == EntityType.NPC_ALLY) {
                                                val (nextSt, nextLogs) = recordFriendlyCrime(s.currentSystem, regionStandings, entities, logs, shipX, shipY, shipZ, killed = true)
                                                regionStandings = nextSt
                                                logs = nextLogs
                                            }
                                            if (killRes.type == EntityType.WARP_BUBBLE) {
                                                logs = appendLog(logs, "Destroyed ${killRes.name}! Interdiction collapsed.", 0xFF22C55E)
                                            } else {
                                                var earned = (killRes.bountyCr * s.incomeMultiplier).toLong()
                                                logs = appendLog(logs, "Destroyed ${killRes.name}! Bounty: +${formatCr(earned)}", 0xFF22C55E)
                                                // Multi-wave PvE Anomaly reinforcements: coordinated multi-role NPC fleets!
                                                if (s.currentSiteId.startsWith("anom_")) {
                                                    val remainingRats = entities.count { it.type == EntityType.PIRATE_RAT }
                                                    val siteTier = s.warpSites.firstOrNull { it.id == s.currentSiteId }?.difficultyTier ?: 2
                                                    if (remainingRats <= 1 && s.anomalyWaveNumber < s.anomalyMaxWaves) {
                                                        val nextWave = s.anomalyWaveNumber + 1
                                                        val isFinal = nextWave == s.anomalyMaxWaves
                                                        val sysSec = s.currentSystem.security
                                                        val waveRoles = when {
                                                            sysSec >= 0.7 -> if (isFinal) {
                                                                mutableListOf(EnemyRole.COMMANDER, EnemyRole.INTERCEPTOR)
                                                            } else {
                                                                mutableListOf(EnemyRole.SKIRMISHER, EnemyRole.BRAWLER)
                                                            }
                                                            sysSec > 0.0 -> if (isFinal) {
                                                                mutableListOf(EnemyRole.COMMANDER, EnemyRole.BRAWLER, EnemyRole.SNIPER, EnemyRole.INTERCEPTOR)
                                                            } else {
                                                                mutableListOf(EnemyRole.BRAWLER, EnemyRole.SKIRMISHER, EnemyRole.INTERCEPTOR)
                                                            }
                                                            else -> {
                                                                val wr = if (isFinal) {
                                                                    mutableListOf(EnemyRole.COMMANDER, EnemyRole.LOGISTICS, EnemyRole.EWAR, EnemyRole.SNIPER, EnemyRole.BRAWLER, EnemyRole.INTERCEPTOR)
                                                                } else {
                                                                    mutableListOf(EnemyRole.BRAWLER, EnemyRole.SKIRMISHER, EnemyRole.INTERCEPTOR, EnemyRole.EWAR, EnemyRole.LOGISTICS)
                                                                }
                                                                if (isFinal && siteTier >= 3) {
                                                                    wr.add(EnemyRole.SNIPER)
                                                                    wr.add(EnemyRole.INTERCEPTOR)
                                                                }
                                                                wr
                                                            }
                                                        }
                                                        val rng = Random
                                                        for (wi in waveRoles.indices) {
                                                            val angle = (wi.toFloat() / waveRoles.size) * (PI * 2f).toFloat() + rng.nextFloat() * 0.35f
                                                            val wTier = if (sysSec >= 0.7) 1 else (siteTier + (nextWave - 2)).coerceIn(1, 5)
                                                            val spawnDist = if (waveRoles[wi] == EnemyRole.SNIPER || waveRoles[wi] == EnemyRole.EWAR || waveRoles[wi] == EnemyRole.LOGISTICS) 25f else 19f
                                                            val isApex = isFinal && wi == 0 && s.currentSystemId == "apex_throne"
                                                            val role = if (isApex) EnemyRole.DREADNOUGHT else waveRoles[wi]
                                                            var rat = createPirateRat("rat_${s.currentSiteId}_w${nextWave}_$wi", wTier, cos(angle) * spawnDist, sin(angle) * spawnDist - 12f, rng, isApexBoss = isApex, roleOverride = role)
                                                            if (sysSec >= 0.7) {
                                                                rat = rat.copy(dps = rat.dps * 0.52f, shield = rat.shield * 0.65f, maxShield = rat.maxShield * 0.65f, armor = rat.armor * 0.65f, maxArmor = rat.maxArmor * 0.65f, hull = rat.hull * 0.65f, maxHull = rat.maxHull * 0.65f)
                                                            }
                                                            entities.add(rat)
                                                            spawnWormholeVfx(explosions, rat.x, rat.y, rat.z, isHostile = true, scale = rat.radius * 3.8f)
                                                        }
                                                        val waveMsg = if (isFinal) "FINAL WAVE ($nextWave/${s.anomalyMaxWaves}) â€” COORDINATED FLEET & COMMANDER ON GRID!" else "WAVE $nextWave/${s.anomalyMaxWaves} â€” EWAR & LOGISTICS WING WARPING IN!"
                                                        logs = appendLog(logs, waveMsg, 0xFFFAAD3F)
                                                    } else if (remainingRats == 0) {
                                                        val sysOres = s.currentSystem.availableOres()
                                                        val avgOreCrPerM3 = if (sysOres.isNotEmpty()) {
                                                            sysOres.map { o -> (o.basePrice / o.volumeM3.coerceAtLeast(0.1)) * s.currentSystem.marketPriceMultiplier }.average()
                                                        } else 85.0
                                                        val oneLoadValueCr = (avgOreCrPerM3 * s.activeShip.equivalentMiningHoldM3).toLong()
                                                        val clearBonus = maxOf(oneLoadValueCr, 55_000L * siteTier * siteTier)
                                                        earned += clearBonus
                                                        if (siteTier >= 3) {
                                                            val drop = if (siteTier >= 4 && Random.nextFloat() < 0.45f) LootItemType.FACTION_DATACORE else LootItemType.ANCIENT_CORE
                                                            lootHold[drop] = (lootHold[drop] ?: 0) + 1
                                                            logs = appendLog(logs, "ANOMALY CLEARED! Bonus: +${formatCr(clearBonus)} + 1x ${drop.displayName}!", 0xFFFAAD3F)
                                                        } else {
                                                            logs = appendLog(logs, "ANOMALY CLEARED! Completion Bonus: +${formatCr(clearBonus)}!", 0xFFFAAD3F)
                                                        }
                                                    }
                                                }
                                                credits += earned
                                                wealth = wealth.copy(
                                                    lifetimeRattingCr = wealth.lifetimeRattingCr + earned,
                                                    sessionEarnedCr = wealth.sessionEarnedCr + earned,
                                                    totalRatsDestroyed = wealth.totalRatsDestroyed + 1
                                                )
                                            }
                                        }
                                    }
                                }
                            }
                        }

                        ModuleCategory.TARGET_PAINTER, ModuleCategory.SENSOR_DISRUPTOR, ModuleCategory.ECM_JAMMER, ModuleCategory.SHIELD_SIPHON -> {
                            if (s.playerEcmJammedTimer <= 0f) {
                                val rat = modTarget
                                if (rat != null && rat.type == EntityType.PIRATE_RAT) {
                                    val idx = entities.indexOfFirst { it.id == rat.id }
                                    val distKm = (hypot(rat.x - shipX, rat.z - shipZ) - rat.radius).coerceAtLeast(0f) * 1.6f
                                    if (idx >= 0 && distKm <= def.rangeKm + 6f) {
                                        when (def.category) {
                                            ModuleCategory.TARGET_PAINTER -> {
                                                entities[idx] = rat.copy(
                                                    targetPaintedTimer = def.cycleSeconds + 2.0f,
                                                    targetPaintStrength = max(rat.targetPaintStrength, def.powerValue)
                                                )
                                                beams.add(ActiveBeamVfx("ewar_${modState.slotIndex}_$tickCounter", shipX, shipY, shipZ, rat.x, rat.y, rat.z, 1.0f, 0.25f, 0.82f, 1.4f, true, 0.65f))
                                                floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "PAINTED +${(def.powerValue * 100).toInt()}%", 1.0f, 0.35f, 0.85f, 0f, 1.05f))
                                            }
                                            ModuleCategory.SENSOR_DISRUPTOR -> {
                                                entities[idx] = rat.copy(
                                                    sensorDisruptedTimer = def.cycleSeconds + 2.0f,
                                                    sensorDisruptStrength = max(rat.sensorDisruptStrength, def.powerValue)
                                                )
                                                beams.add(ActiveBeamVfx("ewar_${modState.slotIndex}_$tickCounter", shipX, shipY, shipZ, rat.x, rat.y, rat.z, 0.55f, 0.35f, 1.0f, 1.4f, true, 0.65f))
                                                floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "DISRUPTED", 0.62f, 0.48f, 1.0f, 0f, 1.05f))
                                            }
                                            ModuleCategory.ECM_JAMMER -> {
                                                beams.add(ActiveBeamVfx("ewar_${modState.slotIndex}_$tickCounter", shipX, shipY, shipZ, rat.x, rat.y, rat.z, 0.20f, 0.92f, 0.98f, 1.8f, true, 0.55f))
                                                val resistChance = if (rat.isDreadnought) 0.75f else if (rat.role == EnemyRole.COMMANDER) 0.40f else 0.10f
                                                if (rat.ecmImmunityTimer > 0f || Random.nextFloat() < resistChance) {
                                                    floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "ECM RESIST", 0.65f, 0.72f, 0.80f, 0f, 0.95f))
                                                } else {
                                                    entities[idx] = rat.copy(
                                                        ecmJammedTimer = def.powerValue,
                                                        ecmImmunityTimer = def.powerValue + 5.5f
                                                    )
                                                    floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "STUNNED!", 0.22f, 0.95f, 1.0f, 0f, 1.15f, true))
                                                    logs = appendLog(logs, "ECM Jammer completely disabled ${rat.name} for ${def.powerValue}s!", 0xFF38BDF8)
                                                }
                                            }
                                            ModuleCategory.SHIELD_SIPHON -> {
                                                if (rat.shield > 0.5f) {
                                                    val drainRate = max(def.powerValue, rat.maxShield * 0.22f)
                                                    val drained = min(rat.shield, drainRate * max(0.5f, def.cycleSeconds))
                                                    entities[idx] = rat.copy(shield = (rat.shield - drained).coerceAtLeast(0f))
                                                    nextShield = (nextShield + drained).coerceAtMost(s.maxShield)
                                                    beams.add(ActiveBeamVfx("siphon_${modState.slotIndex}_$tickCounter", rat.x, rat.y, rat.z, shipX, shipY, shipZ, 0.22f, 0.88f, 1.0f, 2.2f, false, def.cycleSeconds + 0.35f, isElectric = true))
                                                    floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "-${drained.toInt()} SHD", 0.25f, 0.88f, 1.0f, 0f, 0.95f))
                                                    floatingTexts.add(FloatingTextVfx(shipX, shipY + 1.4f, shipZ, "+${drained.toInt()} SHD", 0.35f, 0.96f, 1.0f, 0f, 0.95f))
                                                } else {
                                                    floatingTexts.add(FloatingTextVfx(rat.x, rat.y + rat.radius + 0.8f, rat.z, "SHIELDS DEPLETED", 0.65f, 0.75f, 0.85f, 0f, 0.85f))
                                                }
                                            }
                                            else -> Unit
                                        }
                                    }
                                }
                            }
                        }

                        ModuleCategory.ECCM_ARRAY -> {
                            nextPlayerEccmTimer = def.cycleSeconds + 1.5f
                            if (nextPlayerPaintedTimer > 0f || nextPlayerDisruptedTimer > 0f || nextPlayerJammedTimer > 0f) {
                                nextPlayerPaintedTimer = 0f
                                nextPlayerDisruptedTimer = 0f
                                nextPlayerJammedTimer = 0f
                                floatingTexts.add(FloatingTextVfx(shipX, shipY + 1.8f, shipZ, "ECCM PURGE", 0.25f, 0.95f, 0.75f, 0f, 1.1f))
                                logs = appendLog(logs, "ECCM Countermeasures purged hostile EWAR locks!", 0xFF22C55E)
                            }
                        }

                        ModuleCategory.SHIELD_BOOSTER -> {
                            nextShield = (nextShield + def.powerValue * shieldSkillMult).coerceAtMost(s.maxShield)
                        }

                        ModuleCategory.ARMOR_REPAIRER -> {
                            nextArmor = (nextArmor + def.powerValue * armorSkillMult).coerceAtMost(s.maxArmor)
                        }

                        ModuleCategory.CAP_BATTERY -> {
                            nextCap = (nextCap + def.powerValue).coerceAtMost(s.maxCapacitor)
                        }

                        ModuleCategory.STASH_ANALYZER -> {
                            val stash = modTarget
                            if (stash != null) {
                                val idx = entities.indexOfFirst { it.id == stash.id }
                                if (idx >= 0) {
                                    val boost = 0.38f * (1f + ((s.skillLevels[SkillType.EXPLORATION] ?: 1) - 1) * 0.12f)
                                    val np = (stash.crackProgress + boost).coerceAtMost(1f)
                                    if (np >= 1f) {
                                        val reward = crackStashReward(stash, s, lootHold)
                                        val nextDrops = wealth.totalLootDrops + 1
                                        val jackpot = rollRareJackpot(nextDrops)
                                        credits += reward.credits + jackpot
                                        wealth = wealth.copy(
                                            lifetimeStashCr = wealth.lifetimeStashCr + reward.credits + jackpot,
                                            sessionEarnedCr = wealth.sessionEarnedCr + reward.credits + jackpot,
                                            totalStashesCracked = wealth.totalStashesCracked + 1,
                                            totalLootDrops = nextDrops
                                        )
                                        entities.removeAt(idx)
                                        lockedIds.remove(stash.id)
                                        logs = appendLog(logs, "Cracked ${stash.name}! ${reward.summary}", 0xFFFAAD3F)
                                        if (jackpot > 0L) {
                                            logs = appendLog(logs, "RARE JACKPOT DROP! Recovered ${formatCr(jackpot)} Encrypted Vault Key!", 0xFFFFD700)
                                        }
                                    } else {
                                        entities[idx] = stash.copy(crackProgress = np)
                                    }
                                }
                            }
                        }

                        ModuleCategory.SECTOR_CLAIM_LINK -> {
                            val beacon = modTarget
                            val ratsAlive = entities.any { it.type == EntityType.PIRATE_RAT }
                            if (beacon != null && !ratsAlive) {
                                val idx = entities.indexOfFirst { it.id == beacon.id }
                                if (idx >= 0) {
                                    val step = 0.25f * sovSkillMult
                                    val np = (beacon.crackProgress + step).coerceAtMost(1f)
                                    if (np >= 1f) {
                                        entities[idx] = beacon.copy(crackProgress = 1f, name = "${s.currentSystem.name} Sovereignty [CLAIMED]")
                                        if (!conqueredSystems.containsKey(s.currentSystemId)) {
                                            conqueredSystems = conqueredSystems + (s.currentSystemId to ConqueredSystemState(s.currentSystemId))
                                            logs = appendLog(logs, "CONQUEST COMPLETE! ${s.currentSystem.name} is now under your sovereignty!", 0xFFF38020)
                                        }
                                        return@map modState.copy(active = false, cycleProgress = 0f)
                                    } else {
                                        entities[idx] = beacon.copy(crackProgress = np)
                                    }
                                }
                            }
                        }

                        ModuleCategory.AUTO_LOOT -> {
                            val wrecks = entities.filter { it.type == EntityType.WRECK }
                            if (wrecks.isNotEmpty()) {
                                var totalCr = 0L
                                var lootedCount = 0
                                for (w in wrecks) {
                                    lootedCount++
                                    totalCr += w.lootCredits
                                    w.lootItems.forEach { (item, qty) ->
                                        lootHold[item] = (lootHold[item] ?: 0) + qty
                                    }
                                    w.lootOres.forEach { (ore, qty) ->
                                        oreHold[ore] = (oreHold[ore] ?: 0) + qty
                                    }
                                    beams.add(
                                        ActiveBeamVfx(
                                            id = "trac_${w.id}_${tickCounter}",
                                            fromX = shipX, fromY = shipY, fromZ = shipZ,
                                            toX = w.x, toY = w.y, toZ = w.z,
                                            r = 0.22f, g = 0.85f, b = 1.0f, width = 1.8f, isMining = true, ttl = 0.45f
                                        )
                                    )
                                }
                                entities.removeAll { it.type == EntityType.WRECK }
                                lockedIds.removeAll { id -> wrecks.any { it.id == id } }
                                if (selectedId in wrecks.map { it.id }) selectedId = null
                                var jackpotTotal = 0L
                                var drops = wealth.totalLootDrops
                                repeat(lootedCount) {
                                    drops++
                                    jackpotTotal += rollRareJackpot(drops)
                                }
                                credits += totalCr + jackpotTotal
                                wealth = wealth.copy(
                                    lifetimeRattingCr = wealth.lifetimeRattingCr + jackpotTotal,
                                    sessionEarnedCr = wealth.sessionEarnedCr + jackpotTotal,
                                    totalLootDrops = drops
                                )
                                if (jackpotTotal > 0L) {
                                    logs = appendLog(logs, "RARE JACKPOT DROP! Recovered ${formatCr(jackpotTotal)} Encrypted Vault Key!", 0xFFFFD700)
                                }
                                wealth = wealth.copy(
                                    lifetimeRattingCr = wealth.lifetimeRattingCr + totalCr,
                                    sessionEarnedCr = wealth.sessionEarnedCr + totalCr
                                )
                                logs = appendLog(logs, "Area Tractor Beam: Auto-looted $lootedCount wreck(s) (+${formatCr(totalCr)}).", 0xFF38BDF8)
                            }
                        }

                        else -> {}
                    }
                }
                modState.copy(cycleProgress = nextProg, targetEntityId = modTarget?.id)
            }

            val ctx = TickCtx(
                entities = entities, beams = beams, explosions = explosions, floatingTexts = floatingTexts,
                missiles = missiles, oreHold = oreHold, lootHold = lootHold, lockedIds = lockedIds,
                logs = logs, credits = credits, wealth = wealth, conqueredSystems = conqueredSystems,
                regionStandings = regionStandings, shipX = shipX, shipY = shipY, shipZ = shipZ,
                shipYaw = shipYaw, shipSpeed = shipSpeed, nextCap = nextCap, nextShield = nextShield,
                nextArmor = nextArmor, nextHull = nextHull, cameraShake = cameraShake,
                selectedId = selectedId, cloakSec = cloakSec, isCloaked = isCloaked,
                bastionActive = bastionActive, inTether = false, updatedModules = updatedModules,
                nextPlayerPaintedTimer = nextPlayerPaintedTimer, nextPlayerPaintedStrength = nextPlayerPaintedStrength,
                nextPlayerDisruptedTimer = nextPlayerDisruptedTimer, nextPlayerDisruptStrength = nextPlayerDisruptStrength,
                nextPlayerJammedTimer = nextPlayerJammedTimer, nextPlayerEcmImmunityTimer = nextPlayerEcmImmunityTimer,
                nextPlayerEccmTimer = nextPlayerEccmTimer, passiveMiningMult = passiveMiningMult,
                miningSkillMult = miningSkillMult, stripSkillMult = stripSkillMult, maxSpeed = maxSpeed
            )
            tickDronesAndWorldSystems(s, ctx, dt, now)
            tickPirateAiAndFinalize(s, ctx, dt, now)
        }

        val progressChanged = next.credits != prev.credits ||
            next.oreHold != prev.oreHold ||
            next.moonHold != prev.moonHold ||
            next.lootHold != prev.lootHold ||
            next.skillLevels != prev.skillLevels ||
            next.activeTrainings != prev.activeTrainings ||
            next.manufacturingJobs != prev.manufacturingJobs ||
            next.conqueredSystems != prev.conqueredSystems ||
            next.moonExtractors != prev.moonExtractors ||
            next.currentSystemId != prev.currentSystemId ||
            next.currentSiteId != prev.currentSiteId

        val milestoneInTick = (next.flightMode == FlightMode.DOCKED && prev.flightMode != FlightMode.DOCKED) ||
            next.currentSystemId != prev.currentSystemId ||
            next.skillLevels != prev.skillLevels ||
            next.conqueredSystems.size != prev.conqueredSystems.size

        if (milestoneInTick) {
            lastAutoSaveMs = now
            hasUnsavedProgress = false
            saveManager.save(next)
            scheduleCloudPush(debounceMs = 1_500L)
        } else if (progressChanged) {
            hasUnsavedProgress = true
        }

        val uiIntervalNs = if (next.settings.batterySaver && next.flightMode == FlightMode.IDLE && next.beams.isEmpty()) {
            350_000_000L
        } else {
            100_000_000L
        }

        val shouldPublishUi = next.flightMode != prev.flightMode ||
            next.activeOverlay != prev.activeOverlay ||
            next.currentSystemId != prev.currentSystemId ||
            next.currentSiteId != prev.currentSiteId ||
            next.selectedEntityId != prev.selectedEntityId ||
            next.lockedEntityIds != prev.lockedEntityIds ||
            next.entities.size != prev.entities.size ||
            next.credits != prev.credits ||
            next.logs !== prev.logs ||
            next.isInCitadelTether != prev.isInCitadelTether ||
            next.dangerAlertText != prev.dangerAlertText ||
            next.inWarpBubble != prev.inWarpBubble ||
            next.warpScrambleStrength != prev.warpScrambleStrength ||
            next.dronesDeployed != prev.dronesDeployed ||
            next.autopilotActive != prev.autopilotActive ||
            next.oreHold != prev.oreHold ||
            next.lootHold != prev.lootHold ||
            (nowNs - lastUiPublishNs) >= uiIntervalNs

        if (shouldPublishUi) {
            lastUiPublishNs = nowNs
            _state.value = next
        }
    }

    private fun computePlayerWeaponAccuracy(
        s: GameState,
        def: ModuleDef,
        rat: SpaceEntity,
        effectiveDist: Float,
        effectiveRange: Float
    ): Pair<Float, String?> {
        val effectiveSig = rat.signatureRadius * (if (rat.targetPaintedTimer > 0f) (1f + rat.targetPaintStrength) else 1f)
        val disruptMult = if (s.playerSensorDisruptedTimer > 0f) (1f - s.playerSensorDisruptStrength * 0.75f) else 1f
        if (def.category == ModuleCategory.MISSILE) {
            val sigScale = ((effectiveSig / 85f) * 1.08f).coerceIn(0.60f, 1.25f)
            val mult = sigScale * (disruptMult + 0.15f).coerceIn(0.70f, 1.0f)
            return Pair(mult, if (sigScale < 0.78f) "GRAZE" else null)
        }
        val rangeFactor = if (effectiveDist <= effectiveRange) 1.0f else (1.0f - (effectiveDist - effectiveRange) / 10f).coerceIn(0.35f, 1.0f)
        val transversal = hypot(rat.lastVx, rat.lastVz)
        val angular = transversal / effectiveDist.coerceAtLeast(4.5f)
        val trackingCap = (def.trackingSpeed * (effectiveSig / 75f) * disruptMult).coerceAtLeast(0.15f)
        val trackRatio = angular / (trackingCap * 0.38f)
        val hitChance = (rangeFactor * kotlin.math.exp(-0.35f * trackRatio * trackRatio)).coerceIn(0.22f, 0.99f)
        val roll = Random.nextFloat()
        if (roll > hitChance) return Pair(0f, "MISS")
        if (roll > hitChance * 0.72f && trackRatio > 0.65f) return Pair(0.65f, "GRAZE")
        if (roll < 0.12f * rangeFactor) return Pair(1.28f, "PEN")
        return Pair(1.0f, null)
    }

    private fun applyDamageToRat(
        entities: MutableList<SpaceEntity>,
        ratId: String,
        dmg: Float,
        explosions: MutableList<ExplosionVfx>,
        lockedIds: MutableList<String>,
        floatingTexts: MutableList<FloatingTextVfx>? = null,
        onShake: ((Float) -> Unit)? = null,
        damageType: DamageType = DamageType.THERMAL,
        armorPen: Float = 0.15f,
        hitLabel: String? = null
    ): SpaceEntity? {
        val idx = entities.indexOfFirst { it.id == ratId }
        if (idx < 0) return null
        val rat = entities[idx]
        val baseDmg = when {
            rat.isDreadnought && liveState.activeShip.shipClass != ShipClass.DREADNOUGHT -> dmg * 0.06f
            rat.isGanker && hitLabel != "ALLY" && liveState.activeShip.shipClass != ShipClass.BATTLESHIP && liveState.activeShip.shipClass != ShipClass.DREADNOUGHT -> dmg * 0.14f
            else -> dmg
        }
        if (rat.isGanker && hitLabel != "ALLY" && !rat.npcTargetEntityId.isNullOrEmpty()) {
            for (gi in entities.indices) {
                if (entities[gi].type == EntityType.PIRATE_RAT && entities[gi].isGanker) {
                    entities[gi] = entities[gi].copy(npcTargetEntityId = null)
                }
            }
        }
        val isCrit = !rat.isDreadnought && Random.nextFloat() < 0.12f
        val effectiveDmg = if (isCrit) baseDmg * 1.55f else baseDmg

        var rem = effectiveDmg
        var totalApplied = 0f
        var sh = rat.shield
        var ar = rat.armor
        var hu = rat.hull
        if (sh > 0f) {
            val sResist = rat.getShieldResist(damageType)
            val eff = rem * (1f - sResist)
            val a = min(sh, eff)
            sh -= a
            totalApplied += a
            rem = ((eff - a) / (1f - sResist).coerceAtLeast(0.1f)).coerceAtLeast(0f)
        }
        if (rem > 0f && ar > 0f) {
            val aResist = rat.getArmorResist(damageType) * (1f - armorPen.coerceIn(0f, 0.85f))
            val eff = rem * (1f - aResist)
            val bleed = eff * armorPen.coerceIn(0f, 0.65f) * 0.18f
            val a = min(ar, eff - bleed)
            ar -= a
            totalApplied += a
            if (bleed > 0f) {
                hu -= bleed
                totalApplied += bleed
            }
            rem = ((eff - bleed - a) / (1f - aResist).coerceAtLeast(0.1f)).coerceAtLeast(0f)
        }
        if (rem > 0f) {
            hu -= rem
            totalApplied += rem
        }

        val nextPlayerDmg = rat.playerDamageDealt + if (hitLabel == "ALLY") 0f else totalApplied
        val nextNpcDmg = rat.npcDamageDealt + if (hitLabel == "ALLY") totalApplied else 0f

        val shownDmg = totalApplied.toInt().coerceAtLeast(1)
        val suffix = if (isCrit) "!" else if (hitLabel != null) " $hitLabel" else ""
        if (floatingTexts != null) {
            if (floatingTexts.size >= 24) floatingTexts.removeAt(0)
            val jx = (Random.nextFloat() - 0.5f) * 1.1f
            val jy = Random.nextFloat() * 0.6f
            val jz = (Random.nextFloat() - 0.5f) * 1.1f
            floatingTexts.add(
                FloatingTextVfx(
                    rat.x + jx, rat.y + rat.radius * 0.7f + jy, rat.z + jz,
                    "-$shownDmg$suffix",
                    if (isCrit) 0.98f else 0.92f,
                    if (isCrit) 0.70f else 0.94f,
                    if (isCrit) 0.25f else 0.96f,
                    0f, if (isCrit) 1.15f else 0.92f, isCrit, false
                )
            )
        }
        if (isCrit) onShake?.invoke(0.07f)
        if (sh <= 0f && ar <= 0f && hu <= 0f) {
            entities.removeAt(idx)
            lockedIds.remove(rat.id)
            if (rat.type == EntityType.WARP_BUBBLE) {
                onShake?.invoke(0.22f)
                explosions.add(ExplosionVfx(rat.x, rat.y, rat.z, rat.radius * 2.2f, 0.95f, 0.24f, 0.60f, 0f, 1.2f))
                return rat
            } else {
                val isBossKill = rat.isDreadnought || rat.radius >= 2.4f || rat.shipShapeId == 5 ||
                    rat.name.contains("Overlord") || rat.name.contains("Dreadnought") ||
                    rat.name.contains("Leviathan") || rat.name.contains("Boss")
                onShake?.invoke(if (isBossKill) 0.36f else 0.20f)
                explosions.add(ExplosionVfx(rat.x, rat.y, rat.z, rat.radius * 2.5f, 1.0f, 0.55f, 0.15f, 0f, 1.1f))
                val playerHasLootRights = nextPlayerDmg > nextNpcDmg
                if (!playerHasLootRights) {
                    return null
                }
                // Spawn lootable wreck (only when player dealt more damage than allied NPCs)
                val isBoss = rat.isDreadnought || rat.radius >= 2.4f || rat.shipShapeId == 5 ||
                    rat.name.contains("Overlord") || rat.name.contains("Dreadnought") ||
                    rat.name.contains("Leviathan") || rat.name.contains("Boss")
                val loot = mutableMapOf<LootItemType, Int>()
                val wreckCredits: Long
                if (isBoss) {
                    loot[LootItemType.SALVAGE_ALLOY] = Random.nextInt(6, 13)
                    loot[LootItemType.OPTICAL_CIRCUIT] = Random.nextInt(4, 9)
                    loot[LootItemType.FACTION_DATACORE] = if (rat.isDreadnought) Random.nextInt(6, 11) else Random.nextInt(3, 7)
                    loot[LootItemType.COVERT_CHIP] = if (rat.isDreadnought) Random.nextInt(6, 11) else Random.nextInt(3, 7)
                    loot[LootItemType.XENO_CORE] = if (rat.isDreadnought || rat.isAlien) Random.nextInt(3, 6) else Random.nextInt(1, 3)
                    wreckCredits = if (rat.isDreadnought) rat.bountyCr * 2L else rat.bountyCr
                } else {
                    if (Random.nextFloat() < 0.78f) loot[LootItemType.SALVAGE_ALLOY] = Random.nextInt(1, 4)
                    if (rat.bountyCr >= 40_000L && Random.nextFloat() < 0.55f) loot[LootItemType.OPTICAL_CIRCUIT] = Random.nextInt(1, 3)
                    if (rat.bountyCr >= 150_000L && Random.nextFloat() < 0.42f) loot[LootItemType.ANCIENT_CORE] = 1
                    if (rat.bountyCr >= 200_000L && Random.nextFloat() < 0.35f) loot[LootItemType.FACTION_DATACORE] = 1
                    wreckCredits = (rat.bountyCr * 0.35).toLong().coerceAtLeast(250L)
                }
                val lootOres = mutableMapOf<OreType, Int>()
                if (rat.type == EntityType.NPC_MINER) {
                    val beltOres = entities
                        .filter { it.type == EntityType.ASTEROID }
                        .mapNotNull { it.oreType }
                        .distinct()
                        .ifEmpty { listOf(OreType.entries.first()) }
                    for (ot in beltOres.take(3)) {
                        lootOres[ot] = (lootOres[ot] ?: 0) + Random.nextInt(140, 320)
                    }
                }
                entities.add(
                    SpaceEntity(
                        id = "wreck_${rat.id}",
                        name = if (isBoss) "â˜… ${rat.name} Capital Wreck" else if (rat.type == EntityType.NPC_MINER) "${rat.name} Mining Wreck" else "${rat.name} Wreck",
                        type = EntityType.WRECK,
                        x = rat.x, y = rat.y, z = rat.z, radius = if (isBoss) 1.5f else 0.8f,
                        lootItems = loot,
                        lootOres = lootOres,
                        lootCredits = wreckCredits
                    )
                )
                return rat
            }
        } else {
            entities[idx] = rat.copy(shield = sh, armor = ar, hull = hu, playerDamageDealt = nextPlayerDmg, npcDamageDealt = nextNpcDmg)
            return null
        }
    }

    private data class StashReward(val credits: Long, val summary: String)

    private fun crackStashReward(
        stash: SpaceEntity,
        state: GameState,
        lootHold: MutableMap<LootItemType, Int>
    ): StashReward {
        val scanBonus = 1.0 + state.activeShip.scanBonusPct / 100.0 + ((state.skillLevels[SkillType.EXPLORATION] ?: 1) - 1) * 0.12
        val cr = (stash.lootCredits * scanBonus).toLong()
        val parts = mutableListOf("+${formatCr(cr)}")
        stash.lootItems.forEach { (item, qty) ->
            lootHold[item] = (lootHold[item] ?: 0) + qty
            parts.add("+${qty}x ${item.displayName}")
        }
        return StashReward(cr, parts.joinToString(", "))
    }

    private fun handlePodEscape(s: GameState, logs: List<CombatLogEntry>): GameState {
        val home = GalaxyMap.systemById[s.homeCitadelSystemId] ?: GalaxyMap.systemById["helios_prime"]!!
        val sites = generateSitesForSystem(home, s.conqueredSystems[home.id], s.discoveredSiteIds)
        val station = sites.first { it.type == WarpSiteType.STATION }
        pendingWarpSite = null
        pendingJumpSystemId = null
        pendingAutoJumpAfterWarp = null
        pendingAutoDockOnWarp = false

        if (s.gameplayMode == GameplayMode.EASY) {
            return s.copy(
                currentSystemId = home.id,
                currentSiteId = station.id,
                currentSiteName = station.name,
                warpSites = sites,
                entities = generateEntitiesForSite(home, station, s.conqueredSystems[home.id]),
                flightMode = FlightMode.DOCKED,
                shield = s.maxShield,
                armor = s.maxArmor,
                hull = s.maxHull,
                capacitor = s.maxCapacitor,
                lockedEntityIds = emptyList(),
                selectedEntityId = null,
                autopilotRoute = emptyList(),
                autopilotActive = false,
                gateCloakRemainingSec = 0f,
                warpScrambleStrength = 0,
                inWarpBubble = false,
                dangerAlertText = null,
                isInCitadelTether = true,
                modules = s.modules.map { it.copy(active = false, cycleProgress = 0f) },
                activeOverlay = ActiveOverlay.STATION,
                logs = appendLog(logs, "EASY MODE SAFETY: Emergency Warp tether activated! Ship & cargo safely towed to ${station.name}.", 0xFF38BDF8)
            )
        }

        val penalty = (s.credits * 0.05).toLong().coerceAtMost(50_000L)
        return s.copy(
            credits = (s.credits - penalty).coerceAtLeast(0L),
            currentSystemId = home.id,
            currentSiteId = station.id,
            currentSiteName = station.name,
            warpSites = sites,
            entities = generateEntitiesForSite(home, station, s.conqueredSystems[home.id]),
            flightMode = FlightMode.DOCKED,
            shield = s.maxShield,
            armor = s.maxArmor,
            hull = s.maxHull,
            capacitor = s.maxCapacitor,
            oreHold = emptyMap(),
            lootHold = emptyMap(),
            lockedEntityIds = emptyList(),
            selectedEntityId = null,
            autopilotRoute = emptyList(),
            autopilotActive = false,
            gateCloakRemainingSec = 0f,
            warpScrambleStrength = 0,
            inWarpBubble = false,
            dangerAlertText = null,
            isInCitadelTether = true,
            modules = s.modules.map { it.copy(active = false, cycleProgress = 0f) },
            activeOverlay = ActiveOverlay.STATION,
            logs = appendLog(logs, "Hull breached! Escape pod returned to ${station.name} (recovery fee: ${formatCr(penalty)}).", 0xFFEF4444)
        )
    }

    private fun isWarpDisrupted(s: GameState): Boolean {
        return !s.isInCitadelTether && (s.warpScrambleStrength > s.playerWarpStability() || s.inWarpBubble)
    }

    // === USER ACTIONS ===

    fun focusAllModulesAndDronesOnEntity(entityId: String) {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) return@updateAction s
            val ent = s.entities.firstOrNull { it.id == entityId } ?: return@updateAction s
            val isOre = ent.type == EntityType.ASTEROID
            val isEnemy = ent.type == EntityType.PIRATE_RAT || ent.type == EntityType.WARP_BUBBLE
            val nextLocked = if (entityId in s.lockedEntityIds) s.lockedEntityIds else (s.lockedEntityIds + entityId).takeLast(4)
            val nextMods = if (isOre || isEnemy) {
                s.modules.map { m ->
                    val cat = GameCatalog.moduleById[m.moduleId]?.category
                    val match = if (isOre) {
                        cat == ModuleCategory.MINING_LASER || cat == ModuleCategory.STRIP_MINER || cat == ModuleCategory.ICE_HARVESTING
                    } else {
                        cat == ModuleCategory.TURRET || cat == ModuleCategory.MISSILE || cat == ModuleCategory.TARGET_PAINTER || cat == ModuleCategory.SENSOR_DISRUPTOR || cat == ModuleCategory.ECM_JAMMER || cat == ModuleCategory.SHIELD_SIPHON
                    }
                    if (match) m.copy(active = true, targetEntityId = entityId) else m
                }
            } else s.modules
            s.copy(
                selectedEntityId = entityId,
                lockedEntityIds = nextLocked,
                modules = nextMods,
                dronesDeployed = if ((isOre || isEnemy) && s.activeShip.droneBandwidth > 0) true else s.dronesDeployed,
                gateCloakRemainingSec = 0f,
                statusToast = if (isOre) "All mining modules & drones focused on ${ent.name}" else if (isEnemy) "All weapons & drones focused on ${ent.name}" else s.statusToast
            )
        }
    }

    fun selectEntity(entityId: String?) {
        updateAction { it.copy(selectedEntityId = entityId) }
    }

    fun toggleLockEntity(entityId: String) {
        updateAction { s ->
            if (entityId in s.lockedEntityIds) {
                s.copy(lockedEntityIds = s.lockedEntityIds - entityId)
            } else {
                val maxT = s.activeShip.maxTargets
                val next = if (s.lockedEntityIds.size >= maxT) {
                    s.lockedEntityIds.drop(1) + entityId
                } else {
                    s.lockedEntityIds + entityId
                }
                s.copy(lockedEntityIds = next, selectedEntityId = entityId, gateCloakRemainingSec = 0f)
            }
        }
    }

    fun setFlightMode(mode: FlightMode) {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAction s
            }
            if (s.activeShip.shipClass == ShipClass.HAULER && mode != FlightMode.IDLE) {
                return@updateAction s.copy(statusToast = "Titan Freighter has no sublight engines. Use Singularity Jump Portal!")
            }
            if (s.flightMode == FlightMode.ALIGNING && mode != FlightMode.ALIGNING) {
                pendingWarpSite = null
                pendingAutoJumpAfterWarp = null
                pendingAutoDockOnWarp = false
            }
            val nextCloak = if (mode == FlightMode.IDLE) s.gateCloakRemainingSec else 0f
            s.copy(
                flightMode = mode,
                alignProgress = 0f,
                warpTargetSiteName = null,
                autoDockOnArrival = false,
                gateCloakRemainingSec = nextCloak
            )
        }
    }

    fun reorderModule(fromSlotIndex: Int, toSlotIndex: Int) {
        if (fromSlotIndex == toSlotIndex) return
        updateAndPersist { s ->
            val fromIdx = s.modules.indexOfFirst { it.slotIndex == fromSlotIndex }
            val toIdx = s.modules.indexOfFirst { it.slotIndex == toSlotIndex }
            if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx) return@updateAndPersist s
            val mutable = s.modules.toMutableList()
            val moved = mutable.removeAt(fromIdx)
            mutable.add(toIdx, moved)
            val reindexed = mutable.mapIndexed { idx, m -> m.copy(slotIndex = idx) }
            s.copy(
                modules = reindexed,
                saveUpdatedAtMs = System.currentTimeMillis()
            )
        }
    }

    fun toggleModule(slotIndex: Int) {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) return@updateAction s
            val mod = s.modules.getOrNull(slotIndex) ?: return@updateAction s
            val def = GameCatalog.moduleById[mod.moduleId] ?: return@updateAction s
            if (def.category == ModuleCategory.JUMP_PORTAL_DRIVE) {
                if (s.activeShip.shipClass != ShipClass.HAULER) {
                    return@updateAction s.copy(statusToast = "Singularity Jump Portal requires a Titan Freighter.")
                }
                return@updateAction s.copy(
                    jumpPortalMapMode = true,
                    activeOverlay = ActiveOverlay.STAR_MAP,
                    statusToast = "SINGULARITY PORTAL ONLINE â€” Tap any system on the Star Map!"
                )
            }
            if (def.cycleSeconds <= 0f) return@updateAction s // Passive module

            val turningOn = !mod.active
            var locked = s.lockedEntityIds
            var selected = s.selectedEntityId
            var targetId: String? = null

            if (turningOn) {
                when (def.category) {
                    ModuleCategory.MINING_LASER, ModuleCategory.STRIP_MINER, ModuleCategory.ICE_HARVESTING -> {
                        val rock = s.entities.firstOrNull { it.id == selected && it.type == EntityType.ASTEROID }
                            ?: s.entities.firstOrNull { it.id in locked && it.type == EntityType.ASTEROID }
                            ?: s.entities.filter { it.type == EntityType.ASTEROID }.minByOrNull { hypot(it.x - s.shipX, it.z - s.shipZ) }
                        if (rock == null) {
                            return@updateAction s.copy(logs = appendLog(s.logs, "No asteroid in range. Warp to an Asteroid Belt!", 0xFFFAAD3F))
                        }
                        if (rock.id !in locked) locked = (locked + rock.id).takeLast(s.activeShip.maxTargets)
                        selected = rock.id
                        targetId = rock.id
                    }
                    ModuleCategory.TURRET, ModuleCategory.MISSILE -> {
                        val selectedFriendly = s.entities.firstOrNull {
                            it.id == selected && (it.type == EntityType.NPC_MINER || it.type == EntityType.NPC_ALLY)
                        }
                        if (selectedFriendly != null) {
                            if (!s.friendlyFireWarningAccepted) {
                                return@updateAction s.copy(
                                    showFriendlyFireWarningModal = true,
                                    pendingFriendlyFireSlotIndex = slotIndex,
                                    pendingFriendlyFireTargetId = selectedFriendly.id,
                                    pendingFriendlyFireTargetName = selectedFriendly.name
                                )
                            }
                            if (selectedFriendly.id !in locked) locked = (locked + selectedFriendly.id).takeLast(s.activeShip.maxTargets)
                            selected = selectedFriendly.id
                            targetId = selectedFriendly.id
                        } else {
                            val rat = s.entities.firstOrNull { it.id == selected && (it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE) }
                                ?: s.entities.firstOrNull { it.id in locked && (it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE) }
                                ?: s.entities.filter { it.type == EntityType.PIRATE_RAT || it.type == EntityType.WARP_BUBBLE }.minByOrNull { hypot(it.x - s.shipX, it.z - s.shipZ) }
                            if (rat == null) {
                                return@updateAction s.copy(logs = appendLog(s.logs, "No hostile or bubble target present.", 0xFFFAAD3F))
                            }
                            if (rat.id !in locked) locked = (locked + rat.id).takeLast(s.activeShip.maxTargets)
                            selected = rat.id
                            targetId = rat.id
                        }
                    }
                    else -> {}
                }
            }

            val nextMods = s.modules.mapIndexed { i, m ->
                if (i == slotIndex) m.copy(active = turningOn, cycleProgress = 0f, targetEntityId = targetId) else m
            }
            s.copy(modules = nextMods, lockedEntityIds = locked, selectedEntityId = selected, gateCloakRemainingSec = 0f)
        }
    }

    fun confirmFriendlyFireWarning() {
        updateAndPersist { s ->
            val slotIdx = s.pendingFriendlyFireSlotIndex
            val targetId = s.pendingFriendlyFireTargetId
            var locked = s.lockedEntityIds
            var selected = s.selectedEntityId
            var nextMods = s.modules

            if (slotIdx >= 0 && targetId != null &&
                s.flightMode != FlightMode.DOCKED && s.flightMode != FlightMode.WARPING && s.flightMode != FlightMode.JUMPING
            ) {
                val target = s.entities.firstOrNull {
                    it.id == targetId && (it.type == EntityType.NPC_MINER || it.type == EntityType.NPC_ALLY)
                }
                if (target != null) {
                    if (target.id !in locked) locked = (locked + target.id).takeLast(s.activeShip.maxTargets)
                    selected = target.id
                    nextMods = s.modules.mapIndexed { i, m ->
                        if (i == slotIdx) m.copy(active = true, cycleProgress = 0f, targetEntityId = target.id) else m
                    }
                }
            }

            s.copy(
                friendlyFireWarningAccepted = true,
                showFriendlyFireWarningModal = false,
                pendingFriendlyFireSlotIndex = -1,
                pendingFriendlyFireTargetId = null,
                pendingFriendlyFireTargetName = null,
                modules = nextMods,
                lockedEntityIds = locked,
                selectedEntityId = selected,
                gateCloakRemainingSec = 0f
            )
        }
    }

    fun cancelFriendlyFireWarning() {
        updateAction { s ->
            s.copy(
                showFriendlyFireWarningModal = false,
                pendingFriendlyFireSlotIndex = -1,
                pendingFriendlyFireTargetId = null,
                pendingFriendlyFireTargetName = null
            )
        }
    }

    internal fun addTestEntity(entity: SpaceEntity) {
        updateAction { s -> s.copy(entities = s.entities + entity) }
    }

    fun deactivateAllModules() {
        updateAction { s ->
            val turnedOff = s.modules.count { it.active }
            if (turnedOff == 0) return@updateAction s
            s.copy(
                modules = s.modules.map { it.copy(active = false, cycleProgress = 0f, targetEntityId = null) },
                beams = s.beams.filterNot { it.id.startsWith("mine_") || it.id.startsWith("wpn_") },
                logs = appendLog(s.logs, "Deactivated $turnedOff module(s).", 0xFFA1A1AA)
            )
        }
    }

    fun flyToPoint(x: Float, z: Float) {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED ||
                s.flightMode == FlightMode.ALIGNING ||
                s.flightMode == FlightMode.WARPING ||
                s.flightMode == FlightMode.JUMPING
            ) {
                return@updateAction s
            }
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter has no sublight engines. Use Singularity Jump Portal!")
            }
            s.copy(
                flightMode = FlightMode.MOVE_TO_POINT,
                moveTargetX = x,
                moveTargetZ = z,
                movePingAge = 0f,
                alignProgress = 0f,
                gateCloakRemainingSec = 0f
            )
        }
    }

    fun burnForward(headingYaw: Float? = null) {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAction s
            }
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter has no sublight engines. Use Singularity Jump Portal!")
            }
            val newYaw = headingYaw ?: s.shipYaw
            s.copy(
                flightMode = FlightMode.MANUAL_FORWARD,
                shipYaw = newYaw,
                gateCloakRemainingSec = 0f,
                dangerAlertText = if (s.inWarpBubble) "INTERDICTION BUBBLE! Burning past perimeter..." else s.dangerAlertText
            )
        }
    }

    fun burnOutOfBubble() {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAction s
            }
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter has no sublight engines. Use Singularity Jump Portal!")
            }
            val bubble = s.entities
                .filter { it.type == EntityType.WARP_BUBBLE }
                .minByOrNull { hypot(s.shipX - it.x, s.shipZ - it.z) }
            val nextYaw = if (bubble != null) {
                val dx = s.shipX - bubble.x
                val dz = s.shipZ - bubble.z
                if (dx * dx + dz * dz < 0.25f) 0f else atan2(dx, dz)
            } else s.shipYaw

            var activatedProp = false
            val nextMods = s.modules.map { m ->
                val cat = GameCatalog.moduleById[m.moduleId]?.category
                if (!activatedProp && !m.active && (cat == ModuleCategory.MICROWARPDRIVE || cat == ModuleCategory.AFTERBURNER)) {
                    activatedProp = true
                    m.copy(active = true)
                } else m
            }

            s.copy(
                flightMode = FlightMode.MANUAL_FORWARD,
                shipYaw = nextYaw,
                modules = nextMods,
                gateCloakRemainingSec = 0f,
                dangerAlertText = "INTERDICTION BUBBLE! Emergency burn-out active...",
                logs = appendLog(s.logs, "Emergency Burn-Out engaged -> Steering clear of Warp Disruption Bubble!", 0xFFFAAD3F)
            )
        }
    }

    fun toggleDrones() {
        updateAction { s ->
            if (s.activeShip.droneBandwidth <= 0) {
                return@updateAction s.copy(logs = appendLog(s.logs, "${s.activeShip.name} has no drone bay.", 0xFFFAAD3F))
            }
            val next = !s.dronesDeployed
            s.copy(
                dronesDeployed = next,
                gateCloakRemainingSec = 0f
            )
        }
    }

    fun triggerSystemScan() {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING || s.scanWaveProgress >= 0f) return@updateAction s
            advanceContracts(
                s.copy(scanWaveProgress = 0.01f),
                ContractType.SYSTEM_SURVEY,
                1
            )
        }
    }

    private fun rollRareJackpot(totalLootDropsAfter: Int): Long {
        if (totalLootDropsAfter < 10 || Random.nextInt(100) != 0) return 0L
        val sec = liveState.currentSystem.security
        return when {
            sec <= 0.0 -> 10_000_000L
            sec <= 0.4 -> 750_000L
            else -> 150_000L
        }
    }

    private fun revealHiddenStashes(s: GameState): GameState {
        val isExplorer = s.activeShip.shipClass == ShipClass.EXPLORER
        var foundCount = 0
        var hiddenRemaining = 0
        val newlyDiscovered = mutableSetOf<String>()
        val updatedSites = s.warpSites.map { site ->
            if (!site.discovered) {
                if (isExplorer) {
                    foundCount++
                    newlyDiscovered.add(site.id)
                    site.copy(discovered = true)
                } else {
                    hiddenRemaining++
                    site
                }
            } else site
        }
        val newlyScannedMoons = s.currentSystem.moons.map { it.id }.filter { it !in s.scannedMoonIds }
        val msg = when {
            foundCount > 0 && newlyScannedMoons.isNotEmpty() ->
                "Scan complete! Found $foundCount hidden site(s) and surveyed ${newlyScannedMoons.size} moon(s)!"
            foundCount > 0 ->
                "Scan complete! Uncovered $foundCount hidden site(s) in Warp menu!"
            newlyScannedMoons.isNotEmpty() ->
                "Scan complete! Surveyed ${newlyScannedMoons.size} extractable moon(s)!"
            hiddenRemaining > 0 ->
                "Detected $hiddenRemaining hidden signature(s). Pilot an Explorer ship (Specter) to reveal them!"
            else ->
                "Scan complete. No new signatures in ${s.currentSystem.name}."
        }
        return s.copy(
            warpSites = updatedSites,
            scannedMoonIds = s.scannedMoonIds + newlyScannedMoons,
            discoveredSiteIds = s.discoveredSiteIds + newlyDiscovered,
            logs = appendLog(s.logs, msg, if (hiddenRemaining > 0 && foundCount == 0) 0xFFFAAD3F else 0xFF22C55E)
        )
    }

    fun interactWithEntity(entityId: String) {
        updateAction { s ->
            val entity = s.entities.firstOrNull { it.id == entityId } ?: return@updateAction s
            when (entity.type) {
                EntityType.WRECK -> {
                    val lootHold = s.lootHold.toMutableMap()
                    val oreHold = s.oreHold.toMutableMap()
                    entity.lootItems.forEach { (item, qty) -> lootHold[item] = (lootHold[item] ?: 0) + qty }
                    entity.lootOres.forEach { (ore, qty) -> oreHold[ore] = (oreHold[ore] ?: 0) + qty }
                    val cr = entity.lootCredits
                    val nextDrops = s.wealth.totalLootDrops + 1
                    val jackpot = rollRareJackpot(nextDrops)
                    val itemText = entity.lootItems.entries.joinToString(", ") { "${it.value}x ${it.key.displayName}" }
                    val oreText = entity.lootOres.entries.joinToString(", ") { "${it.value} ${it.key.displayName}" }
                    val extras = listOf(itemText, oreText).filter { it.isNotEmpty() }.joinToString(", ")
                    var logs = appendLog(s.logs, "Looted wreck: +${formatCr(cr)} ${if (extras.isNotEmpty()) "& $extras" else ""}", 0xFFFAAD3F)
                    if (jackpot > 0L) {
                        logs = appendLog(logs, "RARE JACKPOT DROP! Recovered ${formatCr(jackpot)} Encrypted Vault Key!", 0xFFFFD700)
                    }
                    s.copy(
                        credits = s.credits + cr + jackpot,
                        lootHold = lootHold,
                        oreHold = oreHold,
                        entities = s.entities.filterNot { it.id == entityId },
                        lockedEntityIds = s.lockedEntityIds - entityId,
                        wealth = s.wealth.copy(
                            lifetimeRattingCr = s.wealth.lifetimeRattingCr + cr + jackpot,
                            sessionEarnedCr = s.wealth.sessionEarnedCr + cr + jackpot,
                            totalLootDrops = nextDrops
                        ),
                        logs = logs
                    )
                }
                EntityType.STASH -> {
                    // Direct manual hack/crack progress (also accelerated by Stash Analyzer module)
                    val idx = s.entities.indexOfFirst { it.id == entityId }
                    if (idx < 0) return@updateAction s
                    val step = 0.35f * (1f + ((s.skillLevels[SkillType.EXPLORATION] ?: 1) - 1) * 0.12f)
                    val np = (entity.crackProgress + step).coerceAtMost(1f)
                    if (np >= 1f) {
                        val lootHold = s.lootHold.toMutableMap()
                        val reward = crackStashReward(entity, s, lootHold)
                        val nextDrops = s.wealth.totalLootDrops + 1
                        val jackpot = rollRareJackpot(nextDrops)
                        var logs = appendLog(s.logs, "Cracked ${entity.name}! ${reward.summary}", 0xFFFAAD3F)
                        if (jackpot > 0L) {
                            logs = appendLog(logs, "RARE JACKPOT DROP! Recovered ${formatCr(jackpot)} Encrypted Vault Key!", 0xFFFFD700)
                        }
                        s.copy(
                            credits = s.credits + reward.credits + jackpot,
                            lootHold = lootHold,
                            entities = s.entities.filterNot { it.id == entityId },
                            lockedEntityIds = s.lockedEntityIds - entityId,
                            wealth = s.wealth.copy(
                                lifetimeStashCr = s.wealth.lifetimeStashCr + reward.credits + jackpot,
                                sessionEarnedCr = s.wealth.sessionEarnedCr + reward.credits + jackpot,
                                totalStashesCracked = s.wealth.totalStashesCracked + 1,
                                totalLootDrops = nextDrops
                            ),
                            logs = logs
                        )
                    } else {
                        val list = s.entities.toMutableList()
                        list[idx] = entity.copy(crackProgress = np)
                        s.copy(
                            entities = list,
                            logs = appendLog(s.logs, "Decrypting ${entity.name}... ${(np * 100).toInt()}%", 0xFF38BDF8)
                        )
                    }
                }
                EntityType.SOV_BEACON -> {
                    val ratsAlive = s.entities.any { it.type == EntityType.PIRATE_RAT }
                    if (ratsAlive) {
                        return@updateAction s.copy(logs = appendLog(s.logs, "Eliminate all Pirate Defenders before claiming Sovereignty!", 0xFFEF4444))
                    }
                    val idx = s.entities.indexOfFirst { it.id == entityId }
                    if (idx < 0) return@updateAction s
                    val sovMult = 1f + ((s.skillLevels[SkillType.SOVEREIGNTY] ?: 1) - 1) * 0.15f
                    val np = (entity.crackProgress + 0.22f * sovMult).coerceAtMost(1f)
                    if (np >= 1f) {
                        val list = s.entities.toMutableList()
                        list[idx] = entity.copy(crackProgress = 1f, name = "${s.currentSystem.name} Sovereignty [CLAIMED]")
                        val nextConq = s.conqueredSystems + (s.currentSystemId to (s.conqueredSystems[s.currentSystemId] ?: ConqueredSystemState(s.currentSystemId)))
                        val isApex = s.currentSystemId == "apex_throne"
                        val winTriggered = isApex && !s.hasWonGame
                        s.copy(
                            entities = list,
                            conqueredSystems = nextConq,
                            credits = if (winTriggered) s.credits + 500_000_000L else s.credits,
                            hasWonGame = if (winTriggered) true else s.hasWonGame,
                            activeOverlay = if (winTriggered) ActiveOverlay.VICTORY else s.activeOverlay,
                            logs = appendLog(
                                s.logs,
                                if (winTriggered) "VICTORY! You conquered Apex Throne and now OWN VOIDFORGE! +500,000,000 CR!"
                                else "SOVEREIGNTY CLAIMED! ${s.currentSystem.name} is yours!",
                                if (winTriggered) 0xFFFFD700 else 0xFFF38020
                            )
                        )
                    } else {
                        val list = s.entities.toMutableList()
                        list[idx] = entity.copy(crackProgress = np)
                        val nextBeams = s.beams.filterNot { it.id == "sov_beam" } + ActiveBeamVfx(
                            id = "sov_beam",
                            fromX = s.shipX, fromY = s.shipY, fromZ = s.shipZ,
                            toX = entity.x, toY = entity.y, toZ = entity.z,
                            r = 1.00f, g = 0.78f, b = 0.12f,
                            width = 2.4f,
                            isMining = true,
                            ttl = 1.5f,
                            isSwirl = true
                        )
                        s.copy(
                            entities = list,
                            beams = nextBeams,
                            logs = appendLog(s.logs, "Claiming Sovereignty... ${(np * 100).toInt()}%", 0xFFF38020)
                        )
                    }
                }
                EntityType.STATION -> dockAtStation(s)
                EntityType.STARGATE -> {
                    val destId = entity.targetSystemId ?: return@updateAction s
                    initiateGateJump(s, destId)
                }
                EntityType.MOON_NODE -> {
                    s.copy(activeOverlay = ActiveOverlay.MOONS)
                }
                else -> s
            }
        }
    }

    fun warpToSite(siteId: String, landingRangeKm: Float = 0f) {
        updateAction { s ->
            if (s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) return@updateAction s
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter cannot warp! Use Singularity Jump Portal outside Starport.")
            }
            val site = s.warpSites.firstOrNull { it.id == siteId } ?: return@updateAction s
            val clampedRange = landingRangeKm.coerceIn(0f, 50f)

            // If docked, undock into Starport tether first before initiating warp
            val baseState = if (s.flightMode == FlightMode.DOCKED) {
                val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION } ?: s.warpSites.first()
                val stEntities = generateEntitiesForSite(s.currentSystem, citadelSite, s.conqueredSystems[s.currentSystemId])
                val stEnt = stEntities.firstOrNull { it.type == EntityType.STATION }
                s.copy(
                    flightMode = FlightMode.IDLE,
                    currentSiteId = citadelSite.id,
                    currentSiteName = citadelSite.name,
                    entities = stEntities,
                    shipX = 0f, shipY = 0f, shipZ = if (stEnt != null) stEnt.z + 37.5f else 37.5f,
                    isInCitadelTether = true,
                    activeOverlay = ActiveOverlay.NONE
                )
            } else s

            if (site.type == WarpSiteType.STATION && baseState.currentSiteId == site.id) {
                return@updateAction baseState.copy(statusToast = "Already at ${site.name}.")
            }

            if (site.type == WarpSiteType.STARGATE && baseState.currentSiteId == site.id && site.targetSystemId != null) {
                // Crashing/jumping through the Jump Gate works even while scrambled/bubbled!
                return@updateAction initiateGateJump(baseState, site.targetSystemId)
            }

            if (isWarpDisrupted(baseState)) {
                return@updateAction baseState.copy(
                    logs = appendLog(
                        baseState.logs,
                        if (baseState.inWarpBubble) "Warp Drive Disrupted! Burn outside Interdiction Bubble or crash the Jump Gate!"
                        else "Warp Scrambled (${baseState.warpScrambleStrength} vs ${baseState.playerWarpStability()} stab)! Destroy tacklers first!",
                        0xFFEF4444
                    )
                )
            }

            val warpCapCost = baseState.maxCapacitor * (0.10f + (site.distanceAu / 45f) * 0.20f).coerceIn(0.10f, 0.30f)
            if (baseState.capacitor < warpCapCost) {
                return@updateAction baseState.copy(
                    statusToast = "Insufficient CAP to warp! Need ${warpCapCost.toInt()} CAP (${baseState.capacitor.toInt()}/${baseState.maxCapacitor.toInt()})."
                )
            }

            pendingWarpSite = site
            pendingWarpLandingRangeKm = clampedRange
            pendingAutoJumpAfterWarp = if (site.type == WarpSiteType.STARGATE && clampedRange <= 0.1f) site.targetSystemId else null
            pendingAutoDockOnWarp = false
            val rangeSuffix = if (clampedRange > 0.5f) " at ${clampedRange.toInt()} km" else ""

            baseState.copy(
                capacitor = (baseState.capacitor - warpCapCost).coerceAtLeast(0f),
                flightMode = FlightMode.ALIGNING,
                alignProgress = 0f,
                warpProgress = 0f,
                warpDistanceTotalAu = site.distanceAu,
                warpDistanceRemainingAu = site.distanceAu,
                warpTargetSiteName = site.name,
                autoDockOnArrival = false,
                activeOverlay = ActiveOverlay.NONE,
                lockedEntityIds = emptyList(),
                selectedEntityId = null,
                gateCloakRemainingSec = 0f,
                dangerAlertText = null,
                modules = baseState.modules.map { m ->
                    val cat = GameCatalog.moduleById[m.moduleId]?.category
                    val keepActive = cat == ModuleCategory.SHIELD_BOOSTER ||
                        cat == ModuleCategory.ARMOR_REPAIRER ||
                        cat == ModuleCategory.CAP_BATTERY ||
                        cat == ModuleCategory.AUTO_LOOT ||
                        cat == ModuleCategory.SECTOR_CLAIM_LINK ||
                        cat == ModuleCategory.ECCM_ARRAY
                    if (keepActive) m.copy(targetEntityId = null)
                    else m.copy(active = false, cycleProgress = 0f, targetEntityId = null)
                }
            )
        }
    }

    fun cancelWarp() {
        updateAction { s ->
            if (s.flightMode != FlightMode.ALIGNING) return@updateAction s
            pendingWarpSite = null
            pendingAutoJumpAfterWarp = null
            pendingAutoDockOnWarp = false
            s.copy(
                flightMode = FlightMode.IDLE,
                alignProgress = 0f,
                warpTargetSiteName = null,
                autoDockOnArrival = false,
                autopilotActive = false
            )
        }
    }

    private fun arriveAtSite(s: GameState, dest: WarpSite?): GameState {
        val site = dest ?: s.warpSites.first()
        val landingRange = pendingWarpLandingRangeKm
        pendingWarpLandingRangeKm = 0f
        val entities = generateEntitiesForSite(s.currentSystem, site, s.conqueredSystems[s.currentSystemId])
        val spawnZ = 3.5f + landingRange * 0.65f
        val rangeSuffix = if (landingRange > 0.5f) " (${landingRange.toInt()} km)" else ""
        val greeter = if (site.type == WarpSiteType.ASTEROID_BELT || site.type == WarpSiteType.ICE_FIELD) {
            entities.firstOrNull { it.type == EntityType.NPC_MINER }
        } else null
        // Reset any previous spy ambush; arm a new one only in non-high-sec ore fields every 3-5 trips
        spyAmbushPhase = 0
        spyAmbushTimer = 0f
        spyAmbushSiteId = null
        spyChatSent = false
        if (site.type == WarpSiteType.ASTEROID_BELT && s.currentSystem.security < 0.9) {
            oreFieldsUntilSpyAmbush--
            if (oreFieldsUntilSpyAmbush <= 0) {
                oreFieldsUntilSpyAmbush = Random.nextInt(3, 6)
                spyAmbushPhase = 1
                spyAmbushTimer = 10f + Random.nextFloat() * 8f
                spyAmbushSiteId = site.id
                spyChatSent = false
            }
        }
        val arrivalLogs = if (greeter != null) {
            ambientGankTimer = computeAmbientGankInterval(s.currentSystem.security)
            val greetings = listOf(
                "o7 Welcome to the field, pilot! Watch your overview for red gankersâ€”if they jump you, just type \"help\" in chat and defense fleet will warp in!",
                "o7 Fly safe out here! Red gank squads drop on miners every now and then. Just say \"help\" in local if you need backup!",
                "o7 Good to see another ship on grid. Keep an eye out for Vex's red gankersâ€”type \"help\" in chat anytime if you get tackled!"
            )
            appendLog(s.logs, "[LOCAL] ${greeter.name}: ${greetings[Random.nextInt(greetings.size)]}", 0xFFFAAD3F)
        } else s.logs
        val arrived = s.copy(
            currentSiteId = site.id,
            currentSiteName = site.name,
            entities = entities,
            logs = arrivalLogs,
            flightMode = FlightMode.IDLE,
            shipX = 0f, shipY = 0f, shipZ = spawnZ, shipSpeedMs = 0f,
            alignProgress = 0f,
            warpProgress = 0f,
            warpDistanceRemainingAu = 0f,
            warpCurrentSpeedAu = 0f,
            warpTargetSiteName = null,
            autoDockOnArrival = false,
            isInCitadelTether = (site.type == WarpSiteType.STATION && landingRange <= 0.5f),
            selectedEntityId = entities.firstOrNull()?.id
        )

        val shouldAutoDock = pendingAutoDockOnWarp || s.autoDockOnArrival
        pendingAutoDockOnWarp = false
        if (shouldAutoDock && site.type == WarpSiteType.STATION) {
            return dockAtStation(arrived)
        }

        val jumpDest = pendingAutoJumpAfterWarp
        pendingAutoJumpAfterWarp = null
        if (jumpDest != null && site.type == WarpSiteType.STARGATE) {
            return initiateGateJump(arrived, jumpDest)
        }
        return arrived
    }

    fun confirmPoliceWarningJump() {
        updateAndPersist { s ->
            val targetId = s.pendingPoliceWarningSystemId
            val cleared = s.copy(
                hasSeenPoliceStandingJumpWarning = true,
                pendingPoliceWarningSystemId = null,
                pendingPoliceWarningRegion = null,
                pendingPoliceWarningStanding = 0
            )
            if (!targetId.isNullOrEmpty()) initiateGateJump(cleared, targetId) else cleared
        }
    }

    fun cancelPoliceWarningJump() {
        updateAction { s ->
            s.copy(
                pendingPoliceWarningSystemId = null,
                pendingPoliceWarningRegion = null,
                pendingPoliceWarningStanding = 0
            )
        }
    }

    private fun initiateGateJump(s: GameState, targetSystemId: String): GameState {
        val destSys = GalaxyMap.systemById[targetSystemId] ?: return s
        val targetPoliceScore = s.getRegionStanding(destSys.region)
        if (destSys.security >= 0.1 && targetPoliceScore < 0 && !s.hasSeenPoliceStandingJumpWarning) {
            return s.copy(
                pendingPoliceWarningSystemId = targetSystemId,
                pendingPoliceWarningRegion = destSys.region,
                pendingPoliceWarningStanding = targetPoliceScore
            )
        }
        if (destSys.security < s.activeShip.recommendedMinSecurity) {
            val nowMs = System.currentTimeMillis()
            if (warnedGateTargetSystemId != targetSystemId || nowMs > warnedGateExpiresAtMs) {
                warnedGateTargetSystemId = targetSystemId
                warnedGateExpiresAtMs = nowMs + 12_000L
                val warn = "WARNING: Your ${s.activeShip.name} (${s.activeShip.shipClass.label}) is rated for ${s.activeShip.recommendedZoneLabel}. " +
                    "${destSys.name} is ${formatSec(destSys.security)} sec â€” your ship is outmatched there! Tap Jump Gate again within 12s to jump anyway."
                return s.copy(
                    logs = appendLog(s.logs, warn, 0xFFEF4444),
                    statusToast = "DANGER: ${s.activeShip.name} outmatched in ${destSys.name} (${formatSec(destSys.security)})! Tap Jump again to confirm."
                )
            }
            warnedGateTargetSystemId = null
        }
        val sysMapDist = hypot(destSys.mapX - s.currentSystem.mapX, destSys.mapY - s.currentSystem.mapY)
        val jumpCapCost = s.maxCapacitor * (0.12f + sysMapDist * 0.90f).coerceIn(0.12f, 0.30f)
        if (s.capacitor < jumpCapCost) {
            return s.copy(
                statusToast = "Insufficient CAP to jump! Need ${jumpCapCost.toInt()} CAP (${s.capacitor.toInt()}/${s.maxCapacitor.toInt()})."
            )
        }
        pendingJumpSystemId = targetSystemId
        return s.copy(
            capacitor = (s.capacitor - jumpCapCost).coerceAtLeast(0f),
            flightMode = FlightMode.JUMPING,
            jumpProgress = 0f,
            jumpTargetSystemName = destSys.name,
            activeOverlay = ActiveOverlay.NONE,
            lockedEntityIds = emptyList(),
            selectedEntityId = null,
            gateCloakRemainingSec = 0f,
            warpScrambleStrength = 0,
            inWarpBubble = false,
            dangerAlertText = null,
            modules = s.modules.map { m ->
                val cat = GameCatalog.moduleById[m.moduleId]?.category
                val keepActive = cat == ModuleCategory.SHIELD_BOOSTER ||
                    cat == ModuleCategory.ARMOR_REPAIRER ||
                    cat == ModuleCategory.CAP_BATTERY ||
                    cat == ModuleCategory.AUTO_LOOT ||
                    cat == ModuleCategory.SECTOR_CLAIM_LINK ||
                    cat == ModuleCategory.ECCM_ARRAY
                if (keepActive) m.copy(targetEntityId = null)
                else m.copy(active = false, cycleProgress = 0f, targetEntityId = null)
            }
        )
    }

    private fun arriveThroughStargate(s: GameState, targetSystemId: String?): GameState {
        val nextId = targetSystemId ?: return s.copy(flightMode = FlightMode.IDLE)
        val prevSystemId = s.currentSystemId
        val nextSys = GalaxyMap.systemById[nextId] ?: return s.copy(flightMode = FlightMode.IDLE)
        val sov = s.conqueredSystems[nextSys.id]
        val sites = generateSitesForSystem(nextSys, sov, s.discoveredSiteIds)
        // Arrive at the return Stargate facing into the new system!
        val arrivalGate = sites.firstOrNull { it.type == WarpSiteType.STARGATE && it.targetSystemId == prevSystemId }
            ?: sites.firstOrNull { it.type == WarpSiteType.STARGATE }
            ?: sites.first()
        val entities = generateEntitiesForSite(nextSys, arrivalGate, sov, isGateArrival = true)
        val hasCamp = entities.any { it.type == EntityType.PIRATE_RAT }
        val hasBubble = entities.any { it.type == EntityType.WARP_BUBBLE }
        val remainingRoute = if (s.autopilotRoute.firstOrNull() == nextSys.id) s.autopilotRoute.drop(1) else s.autopilotRoute
        val nextAutopilot = if (hasCamp || hasBubble || remainingRoute.isEmpty()) false else s.autopilotActive

        val arrivalLog = when {
            hasBubble -> "DANGER! Arrived in ${nextSys.name} (${formatSec(nextSys.security)}) inside an INTERDICTION BUBBLE! 6s Gate Cloak active!"
            hasCamp -> "WARNING! Pirate Gatecamp at ${nextSys.name} (${formatSec(nextSys.security)})! 6s Gate Cloak active!"
            else -> "Jumped to ${nextSys.name} (${formatSec(nextSys.security)} ${nextSys.securityBand.label}). 6s Gate Cloak active."
        }

        scheduleCloudPush(debounceMs = 900L)
        return s.copy(
            currentSystemId = nextSys.id,
            currentSiteId = arrivalGate.id,
            currentSiteName = arrivalGate.name,
            warpSites = sites,
            entities = entities,
            flightMode = FlightMode.IDLE,
            shipX = 0f, shipY = 0f, shipZ = -3.0f, shipSpeedMs = 0f,
            jumpProgress = 0f,
            jumpTargetSystemName = null,
            autopilotRoute = remainingRoute,
            autopilotActive = nextAutopilot,
            gateCloakRemainingSec = 30.0f,
            isInCitadelTether = false,
            lockedEntityIds = emptyList(),
            selectedEntityId = entities.firstOrNull { it.type == EntityType.PIRATE_RAT }?.id ?: entities.firstOrNull()?.id,
            dangerAlertText = if (hasBubble) "INTERDICTION BUBBLE! Cloak 6s" else if (hasCamp) "GATECAMP DETECTED! Cloak 6s" else null,
            saveUpdatedAtMs = System.currentTimeMillis(),
            logs = if (hasCamp || hasBubble) appendLog(s.logs, arrivalLog, 0xFFEF4444) else s.logs
        )
    }

    fun dockAtCurrentStation() {
        updateAction { s ->
            if (s.flightMode == FlightMode.DOCKED) {
                return@updateAction s.copy(activeOverlay = ActiveOverlay.STATION)
            }
            if (s.flightMode == FlightMode.ALIGNING || s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAction s
            }
            val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION }
                ?: return@updateAction s
            if (s.currentSiteId == citadelSite.id) {
                return@updateAction dockAtStation(s)
            }
            if (s.modules.any { it.active && it.moduleId == "bastion_mk1" }) {
                return@updateAction s.copy(statusToast = "Disengage Bastion Overdrive Core before warping!")
            }
            if (s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAction s
            }
            if (isWarpDisrupted(s)) {
                return@updateAction s.copy(
                    logs = appendLog(
                        s.logs,
                        if (s.inWarpBubble) "Warp Drive Disrupted! Escape Interdiction Bubble before docking!"
                        else "Warp Scrambled! Destroy tacklers before warping to Starport!",
                        0xFFEF4444
                    )
                )
            }
            pendingWarpSite = citadelSite
            pendingAutoJumpAfterWarp = null
            pendingAutoDockOnWarp = true
            s.copy(
                flightMode = FlightMode.ALIGNING,
                alignProgress = 0f,
                warpProgress = 0f,
                warpDistanceTotalAu = citadelSite.distanceAu,
                warpDistanceRemainingAu = citadelSite.distanceAu,
                warpTargetSiteName = citadelSite.name,
                autoDockOnArrival = true,
                activeOverlay = ActiveOverlay.NONE,
                lockedEntityIds = emptyList(),
                selectedEntityId = null,
                gateCloakRemainingSec = 0f,
                modules = s.modules.map { m ->
                    val cat = GameCatalog.moduleById[m.moduleId]?.category
                    val keepActive = cat == ModuleCategory.SHIELD_BOOSTER ||
                        cat == ModuleCategory.ARMOR_REPAIRER ||
                        cat == ModuleCategory.CAP_BATTERY ||
                        cat == ModuleCategory.AUTO_LOOT ||
                        cat == ModuleCategory.SECTOR_CLAIM_LINK ||
                        cat == ModuleCategory.ECCM_ARRAY
                    if (keepActive) m.copy(targetEntityId = null)
                    else m.copy(active = false, cycleProgress = 0f, targetEntityId = null)
                }
            )
        }
    }

    private fun dockAtStation(s: GameState): GameState {
        // Automatically transfer ore/moon/loot hold into station hangar on dock!
        val nextHangarOres = s.hangarOres.toMutableMap()
        s.oreHold.forEach { (k, v) -> nextHangarOres[k] = (nextHangarOres[k] ?: 0) + v }
        val nextHangarMoons = s.hangarMoonOres.toMutableMap()
        s.moonHold.forEach { (k, v) -> nextHangarMoons[k] = (nextHangarMoons[k] ?: 0) + v }
        val nextHangarLoot = s.hangarLoot.toMutableMap()
        s.lootHold.forEach { (k, v) -> nextHangarLoot[k] = (nextHangarLoot[k] ?: 0) + v }

        val stationName = s.currentSystem.stationName ?: "${s.currentSystem.name} Sanctuary"
        val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION }
        scheduleCloudPush(debounceMs = 800L)
        val docked = s.copy(
            flightMode = FlightMode.DOCKED,
            currentSiteId = citadelSite?.id ?: "station_${s.currentSystemId}",
            currentSiteName = stationName,
            entities = if (citadelSite != null) generateEntitiesForSite(s.currentSystem, citadelSite, s.conqueredSystems[s.currentSystemId]) else s.entities,
            shield = s.maxShield,
            armor = s.maxArmor,
            hull = s.maxHull,
            capacitor = s.maxCapacitor,
            oreHold = emptyMap(),
            moonHold = emptyMap(),
            lootHold = emptyMap(),
            hangarOres = nextHangarOres,
            hangarMoonOres = nextHangarMoons,
            hangarLoot = nextHangarLoot,
            lockedEntityIds = emptyList(),
            selectedEntityId = null,
            dronesDeployed = false,
            autoDockOnArrival = false,
            isInCitadelTether = true,
            warpScrambleStrength = 0,
            inWarpBubble = false,
            dangerAlertText = null,
            modules = s.modules.map { it.copy(active = false, cycleProgress = 0f, targetEntityId = null) },
            activeOverlay = ActiveOverlay.STATION,
            saveUpdatedAtMs = System.currentTimeMillis(),
            logs = appendLog(s.logs, "Docked inside $stationName. Ship repaired & cargo stored in Starport Hangar.", 0xFF22C55E)
        )
        return autoInsureOwnedShips(docked)
    }

    fun undock() {
        updateAndPersist { s ->
            if (s.flightMode != FlightMode.DOCKED) {
                return@updateAndPersist if (s.activeOverlay == ActiveOverlay.STATION) s.copy(activeOverlay = ActiveOverlay.NONE) else s
            }
            val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION } ?: s.warpSites.first()
            val entities = generateEntitiesForSite(s.currentSystem, citadelSite, s.conqueredSystems[s.currentSystemId])
            val citadelEntity = entities.firstOrNull { it.type == EntityType.STATION }
            val spawnZ = if (citadelEntity != null) citadelEntity.z + 37.5f else 37.5f
            val nextMods = s.modules.map { m ->
                val cat = GameCatalog.moduleById[m.moduleId]?.category
                if (cat == ModuleCategory.SHIELD_BOOSTER ||
                    cat == ModuleCategory.ARMOR_REPAIRER ||
                    cat == ModuleCategory.CAP_BATTERY ||
                    cat == ModuleCategory.AUTO_LOOT ||
                    cat == ModuleCategory.SECTOR_CLAIM_LINK ||
                    cat == ModuleCategory.ECCM_ARRAY
                ) m.copy(active = true, cycleProgress = 0f) else m
            }
            s.copy(
                flightMode = FlightMode.IDLE,
                currentSiteId = citadelSite.id,
                currentSiteName = citadelSite.name,
                entities = entities,
                modules = nextMods,
                dronesDeployed = s.activeShip.droneBandwidth > 0,
                shipX = 0f, shipY = 0f, shipZ = spawnZ, shipYaw = 0f, shipSpeedMs = 0f,
                isInCitadelTether = true,
                activeOverlay = ActiveOverlay.NONE,
                wingmanRunStartCredits = s.credits,
                logs = if (s.wingmanHired) {
                    appendLog(
                        s.logs,
                        "[LOCAL] ${s.wingmanName} (Wingman): Undocked and synced on your wing. I've got your six â€” let's make some credits.",
                        0xFF22C55E
                    )
                } else s.logs
            )
        }
    }

    fun setHomeCitadel() {
        updateAndPersist { s ->
            val citadelName = s.currentSystem.stationName ?: "${s.currentSystem.name} Starport"
            s.copy(
                homeCitadelSystemId = s.currentSystemId,
                logs = appendLog(s.logs, "Home Clone bound to $citadelName (${s.currentSystem.name}).", 0xFF22C55E)
            )
        }
    }

    fun setAutopilotDestination(targetSystemId: String) {
        updateAction { s ->
            val route = GalaxyMap.findRoute(s.currentSystemId, targetSystemId)
            if (route.isEmpty()) return@updateAction s
            val targetName = GalaxyMap.systemById[targetSystemId]?.name ?: targetSystemId
            s.copy(
                autopilotRoute = route,
                autopilotActive = false
            )
        }
    }

    fun toggleAutopilot() {
        updateAction { s ->
            if (s.autopilotRoute.isEmpty()) return@updateAction s
            val next = !s.autopilotActive
            if (next && s.flightMode == FlightMode.IDLE) {
                val nextId = s.autopilotRoute.first()
                val gateSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STARGATE && it.targetSystemId == nextId }
                if (gateSite != null && !isWarpDisrupted(s)) {
                    pendingWarpSite = gateSite
                    pendingAutoJumpAfterWarp = nextId
                    pendingAutoDockOnWarp = false
                    return@updateAction s.copy(
                        autopilotActive = true,
                        flightMode = FlightMode.ALIGNING,
                        alignProgress = 0f,
                        warpProgress = 0f,
                        warpDistanceTotalAu = gateSite.distanceAu,
                        warpDistanceRemainingAu = gateSite.distanceAu,
                        warpTargetSiteName = gateSite.name,
                        gateCloakRemainingSec = 0f,
                        activeOverlay = ActiveOverlay.NONE
                    )
                }
            }
            s.copy(
                autopilotActive = next
            )
        }
    }

    fun cancelAutopilot() {
        updateAction { s ->
            s.copy(
                autopilotRoute = emptyList(),
                autopilotActive = false
            )
        }
    }

    fun jumpNextAutopilotHop() {
        updateAction { s ->
            val nextId = s.autopilotRoute.firstOrNull() ?: return@updateAction s
            val gateSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STARGATE && it.targetSystemId == nextId }
                ?: return@updateAction s
            if (s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) return@updateAction s
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter cannot warp! Use Singularity Jump Portal outside Starport.")
            }

            val baseState = if (s.flightMode == FlightMode.DOCKED) {
                val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION } ?: s.warpSites.first()
                val stEntities = generateEntitiesForSite(s.currentSystem, citadelSite, s.conqueredSystems[s.currentSystemId])
                val stEnt = stEntities.firstOrNull { it.type == EntityType.STATION }
                s.copy(
                    flightMode = FlightMode.IDLE,
                    currentSiteId = citadelSite.id,
                    currentSiteName = citadelSite.name,
                    entities = stEntities,
                    shipX = 0f, shipY = 0f, shipZ = if (stEnt != null) stEnt.z + 37.5f else 37.5f,
                    isInCitadelTether = true,
                    activeOverlay = ActiveOverlay.NONE
                )
            } else s

            if (baseState.currentSiteId == gateSite.id) {
                return@updateAction initiateGateJump(baseState, nextId)
            }
            if (isWarpDisrupted(baseState)) {
                return@updateAction baseState.copy(
                    logs = appendLog(baseState.logs, "Warp Disrupted! Break tackle or escape bubble to reach Stargate!", 0xFFEF4444)
                )
            }
            pendingWarpSite = gateSite
            pendingAutoJumpAfterWarp = nextId
            pendingAutoDockOnWarp = false
            baseState.copy(
                flightMode = FlightMode.ALIGNING,
                alignProgress = 0f,
                warpProgress = 0f,
                warpDistanceTotalAu = gateSite.distanceAu,
                warpDistanceRemainingAu = gateSite.distanceAu,
                warpTargetSiteName = gateSite.name,
                activeOverlay = ActiveOverlay.NONE,
                gateCloakRemainingSec = 0f
            )
        }
    }

    fun jumpToSystem(targetSystemId: String) {
        updateAction { s ->
            if (s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) return@updateAction s
            if (s.activeShip.shipClass == ShipClass.HAULER) {
                return@updateAction s.copy(statusToast = "Titan Freighter cannot warp! Use Singularity Jump Portal outside Starport.")
            }
            val route = if (targetSystemId in s.currentSystem.connections) {
                listOf(targetSystemId)
            } else {
                GalaxyMap.findRoute(s.currentSystemId, targetSystemId)
            }
            if (route.isEmpty()) return@updateAction s
            val nextId = route.first()
            val gateSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STARGATE && it.targetSystemId == nextId }
                ?: return@updateAction s

            val baseState = if (s.flightMode == FlightMode.DOCKED) {
                val citadelSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION } ?: s.warpSites.first()
                val stEntities = generateEntitiesForSite(s.currentSystem, citadelSite, s.conqueredSystems[s.currentSystemId])
                val stEnt = stEntities.firstOrNull { it.type == EntityType.STATION }
                s.copy(
                    flightMode = FlightMode.IDLE,
                    currentSiteId = citadelSite.id,
                    currentSiteName = citadelSite.name,
                    entities = stEntities,
                    shipX = 0f, shipY = 0f, shipZ = if (stEnt != null) stEnt.z + 37.5f else 37.5f,
                    isInCitadelTether = true,
                    activeOverlay = ActiveOverlay.NONE
                )
            } else s

            if (baseState.currentSiteId == gateSite.id) {
                return@updateAction initiateGateJump(baseState.copy(autopilotRoute = route, autopilotActive = route.size > 1), nextId)
            }
            if (isWarpDisrupted(baseState)) {
                return@updateAction baseState.copy(
                    autopilotRoute = route,
                    logs = appendLog(baseState.logs, "Route plotted, but Warp Drive is disrupted! Clear tackle/bubble first!", 0xFFEF4444)
                )
            }

            pendingWarpSite = gateSite
            pendingAutoJumpAfterWarp = nextId
            pendingAutoDockOnWarp = false
            baseState.copy(
                autopilotRoute = route,
                autopilotActive = (route.size > 1),
                flightMode = FlightMode.ALIGNING,
                alignProgress = 0f,
                warpProgress = 0f,
                warpDistanceTotalAu = gateSite.distanceAu,
                warpDistanceRemainingAu = gateSite.distanceAu,
                warpTargetSiteName = gateSite.name,
                activeOverlay = ActiveOverlay.NONE,
                gateCloakRemainingSec = 0f,
                logs = appendLog(
                    baseState.logs,
                    "Plot ${route.size}j -> Aligning to ${gateSite.name} (${String.format("%.1f", gateSite.distanceAu)} AU)",
                    0xFFFAAD3F
                )
            )
        }
    }

    // === ECONOMY, REFINING, MARKET, SHIPYARD, FITTING ===

    fun refineAllOres() {
        updateAndPersist { s ->
            if (s.hangarOres.isEmpty()) return@updateAndPersist s
            val sovOutpostBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.08 else 0.0
            val eff = 0.52 + ((s.skillLevels[SkillType.REPROCESSING] ?: 1) - 1) * 0.04 + sovOutpostBonus
            val nextMinerals = s.hangarMinerals.toMutableMap()
            s.hangarOres.forEach { (ore, qty) ->
                val batches = qty / 100.0
                if (batches > 0.0) {
                    ore.refineYieldPer100.forEach { (min, per100) ->
                        val gained = (batches * per100 * eff).toInt()
                        if (gained > 0) nextMinerals[min] = (nextMinerals[min] ?: 0) + gained
                    }
                }
            }
            val totalUnits = s.hangarOres.values.sum()
            advanceContracts(
                s.copy(
                    hangarOres = emptyMap(),
                    hangarMinerals = nextMinerals,
                    logs = appendLog(s.logs, "Refined all ore at ${(eff * 100).toInt()}% Starport efficiency!", 0xFF22C55E)
                ),
                ContractType.REFINING_ORDER,
                totalUnits
            )
        }
    }

    fun calculateSellPayout(basePrice: Long, quantity: Int, marketMultiplier: Double): Long {
        return (basePrice * quantity * marketMultiplier).toLong()
    }

    fun sellHangarOre(type: OreType, quantity: Int) {
        updateAndPersist { s ->
            val available = s.hangarOres[type] ?: 0
            if (available <= 0) return@updateAndPersist s.copy(statusToast = "No units available to sell.")
            val toSell = minOf(quantity, available)
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val payout = calculateSellPayout(type.basePrice, toSell, mult)

            val nextHangar = s.hangarOres.toMutableMap()
            val remaining = available - toSell
            if (remaining <= 0) nextHangar.remove(type) else nextHangar[type] = remaining

            s.copy(
                credits = s.credits + payout,
                hangarOres = nextHangar,
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                statusToast = "Sold ${toSell}x ${type.displayName} for ${formatCr(payout)}!",
                logs = appendLog(s.logs, "Sold ${toSell}x ${type.displayName} at ${String.format("%.2f", mult)}x for ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun sellHangarMineral(type: MineralType, quantity: Int) {
        updateAndPersist { s ->
            val available = s.hangarMinerals[type] ?: 0
            if (available <= 0) return@updateAndPersist s.copy(statusToast = "No units available to sell.")
            val toSell = minOf(quantity, available)
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val payout = calculateSellPayout(type.basePrice, toSell, mult)

            val nextHangar = s.hangarMinerals.toMutableMap()
            val remaining = available - toSell
            if (remaining <= 0) nextHangar.remove(type) else nextHangar[type] = remaining

            s.copy(
                credits = s.credits + payout,
                hangarMinerals = nextHangar,
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                statusToast = "Sold ${toSell}x ${type.displayName} for ${formatCr(payout)}!",
                logs = appendLog(s.logs, "Sold ${toSell}x ${type.displayName} at ${String.format("%.2f", mult)}x for ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun sellHangarMoonOre(type: MoonOreType, quantity: Int) {
        updateAndPersist { s ->
            val available = s.hangarMoonOres[type] ?: 0
            if (available <= 0) return@updateAndPersist s.copy(statusToast = "No units available to sell.")
            val toSell = minOf(quantity, available)
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val payout = calculateSellPayout(type.basePrice, toSell, mult)

            val nextHangar = s.hangarMoonOres.toMutableMap()
            val remaining = available - toSell
            if (remaining <= 0) nextHangar.remove(type) else nextHangar[type] = remaining

            s.copy(
                credits = s.credits + payout,
                hangarMoonOres = nextHangar,
                wealth = s.wealth.copy(
                    lifetimeMoonCr = s.wealth.lifetimeMoonCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                statusToast = "Sold ${toSell}x ${type.displayName} for ${formatCr(payout)}!",
                logs = appendLog(s.logs, "Sold ${toSell}x ${type.displayName} (Moon) at ${String.format("%.2f", mult)}x for ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun sellHangarLoot(type: LootItemType, quantity: Int) {
        updateAndPersist { s ->
            val available = s.hangarLoot[type] ?: 0
            if (available <= 0) return@updateAndPersist s.copy(statusToast = "No units available to sell.")
            val toSell = minOf(quantity, available)
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val payout = calculateSellPayout(type.basePrice, toSell, mult)

            val nextHangar = s.hangarLoot.toMutableMap()
            val remaining = available - toSell
            if (remaining <= 0) nextHangar.remove(type) else nextHangar[type] = remaining

            s.copy(
                credits = s.credits + payout,
                hangarLoot = nextHangar,
                wealth = s.wealth.copy(
                    lifetimeStashCr = s.wealth.lifetimeStashCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                statusToast = "Sold ${toSell}x ${type.displayName} for ${formatCr(payout)}!",
                logs = appendLog(s.logs, "Sold ${toSell}x ${type.displayName} at ${String.format("%.2f", mult)}x for ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun sellAllHangarOres() {
        updateAndPersist { s ->
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val total = s.hangarOres.entries.filter { it.value > 0 }.sumOf { (o, q) -> calculateSellPayout(o.basePrice, q, mult) }
            if (total <= 0L) return@updateAndPersist s.copy(statusToast = "No raw ores in hangar to sell.")

            s.copy(
                credits = s.credits + total,
                hangarOres = emptyMap(),
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + total,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + total
                ),
                statusToast = "Sold all raw ores for ${formatCr(total)}!",
                logs = appendLog(s.logs, "Sold all raw ores for +${formatCr(total)}.", 0xFF22C55E)
            )
        }
    }

    fun sellAllHangarMoonOres() {
        updateAndPersist { s ->
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val total = s.hangarMoonOres.entries.filter { it.value > 0 }.sumOf { (m, q) -> calculateSellPayout(m.basePrice, q, mult) }
            if (total <= 0L) return@updateAndPersist s.copy(statusToast = "No moon ores in hangar to sell.")

            s.copy(
                credits = s.credits + total,
                hangarMoonOres = emptyMap(),
                wealth = s.wealth.copy(
                    lifetimeMoonCr = s.wealth.lifetimeMoonCr + total,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + total
                ),
                statusToast = "Sold all moon ores for ${formatCr(total)}!",
                logs = appendLog(s.logs, "Sold all moon ores for +${formatCr(total)}.", 0xFF22C55E)
            )
        }
    }

    fun sellAllHangarLoot() {
        updateAndPersist { s ->
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val total = s.hangarLoot.entries.filter { it.value > 0 }.sumOf { (l, q) -> calculateSellPayout(l.basePrice, q, mult) }
            if (total <= 0L) return@updateAndPersist s.copy(statusToast = "No salvage or loot in hangar to sell.")

            s.copy(
                credits = s.credits + total,
                hangarLoot = emptyMap(),
                wealth = s.wealth.copy(
                    lifetimeStashCr = s.wealth.lifetimeStashCr + total,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + total
                ),
                statusToast = "Sold all salvage & loot for ${formatCr(total)}!",
                logs = appendLog(s.logs, "Sold all salvage & loot for +${formatCr(total)}.", 0xFF22C55E)
            )
        }
    }

    fun sellAllHangarMinerals() {
        updateAndPersist { s ->
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val total = s.hangarMinerals.entries.filter { it.value > 0 }.sumOf { (m, q) -> calculateSellPayout(m.basePrice, q, mult) }
            if (total <= 0L) return@updateAndPersist s.copy(statusToast = "No refined minerals in hangar to sell.")

            s.copy(
                credits = s.credits + total,
                hangarMinerals = emptyMap(),
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + total,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + total
                ),
                statusToast = "Sold all refined minerals for ${formatCr(total)}!",
                logs = appendLog(s.logs, "Sold all refined minerals for +${formatCr(total)}.", 0xFF22C55E)
            )
        }
    }

    fun sellAllHangarItems() {
        updateAndPersist { s ->
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val mult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val oreCr = s.hangarOres.entries.filter { it.value > 0 }.sumOf { (o, q) -> calculateSellPayout(o.basePrice, q, mult) }
            val minCr = s.hangarMinerals.entries.filter { it.value > 0 }.sumOf { (m, q) -> calculateSellPayout(m.basePrice, q, mult) }
            val moonCr = s.hangarMoonOres.entries.filter { it.value > 0 }.sumOf { (m, q) -> calculateSellPayout(m.basePrice, q, mult) }
            val lootCr = s.hangarLoot.entries.filter { it.value > 0 }.sumOf { (l, q) -> calculateSellPayout(l.basePrice, q, mult) }
            val total = oreCr + minCr + moonCr + lootCr
            if (total <= 0L) return@updateAndPersist s
            advanceContracts(
                s.copy(
                    credits = s.credits + total,
                    hangarOres = emptyMap(),
                    hangarMinerals = emptyMap(),
                    hangarMoonOres = emptyMap(),
                    hangarLoot = emptyMap(),
                    wealth = s.wealth.copy(
                        lifetimeMiningCr = s.wealth.lifetimeMiningCr + oreCr + minCr,
                        lifetimeMoonCr = s.wealth.lifetimeMoonCr + moonCr,
                        lifetimeStashCr = s.wealth.lifetimeStashCr + lootCr,
                        sessionEarnedCr = s.wealth.sessionEarnedCr + total
                    ),
                    statusToast = "Sold all Hangar items for ${formatCr(total)}!",
                    logs = appendLog(s.logs, "Sold Hangar stock for +${formatCr(total)} (${(mult * 100).toInt()}% regional rate)!", 0xFF22C55E)
                ),
                ContractType.MARKET_DELIVERY,
                maxOf(1, (total / 1_000L).coerceAtMost(Int.MAX_VALUE.toLong()).toInt())
            )
        }
    }

    // ===================== ALIEN SPACE (XENORIFT MODE) =====================

    fun hasRiftDriveFitted(state: GameState? = null): Boolean {
        val s = state ?: this.state.value
        return s.modules.any { m ->
            val def = GameCatalog.moduleById[m.moduleId]
            def?.category == ModuleCategory.RIFT_DRIVE
        }
    }

    fun requestEnterAlienSpace() {
        updateAndPersist { s ->
            if (s.inAlienSpace) {
                return@updateAndPersist s.copy(statusToast = "Already inside Alien Xenorift!")
            }
            if (!hasRiftDriveFitted(s)) {
                return@updateAndPersist s.copy(statusToast = "Fit a Xenorift Dimensional Drive in a Mid slot first.")
            }
            if (s.modules.any { it.active && it.moduleId == "bastion_mk1" }) {
                return@updateAndPersist s.copy(statusToast = "Disengage Bastion Overdrive Core before warping!")
            }
            if (s.flightMode == FlightMode.WARPING || s.flightMode == FlightMode.JUMPING) {
                return@updateAndPersist s.copy(statusToast = "Finish warp/jump transit first.")
            }
            s.copy(showAlienWarningModal = true)
        }
    }

    fun cancelEnterAlienSpace() {
        updateAndPersist { s -> s.copy(showAlienWarningModal = false) }
    }

    fun confirmEnterAlienSpace() {
        updateAndPersist { s ->
            if (!hasRiftDriveFitted(s)) {
                return@updateAndPersist s.copy(showAlienWarningModal = false, statusToast = "No Xenorift Drive fitted.")
            }
            val baseState = if (s.flightMode == FlightMode.DOCKED) s.copy(flightMode = FlightMode.IDLE) else s

            val list = mutableListOf<SpaceEntity>()
            val rng = java.util.Random()
            for (i in 0 until 10) {
                val arc = (i / 10f) * Math.PI.toFloat() * 2f
                val rad = 11f + rng.nextFloat() * 14f
                val units = 2200 + rng.nextInt(1800)
                list.add(
                    SpaceEntity(
                        id = "xeno_rock_$i",
                        name = "Xenocrystal Cluster",
                        type = EntityType.ASTEROID,
                        x = Math.cos(arc.toDouble()).toFloat() * rad,
                        y = (rng.nextFloat() - 0.5f) * 5f,
                        z = Math.sin(arc.toDouble()).toFloat() * rad - 8f,
                        radius = 2.2f + rng.nextFloat() * 1.4f,
                        oreType = OreType.MERCOXIUM,
                        remainingUnits = units,
                        maxUnits = units,
                        seed = rng.nextFloat() * 100f
                    )
                )
            }
            list.add(
                SpaceEntity(
                    id = "rift_exit_conduit",
                    name = "Xenorift Extraction Conduit",
                    type = EntityType.RIFT_EXIT,
                    x = 0f, y = 0f, z = -34f,
                    radius = 4.2f
                )
            )

            baseState.copy(
                returnSystemId = baseState.currentSystemId,
                returnSiteId = baseState.currentSiteId,
                showAlienWarningModal = false,
                inAlienSpace = true,
                alienWaveNumber = 1,
                isInCitadelTether = false,
                gateCloakRemainingSec = 0f,
                autopilotActive = false,
                lockedEntityIds = emptyList(),
                selectedEntityId = null,
                beams = emptyList(),
                entities = list,
                currentSiteName = "UNSTABLE XENORIFT SECTOR",
                shipX = 0f, shipY = 0f, shipZ = 14f,
                shipYaw = Math.PI.toFloat(),
                flightMode = FlightMode.IDLE,
                shipSpeedMs = 45f,
                logs = appendLog(baseState.logs, "XENORIFT BREACHED! Massive rewards ahead â€” DO NOT GO AFK OR YOU WILL DIE!", 0xFFEF4444),
                statusToast = "Entered Alien Space! Keep moving & watch shields!"
            )
        }
    }

    fun exitAlienSpace() {
        updateAndPersist { s ->
            if (!s.inAlienSpace) return@updateAndPersist s
            val retSys = if (!s.returnSystemId.isNullOrBlank() && GalaxyMap.systemById.containsKey(s.returnSystemId)) s.returnSystemId else s.currentSystemId
            val sysDef = GalaxyMap.systemById[retSys] ?: s.currentSystem
            val sov = s.conqueredSystems[retSys]
            val sites = generateSitesForSystem(sysDef, sov, s.discoveredSiteIds)
            val site = (if (!s.returnSiteId.isNullOrBlank()) sites.firstOrNull { it.id == s.returnSiteId } else null)
                ?: sites.firstOrNull { it.type == WarpSiteType.STATION }
                ?: sites.firstOrNull()
                ?: WarpSite("station_$retSys", "Station", WarpSiteType.STATION, "", 0f)

            s.copy(
                inAlienSpace = false,
                alienWaveNumber = 0,
                currentSystemId = retSys,
                warpSites = sites,
                returnSystemId = null,
                returnSiteId = null,
                currentSiteId = site.id,
                currentSiteName = site.name,
                entities = generateEntitiesForSite(sysDef, site, sov),
                lockedEntityIds = emptyList(),
                selectedEntityId = null,
                beams = emptyList(),
                shipX = 0f, shipY = 0f, shipZ = 6f,
                flightMode = FlightMode.IDLE,
                logs = appendLog(s.logs, "Exited Xenorift safely. Dimensional portal collapsed.", 0xFF22C55E),
                statusToast = "Returned from Alien Space!"
            )
        }
    }

    private fun autoInsureOwnedShips(s: GameState): GameState {
        if (!s.autoInsureShips) return s
        var remCredits = s.credits
        val newlyInsured = mutableSetOf<String>()
        var totalCost = 0L
        val ordered = s.ownedShipIds.sortedByDescending { it == s.activeShipId }
        for (id in ordered) {
            if (id == "corvette_drifter" || id in s.insuredShipIds) continue
            val ship = GameCatalog.shipById[id] ?: continue
            val cost = maxOf(25_000L, Math.round(ship.price * 0.18))
            if (remCredits >= cost) {
                remCredits -= cost
                newlyInsured.add(id)
                totalCost += cost
            }
        }
        if (newlyInsured.isEmpty()) return s
        return s.copy(
            credits = remCredits,
            insuredShipIds = s.insuredShipIds + newlyInsured,
            logs = appendLog(s.logs, "Auto-Insured ${newlyInsured.size} ship(s) for ${formatCr(totalCost)}.", 0xFF22C55E)
        )
    }

    fun toggleAutoInsureShips() {
        updateAndPersist { s ->
            val nextState = !s.autoInsureShips
            val toggled = s.copy(
                autoInsureShips = nextState,
                statusToast = if (nextState) "Auto-Insure Ships: ON" else "Auto-Insure Ships: OFF",
                logs = appendLog(s.logs, if (nextState) "Auto-Insurance enabled for all ships." else "Auto-Insurance disabled.", 0xFF22C55E)
            )
            if (nextState) autoInsureOwnedShips(toggled) else toggled
        }
    }

    fun payRegionalBounty() {
        updateAndPersist { s ->
            val reg = s.currentSystem.region
            val st = s.getRegionStanding(reg)
            if (st >= 0) return@updateAndPersist s.copy(statusToast = "No active bounty in $reg (Standing: $st).")
            val cost = s.getRegionalBountyCost(reg)
            if (s.credits < cost) return@updateAndPersist s.copy(statusToast = "Need ${formatCr(cost)} to clear your $reg bounty.")
            s.copy(
                credits = s.credits - cost,
                regionStandings = s.regionStandings + (reg to 0),
                statusToast = "Bounty paid! $reg standing reset to 0.",
                logs = appendLog(s.logs, "[LOCAL] AEGIS Police: Bounty of ${formatCr(cost)} paid in $reg. Standing reset to 0.", 0xFF22C55E)
            )
        }
    }

    private fun createPoliceShip(id: String, name: String, role: String, x: Float, y: Float, z: Float): SpaceEntity =
        when (role) {
            "INTERCEPTOR" -> SpaceEntity(
                id = id, name = name, type = EntityType.PIRATE_RAT, isPolice = true, policeRole = "INTERCEPTOR",
                x = x, y = y, z = z, radius = 0.85f,
                shield = 450f, maxShield = 450f, armor = 320f, maxArmor = 320f, hull = 250f, maxHull = 250f,
                dps = 28f, scramStrength = 4
            )
            "BATTLECRUISER" -> SpaceEntity(
                id = id, name = name, type = EntityType.PIRATE_RAT, isPolice = true, policeRole = "BATTLECRUISER",
                x = x, y = y, z = z, radius = 2.1f,
                shield = 6500f, maxShield = 6500f, armor = 5200f, maxArmor = 5200f, hull = 4000f, maxHull = 4000f,
                dps = 140f, scramStrength = 0
            )
            "DREADNOUGHT" -> SpaceEntity(
                id = id, name = name, type = EntityType.PIRATE_RAT, isPolice = true, policeRole = "DREADNOUGHT",
                isDreadnought = true, x = x, y = y, z = z, radius = 4.6f,
                shield = 180_000f, maxShield = 180_000f, armor = 180_000f, maxArmor = 180_000f, hull = 140_000f, maxHull = 140_000f,
                dps = 999_999f, scramStrength = 8
            )
            else -> SpaceEntity(
                id = id, name = name, type = EntityType.PIRATE_RAT, isPolice = true, policeRole = "GUNNER",
                x = x, y = y, z = z, radius = 1.4f,
                shield = 1800f, maxShield = 1800f, armor = 1400f, maxArmor = 1400f, hull = 1100f, maxHull = 1100f,
                dps = 65f, scramStrength = 0
            )
        }

    private fun recordFriendlyCrime(
        system: StarSystemDef,
        regionStandings: Map<String, Int>,
        entities: MutableList<SpaceEntity>,
        logs: List<CombatLogEntry>,
        shipX: Float,
        shipY: Float,
        shipZ: Float,
        killed: Boolean
    ): Pair<Map<String, Int>, List<CombatLogEntry>> {
        val reg = system.region
        val prev = regionStandings[reg] ?: 0
        val delta = if (killed) -2 else -1
        var next = (prev + delta).coerceIn(-5, 5)
        if (system.security >= 0.1 && next >= 0) {
            next = -1
        }
        val updatedStandings = regionStandings + (reg to next)
        val prevStr = if (prev > 0) "+$prev" else "$prev"
        val nextStr = if (next > 0) "+$next" else "$next"
        var outLogs = appendLog(logs, "[LOCAL] AEGIS Police: CRIMINAL ACT in $reg! Standing $prevStr -> $nextStr.", 0xFFEF4444)
        if (system.security >= 0.1) {
            outLogs = spawnPoliceResponse(system, updatedStandings, entities, outLogs, shipX, shipY, shipZ, forceImmediate = true)
        }
        hasUnsavedProgress = true
        return Pair(updatedStandings, outLogs)
    }

    private fun spawnPoliceResponse(
        system: StarSystemDef,
        regionStandings: Map<String, Int>,
        entities: MutableList<SpaceEntity>,
        logs: List<CombatLogEntry>,
        shipX: Float,
        shipY: Float,
        shipZ: Float,
        forceImmediate: Boolean = false
    ): List<CombatLogEntry> {
        if (system.security <= 0.0) return logs
        val st = regionStandings[system.region] ?: 0
        var outLogs = logs
        if (!forceImmediate) {
            if (st >= 1) return outLogs
            if (st == 0) {
                return appendLog(outLogs, "[LOCAL] AEGIS Police: Final warning, pilot. Your standing in ${system.region} is 0 â€” stand down!", 0xFFFAAD3F)
            }
        }
        val tag = System.currentTimeMillis().toString()
        if (st <= -5) {
            if (entities.none { it.isPolice && it.policeRole == "DREADNOUGHT" }) {
                entities.add(createPoliceShip("pol_dread_$tag", "AEGIS Executioner Dreadnought", "DREADNOUGHT", shipX + 12f, 0f, shipZ - 14f))
                npcWarpInSfxCounter++
                outLogs = appendLog(outLogs, "[LOCAL] AEGIS Executioner Dreadnought: Standing -5 KILL-ON-SIGHT warrant! Warping in â€” executing immediately!", 0xFFEF4444)
            }
            return outLogs
        }
        if (st <= -2 && entities.none { it.type == EntityType.WARP_BUBBLE }) {
            entities.add(
                SpaceEntity(
                    id = "pol_bubble_$tag", name = "AEGIS Interdiction Bubble", type = EntityType.WARP_BUBBLE,
                    x = shipX, y = shipY, z = shipZ, radius = 14f
                )
            )
        }
        val existingGunners = entities.count { it.isPolice && it.policeRole == "GUNNER" }
        for (i in existingGunners until 2) {
            val gx = shipX + if (i == 0) -10f else 10f
            val gz = shipZ - 12f
            entities.add(createPoliceShip("pol_gun_${tag}_$i", "AEGIS Police Gunner ${i + 1}", "GUNNER", gx, 1f, gz))
            npcWarpInSfxCounter++
        }
        val wantInterceptors = if (st <= -4) 2 else if (st == -3 || forceImmediate) 1 else 0
        val existingInt = entities.count { it.isPolice && it.policeRole == "INTERCEPTOR" }
        for (i in existingInt until wantInterceptors) {
            val ix = shipX + if (i == 0) -7f else 7f
            val iz = shipZ - 8f
            entities.add(createPoliceShip("pol_int_${tag}_$i", "AEGIS Police Interceptor ${i + 1}", "INTERCEPTOR", ix, -0.5f, iz))
            npcWarpInSfxCounter++
        }
        if (st <= -4) {
            val existingBc = entities.count { it.isPolice && it.policeRole == "BATTLECRUISER" }
            for (i in existingBc until 2) {
                val bx = shipX + if (i == 0) -14f else 14f
                val bz = shipZ - 16f
                entities.add(createPoliceShip("pol_bc_${tag}_$i", "AEGIS Police Battlecruiser ${i + 1}", "BATTLECRUISER", bx, 2f, bz))
                npcWarpInSfxCounter++
            }
        }
        return outLogs
    }

    fun buyShipInsurance(shipId: String? = null) {
        updateAndPersist { s ->
            val id = shipId ?: s.activeShipId
            if (id !in s.ownedShipIds) return@updateAndPersist s
            val ship = GameCatalog.shipById[id] ?: return@updateAndPersist s
            if (id == "corvette_drifter") {
                return@updateAndPersist s.copy(statusToast = "Drifter Mk I is a free station ship â€” no insurance needed.")
            }
            if (id in s.insuredShipIds) {
                return@updateAndPersist s.copy(statusToast = "${ship.name} is already insured.")
            }
            val insCost = maxOf(25_000L, Math.round(ship.price * 0.18))
            if (s.credits < insCost) {
                return@updateAndPersist s.copy(statusToast = "Need ${formatCr(insCost)} for hull insurance.")
            }
            s.copy(
                credits = s.credits - insCost,
                insuredShipIds = s.insuredShipIds + id,
                statusToast = "Insured ${ship.name}!",
                logs = appendLog(s.logs, "Hull Insurance purchased for ${ship.name} (${formatCr(insCost)}).", 0xFF22C55E)
            )
        }
    }

    fun insureAllShips() {
        updateAndPersist { s ->
            var remCredits = s.credits
            val newlyInsured = mutableSetOf<String>()
            var totalCost = 0L
            for (id in s.ownedShipIds) {
                if (id == "corvette_drifter" || id in s.insuredShipIds) continue
                val ship = GameCatalog.shipById[id] ?: continue
                val cost = maxOf(25_000L, Math.round(ship.price * 0.18))
                if (remCredits >= cost) {
                    remCredits -= cost
                    newlyInsured.add(id)
                    totalCost += cost
                }
            }
            if (newlyInsured.isNotEmpty()) {
                s.copy(
                    credits = remCredits,
                    insuredShipIds = s.insuredShipIds + newlyInsured,
                    statusToast = "Insured ${newlyInsured.size} ship(s)!",
                    logs = appendLog(s.logs, "Insured ${newlyInsured.size} ship(s) for ${formatCr(totalCost)}.", 0xFF22C55E)
                )
            } else {
                s.copy(statusToast = "No uninsured ships could be insured.")
            }
        }
    }

    fun buyShip(shipId: String) {
        updateAndPersist { s ->
            val ship = GameCatalog.shipById[shipId] ?: return@updateAndPersist s
            if (shipId in s.ownedShipIds) return@updateAndPersist switchShipInternal(s, shipId)
            if (shipId != "corvette_drifter" && shipId != "barge_frostbite") {
                val reqLvl = s.skillLevels[ship.requiredPilotingSkill] ?: 0
                if (reqLvl < 1) {
                    val skName = ship.requiredPilotingSkill.displayName
                    return@updateAndPersist s.copy(
                        statusToast = "Requires $skName (Level 1+). Train in SKILLS menu first!",
                        logs = appendLog(s.logs, "Cannot buy ${ship.name}: Requires $skName (Level 1+).", 0xFFEF4444)
                    )
                }
            }
            if (s.credits < ship.price) {
                return@updateAndPersist s.copy(logs = appendLog(s.logs, "Insufficient credits for ${ship.name} (need ${formatCr(ship.price)}).", 0xFFEF4444))
            }
            var remCredits = s.credits - ship.price
            var isInsured = false
            val insCost = maxOf(25_000L, Math.round(ship.price * 0.18))
            if (s.autoInsureShips && shipId != "corvette_drifter" && shipId !in s.insuredShipIds) {
                if (remCredits >= insCost) {
                    remCredits -= insCost
                    isInsured = true
                }
            }
            val nextInsured = if (isInsured) s.insuredShipIds + shipId else s.insuredShipIds
            val logMsg = if (isInsured) "Purchased and auto-insured ${ship.name} (Hull Coverage: ${formatCr(insCost)})!" else "Purchased ${ship.name} for ${formatCr(ship.price)}!"
            val next = s.copy(
                credits = remCredits,
                ownedShipIds = s.ownedShipIds + shipId,
                insuredShipIds = nextInsured,
                shipFittings = s.shipFittings + (shipId to ship.defaultModules),
                logs = appendLog(s.logs, logMsg, 0xFF22C55E)
            )
            switchShipInternal(next, shipId)
        }
    }

    fun manufactureShip(shipId: String) {
        updateAndPersist { s ->
            val ship = GameCatalog.shipById[shipId] ?: return@updateAndPersist s
            if (ship.mineralBuildCost.isEmpty() || shipId in s.ownedShipIds) return@updateAndPersist s
            val canBuild = ship.mineralBuildCost.all { (min, req) -> (s.hangarMinerals[min] ?: 0) >= req }
            if (!canBuild) {
                return@updateAndPersist s.copy(logs = appendLog(s.logs, "Not enough refined minerals in Hangar to manufacture ${ship.name}.", 0xFFEF4444))
            }
            val nextMin = s.hangarMinerals.toMutableMap()
            ship.mineralBuildCost.forEach { (min, req) ->
                val rem = (nextMin[min] ?: 0) - req
                if (rem <= 0) nextMin.remove(min) else nextMin[min] = rem
            }
            var remCredits = s.credits
            var isInsured = false
            val insCost = maxOf(25_000L, Math.round(ship.price * 0.18))
            if (s.autoInsureShips && shipId != "corvette_drifter" && shipId !in s.insuredShipIds) {
                if (remCredits >= insCost) {
                    remCredits -= insCost
                    isInsured = true
                }
            }
            val nextInsured = if (isInsured) s.insuredShipIds + shipId else s.insuredShipIds
            val logMsg = if (isInsured) "Manufactured and auto-insured ${ship.name}!" else "Manufactured ${ship.name} from your mined minerals!"
            val next = s.copy(
                credits = remCredits,
                hangarMinerals = nextMin,
                ownedShipIds = s.ownedShipIds + shipId,
                insuredShipIds = nextInsured,
                shipFittings = s.shipFittings + (shipId to ship.defaultModules),
                logs = appendLog(s.logs, logMsg, 0xFF22C55E)
            )
            switchShipInternal(next, shipId)
        }
    }

    fun switchShip(shipId: String) {
        updateAndPersist { s -> switchShipInternal(s, shipId) }
    }

    private fun switchShipInternal(s: GameState, shipId: String): GameState {
        if (shipId !in s.ownedShipIds) return s
        val ship = GameCatalog.shipById[shipId] ?: return s
        if (s.leasedShips.containsKey(shipId)) {
            return s.copy(
                statusToast = "${ship.name} is currently leased out. Recall it in Dock Trade > Leasing first.",
                logs = appendLog(s.logs, "Cannot board ${ship.name}: ship is currently on an active lease.", 0xFFFAAD3F)
            )
        }
        val activeHaul = s.activeFreighterHaul
        if (ship.shipClass == ShipClass.HAULER && activeHaul != null) {
            val remSec = maxOf(1L, (activeHaul.endsAtMs - System.currentTimeMillis()) / 1000L)
            return s.copy(
                statusToast = "${ship.name} is hauling cargo (${formatDuration(remSec)} left).",
                logs = appendLog(s.logs, "Cannot board ${ship.name}: freighter is currently in transit.", 0xFFFAAD3F)
            )
        }
        if (shipId != "corvette_drifter" && shipId != "barge_frostbite") {
            val lvl = s.skillLevels[ship.requiredPilotingSkill] ?: 0
            if (lvl < 1) {
                val skName = ship.requiredPilotingSkill.displayName
                return s.copy(
                    statusToast = "Requires $skName (Level 1+).",
                    logs = appendLog(s.logs, "Boarding ${ship.name} failed: Requires $skName (Level 1+). Train in SKILLS menu first!", 0xFFEF4444)
                )
            }
        }
        val fitting = s.shipFittings[shipId] ?: ship.defaultModules
        val shieldBonus = 1f + ((s.skillLevels[SkillType.SHIELD_OPS] ?: 1) - 1) * 0.08f
        val armorBonus = 1f + ((s.skillLevels[SkillType.ARMOR_OPS] ?: 1) - 1) * 0.08f
        val capBonus = 1f + ((s.skillLevels[SkillType.CAPACITOR] ?: 1) - 1) * 0.08f
        return s.copy(
            activeShipId = shipId,
            modules = buildInitialModules(fitting),
            dronesDeployed = ship.droneBandwidth > 0,
            maxShield = ship.maxShield * shieldBonus,
            shield = ship.maxShield * shieldBonus,
            maxArmor = ship.maxArmor * armorBonus,
            armor = ship.maxArmor * armorBonus,
            maxHull = ship.maxHull,
            hull = ship.maxHull,
            maxCapacitor = ship.maxCap * capBonus,
            capacitor = ship.maxCap * capBonus,
            logs = appendLog(s.logs, "Boarded ${ship.name} (${ship.shipClass.label}).", 0xFF38BDF8)
        )
    }

    fun buyAndFitModule(moduleId: String, targetSlotIndex: Int = -1) {
        updateAndPersist { s ->
            val mod = GameCatalog.moduleById[moduleId] ?: return@updateAndPersist s
            val ship = s.activeShip
            if (mod.requiresBarge && ship.shipClass != ShipClass.MINING_BARGE && ship.shipClass != ShipClass.EXHUMER) {
                return@updateAndPersist s.copy(
                    statusToast = "${mod.name} requires a Mining Barge or Exhumer!",
                    logs = appendLog(s.logs, "${mod.name} requires a Mining Barge or Exhumer!", 0xFFEF4444)
                )
            }
            if (s.credits < mod.price) {
                return@updateAndPersist s.copy(
                    statusToast = "Need ${formatCr(mod.price)} to buy ${mod.name}.",
                    logs = appendLog(s.logs, "Need ${formatCr(mod.price)} to buy ${mod.name}.", 0xFFEF4444)
                )
            }
            val currentFit = (s.shipFittings[ship.id] ?: ship.defaultModules).toMutableList()
            val ownedMods = s.ownedModuleIds.toMutableList()
            val slotCount = when (mod.slot) {
                ModuleSlotType.HIGH -> ship.highSlots
                ModuleSlotType.MID -> ship.midSlots
                ModuleSlotType.LOW -> ship.lowSlots
            }
            val existingSameSlotIndices = currentFit.mapIndexedNotNull { idx, id ->
                if (GameCatalog.moduleById[id]?.slot == mod.slot) idx else null
            }
            if (targetSlotIndex in currentFit.indices && GameCatalog.moduleById[currentFit[targetSlotIndex]]?.slot == mod.slot) {
                ownedMods.add(currentFit[targetSlotIndex])
                currentFit[targetSlotIndex] = moduleId
            } else if (existingSameSlotIndices.size < slotCount) {
                currentFit.add(moduleId)
            } else if (existingSameSlotIndices.isNotEmpty()) {
                val replaceIdx = existingSameSlotIndices.last()
                ownedMods.add(currentFit[replaceIdx])
                currentFit[replaceIdx] = moduleId
            }
            s.copy(
                credits = s.credits - mod.price,
                ownedModuleIds = ownedMods,
                shipFittings = s.shipFittings + (ship.id to currentFit),
                modules = currentFit.mapIndexed { idx, id -> FittedModuleState(idx, id) },
                statusToast = "Fitted ${mod.name}",
                logs = appendLog(s.logs, "Fitted ${mod.name} to ${ship.name} (-${formatCr(mod.price)}).", 0xFF22C55E)
            )
        }
    }

    fun buyModuleToVault(moduleId: String) {
        updateAndPersist { s ->
            val mod = GameCatalog.moduleById[moduleId] ?: return@updateAndPersist s
            if (s.credits < mod.price) {
                return@updateAndPersist s.copy(statusToast = "Need ${formatCr(mod.price)}.")
            }
            s.copy(
                credits = s.credits - mod.price,
                ownedModuleIds = s.ownedModuleIds + moduleId,
                statusToast = "Stored ${mod.name} in Module Vault"
            )
        }
    }

    fun fitModuleFromVault(moduleId: String, targetSlotIndex: Int = -1) {
        updateAndPersist { s ->
            val mod = GameCatalog.moduleById[moduleId] ?: return@updateAndPersist s
            val ship = s.activeShip
            if (mod.requiresBarge && ship.shipClass != ShipClass.MINING_BARGE && ship.shipClass != ShipClass.EXHUMER) {
                return@updateAndPersist s.copy(statusToast = "${mod.name} requires a Mining Barge or Exhumer!")
            }
            val ownedMods = s.ownedModuleIds.toMutableList()
            val vaultIdx = ownedMods.indexOf(moduleId)
            if (vaultIdx < 0) return@updateAndPersist s.copy(statusToast = "No ${mod.name} in Vault.")
            ownedMods.removeAt(vaultIdx)

            val currentFit = (s.shipFittings[ship.id] ?: ship.defaultModules).toMutableList()
            val slotCount = when (mod.slot) {
                ModuleSlotType.HIGH -> ship.highSlots
                ModuleSlotType.MID -> ship.midSlots
                ModuleSlotType.LOW -> ship.lowSlots
            }
            val existingSameSlotIndices = currentFit.mapIndexedNotNull { idx, id ->
                if (GameCatalog.moduleById[id]?.slot == mod.slot) idx else null
            }
            if (targetSlotIndex in currentFit.indices && GameCatalog.moduleById[currentFit[targetSlotIndex]]?.slot == mod.slot) {
                ownedMods.add(currentFit[targetSlotIndex])
                currentFit[targetSlotIndex] = moduleId
            } else if (existingSameSlotIndices.size < slotCount) {
                currentFit.add(moduleId)
            } else if (existingSameSlotIndices.isNotEmpty()) {
                val replaceIdx = existingSameSlotIndices.last()
                ownedMods.add(currentFit[replaceIdx])
                currentFit[replaceIdx] = moduleId
            }
            s.copy(
                ownedModuleIds = ownedMods,
                shipFittings = s.shipFittings + (ship.id to currentFit),
                modules = currentFit.mapIndexed { idx, id -> FittedModuleState(idx, id) },
                statusToast = "Fitted ${mod.name} from Vault"
            )
        }
    }

    fun unfitModule(slotIndex: Int) {
        updateAndPersist { s ->
            val ship = s.activeShip
            val currentFit = (s.shipFittings[ship.id] ?: ship.defaultModules).toMutableList()
            if (slotIndex !in currentFit.indices) return@updateAndPersist s
            val removedId = currentFit.removeAt(slotIndex)
            val name = GameCatalog.moduleById[removedId]?.name ?: removedId
            s.copy(
                ownedModuleIds = s.ownedModuleIds + removedId,
                shipFittings = s.shipFittings + (ship.id to currentFit),
                modules = currentFit.mapIndexed { idx, id -> FittedModuleState(idx, id) },
                statusToast = "Moved $name to Module Vault"
            )
        }
    }

    fun sellVaultModule(moduleId: String) {
        updateAndPersist { s ->
            val mod = GameCatalog.moduleById[moduleId] ?: return@updateAndPersist s
            val ownedMods = s.ownedModuleIds.toMutableList()
            val idx = ownedMods.indexOf(moduleId)
            if (idx < 0) return@updateAndPersist s
            ownedMods.removeAt(idx)
            val payout = maxOf(1_000L, (mod.price * 0.70).toLong())
            s.copy(
                credits = s.credits + payout,
                ownedModuleIds = ownedMods,
                statusToast = "Sold ${mod.name} for ${formatCr(payout)}",
                logs = appendLog(s.logs, "Sold stored module ${mod.name} from Vault (+${formatCr(payout)}).", 0xFF22C55E)
            )
        }
    }

    fun getOtherStationsAssetValue(s: GameState = _state.value): Long {
        return s.stationHangars.entries
            .filter { it.key != s.currentSystemId }
            .sumOf { it.value.estimateValue() }
    }

    fun getCourierRateForHops(hops: Int): Double {
        if (hops <= 0) return 0.0
        return minOf(0.25, 0.04 + 0.02 * hops)
    }

    fun calculateTransferFee(assetValue: Long, hops: Int): Long {
        if (assetValue <= 0L || hops <= 0) return 0L
        val rate = getCourierRateForHops(hops)
        val minFee = 500L * hops
        return maxOf(minFee, kotlin.math.ceil(assetValue * rate).toLong())
    }

    fun getFreighterHaulDurationMs(totalHops: Int): Long {
        val effectiveHops = maxOf(1, totalHops)
        return effectiveHops * 15_000L
    }

    fun ownsFreighter(s: GameState): Boolean =
        s.ownedShipIds.any { id -> GameCatalog.shipById[id]?.shipClass == ShipClass.HAULER }

    fun getFreighterDispatchBlockReason(s: GameState): String? {
        val haulerId = s.ownedShipIds.firstOrNull { id -> GameCatalog.shipById[id]?.shipClass == ShipClass.HAULER }
            ?: return "Buy a Titan Freighter in the Shipyard for free automated hauling."
        val haul = s.activeFreighterHaul
        if (haul != null) {
            val remSec = maxOf(1L, (haul.endsAtMs - System.currentTimeMillis()) / 1000L)
            return "Freighter in transit (${formatDuration(remSec)} remaining)."
        }
        if (s.activeShipId == haulerId) {
            return "Switch to another ship before dispatching your Freighter remotely."
        }
        if (s.leasedShips.containsKey(haulerId)) {
            return "Titan Freighter is currently leased out."
        }
        return null
    }

    private fun completeFreighterHaulInternal(s: GameState): GameState {
        val job = s.activeFreighterHaul ?: return s
        val hangars = s.stationHangars.toMutableMap()
        hangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)
        val dst = hangars[job.toSystemId] ?: StationHangarStorage()
        val dOres = dst.ores.toMutableMap().apply { job.cargo.ores.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
        val dMins = dst.minerals.toMutableMap().apply { job.cargo.minerals.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
        val dMoons = dst.moonOres.toMutableMap().apply { job.cargo.moonOres.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
        val dLoot = dst.loot.toMutableMap().apply { job.cargo.loot.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
        hangars[job.toSystemId] = StationHangarStorage(dOres, dMins, dMoons, dLoot)

        val activeHangar = hangars[s.currentSystemId] ?: StationHangarStorage()
        val units = job.cargo.totalUnits()
        val toName = GalaxyMap.systemById[job.toSystemId]?.let { it.stationName ?: it.name } ?: job.toSystemId
        return s.copy(
            hangarOres = activeHangar.ores,
            hangarMinerals = activeHangar.minerals,
            hangarMoonOres = activeHangar.moonOres,
            hangarLoot = activeHangar.loot,
            stationHangars = hangars,
            activeFreighterHaul = null,
            statusToast = "Titan Freighter delivered $units units to $toName!",
            logs = appendLog(s.logs, "Titan Freighter completed free haul of $units units to $toName.", 0xFF22C55E)
        )
    }

    fun getStationMarketMultiplier(s: GameState, systemId: String): Double {
        val baseMult = GalaxyMap.systemById[systemId]?.marketPriceMultiplier ?: 1.0
        val sovBonus = if (s.conqueredSystems[systemId]?.hasOutpost == true) 0.10 else 0.0
        return baseMult + sovBonus
    }

    fun estimateStationItemSellValue(s: GameState, systemId: String, category: StationItemCategory, ordinal: Int, qty: Int): Long {
        if (qty <= 0) return 0L
        val basePrice = when (category) {
            StationItemCategory.ORE -> OreType.entries.getOrNull(ordinal)?.basePrice ?: 0L
            StationItemCategory.MINERAL -> MineralType.entries.getOrNull(ordinal)?.basePrice ?: 0L
            StationItemCategory.MOON_ORE -> MoonOreType.entries.getOrNull(ordinal)?.basePrice ?: 0L
            StationItemCategory.LOOT -> LootItemType.entries.getOrNull(ordinal)?.basePrice ?: 0L
        }
        return calculateSellPayout(basePrice, qty, getStationMarketMultiplier(s, systemId))
    }

    fun sellStationItem(systemId: String, category: StationItemCategory, ordinal: Int, quantity: Int) {
        updateAndPersist { s ->
            if (quantity <= 0) return@updateAndPersist s
            val hangars = s.stationHangars.toMutableMap()
            hangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)
            val h = hangars[systemId] ?: return@updateAndPersist s

            val available = when (category) {
                StationItemCategory.ORE -> h.ores[OreType.entries[ordinal]] ?: 0
                StationItemCategory.MINERAL -> h.minerals[MineralType.entries[ordinal]] ?: 0
                StationItemCategory.MOON_ORE -> h.moonOres[MoonOreType.entries[ordinal]] ?: 0
                StationItemCategory.LOOT -> h.loot[LootItemType.entries[ordinal]] ?: 0
            }
            val qty = minOf(quantity, available)
            if (qty <= 0) return@updateAndPersist s

            val payout = estimateStationItemSellValue(s, systemId, category, ordinal, qty)
            val itemName = when (category) {
                StationItemCategory.ORE -> OreType.entries[ordinal].displayName
                StationItemCategory.MINERAL -> MineralType.entries[ordinal].displayName
                StationItemCategory.MOON_ORE -> MoonOreType.entries[ordinal].displayName
                StationItemCategory.LOOT -> LootItemType.entries[ordinal].displayName
            }

            val updatedH = when (category) {
                StationItemCategory.ORE -> {
                    val m = h.ores.toMutableMap()
                    val k = OreType.entries[ordinal]
                    if (available - qty <= 0) m.remove(k) else m[k] = available - qty
                    h.copy(ores = m)
                }
                StationItemCategory.MINERAL -> {
                    val m = h.minerals.toMutableMap()
                    val k = MineralType.entries[ordinal]
                    if (available - qty <= 0) m.remove(k) else m[k] = available - qty
                    h.copy(minerals = m)
                }
                StationItemCategory.MOON_ORE -> {
                    val m = h.moonOres.toMutableMap()
                    val k = MoonOreType.entries[ordinal]
                    if (available - qty <= 0) m.remove(k) else m[k] = available - qty
                    h.copy(moonOres = m)
                }
                StationItemCategory.LOOT -> {
                    val m = h.loot.toMutableMap()
                    val k = LootItemType.entries[ordinal]
                    if (available - qty <= 0) m.remove(k) else m[k] = available - qty
                    h.copy(loot = m)
                }
            }
            hangars[systemId] = updatedH
            val activeH = hangars[s.currentSystemId] ?: StationHangarStorage()
            val stName = GalaxyMap.systemById[systemId]?.let { it.stationName ?: it.name } ?: systemId
            s.copy(
                credits = s.credits + payout,
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                hangarOres = activeH.ores,
                hangarMinerals = activeH.minerals,
                hangarMoonOres = activeH.moonOres,
                hangarLoot = activeH.loot,
                stationHangars = hangars,
                statusToast = "Sold ${qty}x $itemName at $stName (+${formatCr(payout)})",
                logs = appendLog(s.logs, "Sold ${qty}x $itemName at $stName for ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun sellSelectedStationItems(items: Collection<StationItemKey>) {
        updateAndPersist { s ->
            val list = items.distinct()
            if (list.isEmpty()) return@updateAndPersist s
            val hangars = s.stationHangars.toMutableMap()
            hangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)

            var totalPayout = 0L
            var totalUnits = 0
            for (k in list) {
                val h = hangars[k.systemId] ?: continue
                val qty = when (k.category) {
                    StationItemCategory.ORE -> h.ores[OreType.entries[k.enumOrdinal]] ?: 0
                    StationItemCategory.MINERAL -> h.minerals[MineralType.entries[k.enumOrdinal]] ?: 0
                    StationItemCategory.MOON_ORE -> h.moonOres[MoonOreType.entries[k.enumOrdinal]] ?: 0
                    StationItemCategory.LOOT -> h.loot[LootItemType.entries[k.enumOrdinal]] ?: 0
                }
                if (qty <= 0) continue
                totalPayout += estimateStationItemSellValue(s, k.systemId, k.category, k.enumOrdinal, qty)
                totalUnits += qty
                hangars[k.systemId] = when (k.category) {
                    StationItemCategory.ORE -> h.copy(ores = h.ores - OreType.entries[k.enumOrdinal])
                    StationItemCategory.MINERAL -> h.copy(minerals = h.minerals - MineralType.entries[k.enumOrdinal])
                    StationItemCategory.MOON_ORE -> h.copy(moonOres = h.moonOres - MoonOreType.entries[k.enumOrdinal])
                    StationItemCategory.LOOT -> h.copy(loot = h.loot - LootItemType.entries[k.enumOrdinal])
                }
            }
            if (totalUnits <= 0) return@updateAndPersist s.copy(statusToast = "No selected items available to sell.")
            val activeH = hangars[s.currentSystemId] ?: StationHangarStorage()
            s.copy(
                credits = s.credits + totalPayout,
                wealth = s.wealth.copy(
                    lifetimeMiningCr = s.wealth.lifetimeMiningCr + totalPayout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + totalPayout
                ),
                hangarOres = activeH.ores,
                hangarMinerals = activeH.minerals,
                hangarMoonOres = activeH.moonOres,
                hangarLoot = activeH.loot,
                stationHangars = hangars,
                statusToast = "Sold $totalUnits selected units (+${formatCr(totalPayout)})",
                logs = appendLog(s.logs, "Sold $totalUnits selected units across Starports for ${formatCr(totalPayout)}.", 0xFF22C55E)
            )
        }
    }

    fun transferSelectedItems(items: Collection<StationItemKey>, toSystemId: String, useFreighter: Boolean) {
        updateAndPersist { s ->
            val destSys = GalaxyMap.systemById[toSystemId] ?: return@updateAndPersist s
            val list = items.distinct().filter { it.systemId != toSystemId }
            if (list.isEmpty()) return@updateAndPersist s.copy(statusToast = "Select items from another station to move.")

            val hangars = s.stationHangars.toMutableMap()
            hangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)

            val byOrigin = list.groupBy { it.systemId }
            var totalFee = 0L
            var totalHops = 0
            var totalUnits = 0
            for ((originId, grp) in byOrigin) {
                val h = hangars[originId] ?: continue
                var grpVal = 0L
                var grpUnits = 0
                for (k in grp) {
                    val qty = when (k.category) {
                        StationItemCategory.ORE -> h.ores[OreType.entries[k.enumOrdinal]] ?: 0
                        StationItemCategory.MINERAL -> h.minerals[MineralType.entries[k.enumOrdinal]] ?: 0
                        StationItemCategory.MOON_ORE -> h.moonOres[MoonOreType.entries[k.enumOrdinal]] ?: 0
                        StationItemCategory.LOOT -> h.loot[LootItemType.entries[k.enumOrdinal]] ?: 0
                    }
                    if (qty <= 0) continue
                    grpUnits += qty
                    grpVal += when (k.category) {
                        StationItemCategory.ORE -> OreType.entries[k.enumOrdinal].basePrice * qty
                        StationItemCategory.MINERAL -> MineralType.entries[k.enumOrdinal].basePrice * qty
                        StationItemCategory.MOON_ORE -> MoonOreType.entries[k.enumOrdinal].basePrice * qty
                        StationItemCategory.LOOT -> LootItemType.entries[k.enumOrdinal].basePrice * qty
                    }
                }
                if (grpUnits <= 0) continue
                val hops = GalaxyMap.getJumpDistance(originId, toSystemId)
                totalHops += hops
                totalFee += calculateTransferFee(grpVal, hops)
                totalUnits += grpUnits
            }
            if (totalUnits <= 0) return@updateAndPersist s.copy(statusToast = "No selected items available to move.")

            if (useFreighter) {
                val blockReason = getFreighterDispatchBlockReason(s)
                if (blockReason != null) return@updateAndPersist s.copy(statusToast = blockReason)
                val cOres = mutableMapOf<OreType, Int>()
                val cMins = mutableMapOf<MineralType, Int>()
                val cMoons = mutableMapOf<MoonOreType, Int>()
                val cLoot = mutableMapOf<LootItemType, Int>()
                for (k in list) {
                    val h = hangars[k.systemId] ?: continue
                    when (k.category) {
                        StationItemCategory.ORE -> {
                            val t = OreType.entries[k.enumOrdinal]
                            val q = h.ores[t] ?: 0
                            if (q > 0) {
                                cOres[t] = (cOres[t] ?: 0) + q
                                hangars[k.systemId] = h.copy(ores = h.ores - t)
                            }
                        }
                        StationItemCategory.MINERAL -> {
                            val t = MineralType.entries[k.enumOrdinal]
                            val q = h.minerals[t] ?: 0
                            if (q > 0) {
                                cMins[t] = (cMins[t] ?: 0) + q
                                hangars[k.systemId] = h.copy(minerals = h.minerals - t)
                            }
                        }
                        StationItemCategory.MOON_ORE -> {
                            val t = MoonOreType.entries[k.enumOrdinal]
                            val q = h.moonOres[t] ?: 0
                            if (q > 0) {
                                cMoons[t] = (cMoons[t] ?: 0) + q
                                hangars[k.systemId] = h.copy(moonOres = h.moonOres - t)
                            }
                        }
                        StationItemCategory.LOOT -> {
                            val t = LootItemType.entries[k.enumOrdinal]
                            val q = h.loot[t] ?: 0
                            if (q > 0) {
                                cLoot[t] = (cLoot[t] ?: 0) + q
                                hangars[k.systemId] = h.copy(loot = h.loot - t)
                            }
                        }
                    }
                }
                val now = System.currentTimeMillis()
                val durMs = getFreighterHaulDurationMs(totalHops)
                val fromLabel = if (byOrigin.size == 1) {
                    val fid = byOrigin.keys.first()
                    GalaxyMap.systemById[fid]?.let { it.stationName ?: it.name } ?: fid
                } else "${byOrigin.size} Starports"
                val job = FreighterHaulJob(
                    fromSystemId = if (byOrigin.size == 1) byOrigin.keys.first() else "MULTI",
                    fromLabel = fromLabel,
                    toSystemId = toSystemId,
                    hops = totalHops,
                    startedAtMs = now,
                    endsAtMs = now + durMs,
                    cargo = StationHangarStorage(cOres, cMins, cMoons, cLoot)
                )
                val activeH = hangars[s.currentSystemId] ?: StationHangarStorage()
                val toName = destSys.stationName ?: destSys.name
                return@updateAndPersist s.copy(
                    hangarOres = activeH.ores,
                    hangarMinerals = activeH.minerals,
                    hangarMoonOres = activeH.moonOres,
                    hangarLoot = activeH.loot,
                    stationHangars = hangars,
                    activeFreighterHaul = job,
                    statusToast = "Titan Freighter dispatched (FREE • ${formatDuration(durMs / 1000L)}) -> $toName",
                    logs = appendLog(s.logs, "Titan Freighter dispatched with $totalUnits units from $fromLabel to $toName (${totalHops}j, FREE).", 0xFF38BDF8)
                )
            }

            if (s.credits < totalFee) return@updateAndPersist s.copy(statusToast = "Courier fee is ${formatCr(totalFee)} ($totalHops jumps).")

            val dst = hangars[toSystemId] ?: StationHangarStorage()
            val dOres = dst.ores.toMutableMap()
            val dMins = dst.minerals.toMutableMap()
            val dMoons = dst.moonOres.toMutableMap()
            val dLoot = dst.loot.toMutableMap()
            for (k in list) {
                val h = hangars[k.systemId] ?: continue
                when (k.category) {
                    StationItemCategory.ORE -> {
                        val t = OreType.entries[k.enumOrdinal]
                        val q = h.ores[t] ?: 0
                        if (q > 0) {
                            dOres[t] = (dOres[t] ?: 0) + q
                            hangars[k.systemId] = h.copy(ores = h.ores - t)
                        }
                    }
                    StationItemCategory.MINERAL -> {
                        val t = MineralType.entries[k.enumOrdinal]
                        val q = h.minerals[t] ?: 0
                        if (q > 0) {
                            dMins[t] = (dMins[t] ?: 0) + q
                            hangars[k.systemId] = h.copy(minerals = h.minerals - t)
                        }
                    }
                    StationItemCategory.MOON_ORE -> {
                        val t = MoonOreType.entries[k.enumOrdinal]
                        val q = h.moonOres[t] ?: 0
                        if (q > 0) {
                            dMoons[t] = (dMoons[t] ?: 0) + q
                            hangars[k.systemId] = h.copy(moonOres = h.moonOres - t)
                        }
                    }
                    StationItemCategory.LOOT -> {
                        val t = LootItemType.entries[k.enumOrdinal]
                        val q = h.loot[t] ?: 0
                        if (q > 0) {
                            dLoot[t] = (dLoot[t] ?: 0) + q
                            hangars[k.systemId] = h.copy(loot = h.loot - t)
                        }
                    }
                }
            }
            hangars[toSystemId] = StationHangarStorage(dOres, dMins, dMoons, dLoot)
            val activeH = hangars[s.currentSystemId] ?: StationHangarStorage()
            val toName = destSys.stationName ?: destSys.name
            s.copy(
                credits = s.credits - totalFee,
                hangarOres = activeH.ores,
                hangarMinerals = activeH.minerals,
                hangarMoonOres = activeH.moonOres,
                hangarLoot = activeH.loot,
                stationHangars = hangars,
                statusToast = "Moved $totalUnits units -> $toName (-${formatCr(totalFee)})",
                logs = appendLog(s.logs, "Courier transferred $totalUnits units to $toName for ${formatCr(totalFee)}.", 0xFF22C55E)
            )
        }
    }

    fun getConsolidateAllFee(s: GameState = _state.value): Long {
        var totalFee = 0L
        for ((sysId, h) in s.stationHangars) {
            if (sysId == s.currentSystemId || h.isEmpty()) continue
            val hops = GalaxyMap.getJumpDistance(sysId, s.currentSystemId)
            totalFee += calculateTransferFee(h.estimateValue(), hops)
        }
        return totalFee
    }

    fun transferStationAssets(fromSystemId: String, toSystemId: String) {
        updateAndPersist { s ->
            if (fromSystemId == toSystemId) return@updateAndPersist s
            val hangars = s.stationHangars.toMutableMap()
            hangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)
            val src = hangars[fromSystemId] ?: return@updateAndPersist s.copy(statusToast = "No assets at that Starport.")
            if (src.isEmpty()) return@updateAndPersist s.copy(statusToast = "No assets at that Starport.")

            val value = src.estimateValue()
            val hops = GalaxyMap.getJumpDistance(fromSystemId, toSystemId)
            val fee = calculateTransferFee(value, hops)
            if (s.credits < fee) return@updateAndPersist s.copy(statusToast = "Courier fee is ${formatCr(fee)} ($hops jumps).")

            val dst = hangars[toSystemId] ?: StationHangarStorage()
            val dOres = dst.ores.toMutableMap().apply { src.ores.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
            val dMins = dst.minerals.toMutableMap().apply { src.minerals.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
            val dMoons = dst.moonOres.toMutableMap().apply { src.moonOres.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
            val dLoot = dst.loot.toMutableMap().apply { src.loot.forEach { (k, v) -> this[k] = (this[k] ?: 0) + v } }
            hangars[toSystemId] = StationHangarStorage(dOres, dMins, dMoons, dLoot)
            hangars[fromSystemId] = StationHangarStorage()

            val activeHangar = hangars[s.currentSystemId] ?: StationHangarStorage()
            val fromName = GalaxyMap.systemById[fromSystemId]?.stationName ?: fromSystemId
            val toName = GalaxyMap.systemById[toSystemId]?.stationName ?: toSystemId
            s.copy(
                credits = s.credits - fee,
                hangarOres = activeHangar.ores,
                hangarMinerals = activeHangar.minerals,
                hangarMoonOres = activeHangar.moonOres,
                hangarLoot = activeHangar.loot,
                stationHangars = hangars,
                statusToast = "Moved assets: $fromName -> $toName (-${formatCr(fee)})",
                logs = appendLog(s.logs, "Courier moved assets from $fromName to $toName (${hops}j, -${formatCr(fee)}).", 0xFF22C55E)
            )
        }
    }

    fun transferAllAssetsToCurrentStation() {
        updateAndPersist { s ->
            if (s.flightMode != FlightMode.DOCKED) return@updateAndPersist s.copy(statusToast = "Dock at a Starport to receive courier transfer.")
            val fee = getConsolidateAllFee(s)
            val hasRemote = s.stationHangars.any { (k, v) -> k != s.currentSystemId && !v.isEmpty() }
            if (!hasRemote) return@updateAndPersist s.copy(statusToast = "No assets stored in other Starports.")
            if (s.credits < fee) return@updateAndPersist s.copy(statusToast = "Courier fee is ${formatCr(fee)}.")

            val ores = s.hangarOres.toMutableMap()
            val mins = s.hangarMinerals.toMutableMap()
            val moons = s.hangarMoonOres.toMutableMap()
            val loot = s.hangarLoot.toMutableMap()
            val updatedHangars = s.stationHangars.toMutableMap()
            var movedCount = 0
            for ((sysId, h) in s.stationHangars) {
                if (sysId == s.currentSystemId || h.isEmpty()) continue
                movedCount++
                h.ores.forEach { (k, v) -> ores[k] = (ores[k] ?: 0) + v }
                h.minerals.forEach { (k, v) -> mins[k] = (mins[k] ?: 0) + v }
                h.moonOres.forEach { (k, v) -> moons[k] = (moons[k] ?: 0) + v }
                h.loot.forEach { (k, v) -> loot[k] = (loot[k] ?: 0) + v }
                updatedHangars[sysId] = StationHangarStorage()
            }
            updatedHangars[s.currentSystemId] = StationHangarStorage(ores, mins, moons, loot)
            s.copy(
                credits = s.credits - fee,
                hangarOres = ores,
                hangarMinerals = mins,
                hangarMoonOres = moons,
                hangarLoot = loot,
                stationHangars = updatedHangars,
                statusToast = "Transferred assets from $movedCount Starport(s) (-${formatCr(fee)})",
                logs = appendLog(s.logs, "Courier transferred all remote assets to ${s.currentSystem.stationName} (-${formatCr(fee)}).", 0xFF22C55E)
            )
        }
    }

    fun loadAllHangarIntoFreighter() {
        updateAndPersist { s ->
            if (s.flightMode != FlightMode.DOCKED) return@updateAndPersist s.copy(statusToast = "Must be docked to load freighter.")
            if (s.activeShip.shipClass != ShipClass.HAULER) return@updateAndPersist s.copy(statusToast = "Board the Titan Freighter to load all hangar assets!")
            val oHold = s.oreHold.toMutableMap()
            val mHold = s.moonHold.toMutableMap()
            val lHold = s.lootHold.toMutableMap()
            val minHold = s.mineralHold.toMutableMap()
            var count = 0
            s.hangarOres.forEach { (k, v) -> oHold[k] = (oHold[k] ?: 0) + v; count += v }
            s.hangarMoonOres.forEach { (k, v) -> mHold[k] = (mHold[k] ?: 0) + v; count += v }
            s.hangarLoot.forEach { (k, v) -> lHold[k] = (lHold[k] ?: 0) + v; count += v }
            s.hangarMinerals.forEach { (k, v) -> minHold[k] = (minHold[k] ?: 0) + v; count += v }
            if (count == 0) return@updateAndPersist s.copy(statusToast = "This Starport's hangar is empty.")
            val updatedHangars = s.stationHangars + (s.currentSystemId to StationHangarStorage())
            s.copy(
                oreHold = oHold,
                moonHold = mHold,
                lootHold = lHold,
                mineralHold = minHold,
                hangarOres = emptyMap(),
                hangarMoonOres = emptyMap(),
                hangarLoot = emptyMap(),
                hangarMinerals = emptyMap(),
                stationHangars = updatedHangars,
                statusToast = "Loaded $count units into Titan Freighter! Undock & activate Singularity Portal."
            )
        }
    }

    fun executeJumpPortalToSystem(targetSystemId: String) {
        updateAndPersist { s ->
            if (s.flightMode == FlightMode.DOCKED) return@updateAndPersist s.copy(jumpPortalMapMode = false, statusToast = "Undock outside the Starport to open a Singularity Jump Portal!")
            if (s.activeShip.shipClass != ShipClass.HAULER) return@updateAndPersist s.copy(jumpPortalMapMode = false, statusToast = "Only the Titan Freighter can use Singularity Jump Portals.")
            val destSys = GalaxyMap.systemById[targetSystemId] ?: return@updateAndPersist s.copy(jumpPortalMapMode = false)
            if (targetSystemId == s.currentSystemId) return@updateAndPersist s.copy(jumpPortalMapMode = false, activeOverlay = ActiveOverlay.NONE, statusToast = "Already tethered at this system's Starport.")

            val savedHangars = s.stationHangars.toMutableMap()
            savedHangars[s.currentSystemId] = StationHangarStorage(s.hangarOres, s.hangarMinerals, s.hangarMoonOres, s.hangarLoot)
            val destHangar = savedHangars[destSys.id] ?: StationHangarStorage()

            val sov = s.conqueredSystems[destSys.id]
            val sites = generateSitesForSystem(destSys, sov, s.discoveredSiteIds)
            val stationSite = sites.firstOrNull { it.type == WarpSiteType.STATION } ?: sites.first()
            val entities = generateEntitiesForSite(destSys, stationSite, sov)
            val citadel = entities.firstOrNull { it.type == EntityType.STATION }
            val spawnZ = if (citadel != null) citadel.z + 24f else 18f

            s.copy(
                currentSystemId = destSys.id,
                currentSiteId = stationSite.id,
                currentSiteName = stationSite.name,
                warpSites = sites,
                entities = entities,
                lockedEntityIds = emptyList(),
                flightMode = FlightMode.IDLE,
                activeOverlay = ActiveOverlay.NONE,
                jumpPortalMapMode = false,
                shipX = 0f,
                shipY = 0f,
                shipZ = spawnZ,
                shipSpeedMs = 0f,
                isInCitadelTether = citadel != null,
                selectedEntityId = citadel?.id,
                hangarOres = destHangar.ores,
                hangarMinerals = destHangar.minerals,
                hangarMoonOres = destHangar.moonOres,
                hangarLoot = destHangar.loot,
                stationHangars = savedHangars,
                statusToast = "SINGULARITY JUMP COMPLETE â€” Tethered outside ${destSys.stationName}!",
                logs = appendLog(s.logs, "Singularity Jump Portal collapsed outside ${destSys.stationName}. Dock to unload cargo!", 0xFFC084FC)
            )
        }
    }

    // === MOON FARMING ===

    fun deployMoonExtractor(systemId: String, moon: MoonDef) {
        updateAndPersist { s ->
            if (s.moonExtractors.containsKey(moon.id)) return@updateAndPersist s
            val moonLvl = s.skillLevels[SkillType.MOON_HARVESTING] ?: 0
            if (moonLvl < 1) {
                return@updateAndPersist s.copy(
                    statusToast = "Requires Moon Harvesting Skill (Level 1+).",
                    logs = appendLog(s.logs, "Deployment failed: Requires Moon Harvesting Skill (Level 1+). Train in SKILLS menu first!", 0xFFEF4444)
                )
            }
            if (moonLvl < 5 && s.moonExtractors.size >= moonLvl) {
                return@updateAndPersist s.copy(
                    statusToast = "Moon Extractor limit reached (${s.moonExtractors.size}/$moonLvl).",
                    logs = appendLog(s.logs, "Extractor slot limit reached (${s.moonExtractors.size}/$moonLvl). Upgrade Moon Harvesting skill.", 0xFFFAAD3F)
                )
            }
            val cost = 500_000L
            if (s.credits < cost) {
                return@updateAndPersist s.copy(logs = appendLog(s.logs, "Moon Extractor costs ${formatCr(cost)}.", 0xFFEF4444))
            }
            val ex = MoonExtractorState(
                moonId = moon.id,
                systemId = systemId,
                moonName = moon.name,
                oreType = moon.oreType,
                richness = moon.richness,
                level = 1,
                storedUnits = 10,
                maxStorageUnits = 250,
                lastTickMs = System.currentTimeMillis()
            )
            s.copy(
                credits = s.credits - cost,
                moonExtractors = s.moonExtractors + (moon.id to ex),
                scannedMoonIds = s.scannedMoonIds + moon.id,
                logs = appendLog(s.logs, "Deployed Moon Extractor on ${moon.name} (${moon.oreType.displayName})!", 0xFF22C55E)
            )
        }
    }

    fun upgradeMoonExtractor(moonId: String) {
        updateAndPersist { s ->
            val ex = s.moonExtractors[moonId] ?: return@updateAndPersist s
            if (ex.level >= 5) return@updateAndPersist s
            val cost = 750_000L * ex.level
            if (s.credits < cost) {
                return@updateAndPersist s.copy(logs = appendLog(s.logs, "Upgrade costs ${formatCr(cost)}.", 0xFFEF4444))
            }
            val upgraded = ex.copy(
                level = ex.level + 1,
                maxStorageUnits = ex.maxStorageUnits + 250
            )
            s.copy(
                credits = s.credits - cost,
                moonExtractors = s.moonExtractors + (moonId to upgraded),
                logs = appendLog(s.logs, "Upgraded ${ex.moonName} Extractor to Tier ${upgraded.level}!", 0xFFFAAD3F)
            )
        }
    }

    fun collectMoonExtractor(moonId: String) {
        updateAndPersist { s ->
            val ex = s.moonExtractors[moonId] ?: return@updateAndPersist s
            if (ex.storedUnits <= 0) return@updateAndPersist s
            val nextHangarMoons = s.hangarMoonOres.toMutableMap()
            nextHangarMoons[ex.oreType] = (nextHangarMoons[ex.oreType] ?: 0) + ex.storedUnits
            val estVal = ex.oreType.basePrice * ex.storedUnits
            s.copy(
                hangarMoonOres = nextHangarMoons,
                moonExtractors = s.moonExtractors + (moonId to ex.copy(storedUnits = 0, lastTickMs = System.currentTimeMillis())),
                logs = appendLog(s.logs, "Collected ${ex.storedUnits}x ${ex.oreType.displayName} (~${formatCr(estVal)}) to Hangar!", 0xFF22C55E)
            )
        }
    }

    fun collectAllMoonExtractors() {
        updateAndPersist { s ->
            if (s.moonExtractors.isEmpty()) {
                return@updateAndPersist s.copy(statusToast = "No active Moon Extractors.")
            }
            var totalAdded = 0
            var count = 0
            val nextHangarMoons = s.hangarMoonOres.toMutableMap()
            val updatedExtractors = s.moonExtractors.mapValues { (_, ex) ->
                if (ex.storedUnits > 0) {
                    nextHangarMoons[ex.oreType] = (nextHangarMoons[ex.oreType] ?: 0) + ex.storedUnits
                    totalAdded += ex.storedUnits
                    count++
                    ex.copy(storedUnits = 0, lastTickMs = System.currentTimeMillis())
                } else ex
            }
            if (totalAdded > 0) {
                s.copy(
                    hangarMoonOres = nextHangarMoons,
                    moonExtractors = updatedExtractors,
                    statusToast = "Collected $totalAdded moon ore(s) from $count extractor(s)!",
                    logs = appendLog(s.logs, "Collected $totalAdded moon ore(s) from $count extractor(s) to Hangar!", 0xFF22C55E)
                )
            } else {
                s.copy(statusToast = "Extractors have no stored moon ore yet.")
            }
        }
    }

    fun decommissionMoonExtractor(moonId: String) {
        updateAndPersist { s ->
            val ex = s.moonExtractors[moonId] ?: return@updateAndPersist s
            val nextHangarMoons = s.hangarMoonOres.toMutableMap()
            if (ex.storedUnits > 0) {
                nextHangarMoons[ex.oreType] = (nextHangarMoons[ex.oreType] ?: 0) + ex.storedUnits
            }
            // Refund 50% of deployment + upgrade costs as salvage credits
            val upgradeInvested = (1 until ex.level).sumOf { 750_000L * it }
            val salvageCr = (500_000L + upgradeInvested) / 2L
            val oreNote = if (ex.storedUnits > 0) ", banked ${ex.storedUnits}x ${ex.oreType.displayName}" else ""
            s.copy(
                credits = s.credits + salvageCr,
                hangarMoonOres = nextHangarMoons,
                moonExtractors = s.moonExtractors - moonId,
                logs = appendLog(
                    s.logs,
                    "Took ${ex.moonName} Extractor offline (+${formatCr(salvageCr)} salvage$oreNote). Slot freed!",
                    0xFFFAAD3F
                )
            )
        }
    }

    // === OFFLINE INDUSTRIAL MANUFACTURING (~2x ORE PROFIT) ===

    fun startManufacturingJob(recipeId: String, quantity: Int = 1) {
        val qty = quantity.coerceIn(1, 50)
        updateAndPersist { s ->
            val recipe = ManufacturingCatalog.recipeById[recipeId] ?: return@updateAndPersist s
            val activeSlots = s.manufacturingJobs.count { !it.completed }
            val maxSlots = s.maxManufacturingSlots()
            if (activeSlots >= maxSlots) {
                return@updateAndPersist s.copy(
                    logs = appendLog(s.logs, "All $maxSlots manufacturing lines busy! Train Industrial Production for more slots.", 0xFFFAAD3F)
                )
            }
            val hasMinerals = recipe.mineralCosts.all { (m, req) -> (s.hangarMinerals[m] ?: 0) >= req * qty }
            val hasMoonOres = recipe.moonOreCosts.all { (m, req) -> (s.hangarMoonOres[m] ?: 0) >= req * qty }
            if (!hasMinerals || !hasMoonOres) {
                return@updateAndPersist s.copy(
                    logs = appendLog(s.logs, "Not enough refined minerals / moon ore in Hangar for ${qty}x ${recipe.name}.", 0xFFEF4444)
                )
            }
            val nextMin = s.hangarMinerals.toMutableMap()
            recipe.mineralCosts.forEach { (m, req) ->
                val rem = (nextMin[m] ?: 0) - req * qty
                if (rem <= 0) nextMin.remove(m) else nextMin[m] = rem
            }
            val nextMoon = s.hangarMoonOres.toMutableMap()
            recipe.moonOreCosts.forEach { (m, req) ->
                val rem = (nextMoon[m] ?: 0) - req * qty
                if (rem <= 0) nextMoon.remove(m) else nextMoon[m] = rem
            }
            val now = System.currentTimeMillis()
            val durationSec = (recipe.baseDurationSeconds * qty * s.manufacturingTimeMultiplier()).toLong().coerceAtLeast(15L)
            val job = ManufacturingJob(
                id = "mfg_${now}_${UUID.randomUUID().toString().take(5)}",
                recipeId = recipe.id,
                quantity = qty,
                startedAtMs = now,
                endsAtMs = now + durationSec * 1000L,
                completed = false
            )
            s.copy(
                hangarMinerals = nextMin,
                hangarMoonOres = nextMoon,
                manufacturingJobs = s.manufacturingJobs + job,
                logs = appendLog(
                    s.logs,
                    "Started manufacturing ${qty}x ${recipe.name} (${formatDuration(durationSec)}, runs offline!).",
                    0xFF38BDF8
                )
            )
        }
    }

    fun collectManufacturingJob(jobId: String) {
        updateAndPersist { s ->
            val job = s.manufacturingJobs.firstOrNull { it.id == jobId && it.completed } ?: return@updateAndPersist s
            val recipe = ManufacturingCatalog.recipeById[job.recipeId] ?: return@updateAndPersist s
            val modDef = recipe.outputModuleId?.let { GameCatalog.moduleById[it] }
            if (modDef != null) {
                val qty = job.quantity.coerceAtLeast(1)
                val ownedMods = s.ownedModuleIds.toMutableList()
                repeat(qty) { ownedMods.add(modDef.id) }
                val value = modDef.price * qty
                val msg = "Delivered ${qty}x ${modDef.name} to Module Vault!"
                return@updateAndPersist s.copy(
                    ownedModuleIds = ownedMods,
                    manufacturingJobs = s.manufacturingJobs.filterNot { it.id == jobId },
                    wealth = s.wealth.copy(lifetimeIndustryCr = s.wealth.lifetimeIndustryCr + value),
                    statusToast = msg,
                    logs = appendLog(s.logs, msg, 0xFF22C55E)
                )
            }
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val marketMult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val payout = (recipe.baseSellPrice * job.quantity * marketMult * s.manufacturingValueMultiplier()).toLong()
            s.copy(
                credits = s.credits + payout,
                manufacturingJobs = s.manufacturingJobs.filterNot { it.id == jobId },
                wealth = s.wealth.copy(
                    lifetimeIndustryCr = s.wealth.lifetimeIndustryCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                logs = appendLog(s.logs, "Delivered & sold ${job.quantity}x ${recipe.name} for +${formatCr(payout)}!", 0xFF22C55E)
            )
        }
    }

    fun collectAllCompletedManufacturingJobs() {
        updateAndPersist { s ->
            val ready = s.manufacturingJobs.filter { it.completed }
            if (ready.isEmpty()) return@updateAndPersist s
            val sovMarketBonus = if (s.conqueredSystems[s.currentSystemId]?.hasOutpost == true) 0.10 else 0.0
            val marketMult = s.currentSystem.marketPriceMultiplier + sovMarketBonus
            val skillMult = s.manufacturingValueMultiplier()
            val ownedMods = s.ownedModuleIds.toMutableList()
            var modulesDelivered = 0
            var totalPayout = 0L
            var industryValue = 0L
            for (job in ready) {
                val recipe = ManufacturingCatalog.recipeById[job.recipeId] ?: continue
                val outModId = recipe.outputModuleId
                val modDef = outModId?.let { GameCatalog.moduleById[it] }
                if (modDef != null) {
                    val qty = job.quantity.coerceAtLeast(1)
                    repeat(qty) { ownedMods.add(modDef.id) }
                    modulesDelivered += qty
                    industryValue += modDef.price * qty
                } else {
                    val cr = (recipe.baseSellPrice * job.quantity * marketMult * skillMult).toLong()
                    totalPayout += cr
                    industryValue += cr
                }
            }
            val msg = when {
                modulesDelivered > 0 && totalPayout > 0L -> "Delivered $modulesDelivered module(s) to Vault + ${formatCr(totalPayout)}!"
                modulesDelivered > 0 -> "Delivered $modulesDelivered crafted module(s) to your Module Vault!"
                else -> "Delivered ${ready.size} completed manufacturing jobs for +${formatCr(totalPayout)}!"
            }
            s.copy(
                credits = s.credits + totalPayout,
                ownedModuleIds = ownedMods,
                manufacturingJobs = s.manufacturingJobs.filterNot { it.completed },
                wealth = s.wealth.copy(
                    lifetimeIndustryCr = s.wealth.lifetimeIndustryCr + industryValue,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + totalPayout
                ),
                statusToast = msg,
                logs = appendLog(s.logs, msg, 0xFF22C55E)
            )
        }
    }

    fun sellAllVaultModules(moduleId: String) {
        updateAndPersist { s ->
            val mod = GameCatalog.moduleById[moduleId] ?: return@updateAndPersist s
            val count = s.ownedModuleIds.count { it == moduleId }
            if (count <= 0) return@updateAndPersist s
            val unitPayout = (mod.price * 0.70).toLong().coerceAtLeast(1_000L)
            val total = unitPayout * count
            s.copy(
                credits = s.credits + total,
                ownedModuleIds = s.ownedModuleIds.filterNot { it == moduleId },
                wealth = s.wealth.copy(sessionEarnedCr = s.wealth.sessionEarnedCr + total),
                statusToast = "Sold ${count}x ${mod.name} for ${formatCr(total)}"
            )
        }
    }

    // === CONQUEST UPGRADES ===

    fun upgradeConqueredSystem(systemId: String, upgradeType: String) {
        updateAndPersist { s ->
            val cs = s.conqueredSystems[systemId] ?: return@updateAndPersist s
            val (cost, nextCs, label) = when (upgradeType) {
                "outpost" -> {
                    if (cs.hasOutpost) return@updateAndPersist s
                    Triple(12_000_000L, cs.copy(hasOutpost = true), "Sovereign Outpost Station")
                }
                "ore" -> {
                    if (cs.oreUpgradeLevel >= 3) return@updateAndPersist s
                    Triple(4_000_000L * (cs.oreUpgradeLevel + 1), cs.copy(oreUpgradeLevel = cs.oreUpgradeLevel + 1), "Ore Richness Array Lv ${cs.oreUpgradeLevel + 1}")
                }
                "anomaly" -> {
                    if (cs.anomalyUpgradeLevel >= 3) return@updateAndPersist s
                    Triple(4_500_000L * (cs.anomalyUpgradeLevel + 1), cs.copy(anomalyUpgradeLevel = cs.anomalyUpgradeLevel + 1), "Anomaly Hub Lv ${cs.anomalyUpgradeLevel + 1}")
                }
                "defense" -> {
                    if (cs.defenseLevel >= 3) return@updateAndPersist s
                    Triple(3_500_000L * (cs.defenseLevel + 1), cs.copy(defenseLevel = cs.defenseLevel + 1), "Defense Grid Lv ${cs.defenseLevel + 1}")
                }
                else -> return@updateAndPersist s
            }
            if (s.credits < cost) {
                return@updateAndPersist s.copy(logs = appendLog(s.logs, "Need ${formatCr(cost)} to build $label.", 0xFFEF4444))
            }
            val nextConq = s.conqueredSystems + (systemId to nextCs)
            val sites = if (s.currentSystemId == systemId) generateSitesForSystem(s.currentSystem, nextCs, s.discoveredSiteIds) else s.warpSites
            s.copy(
                credits = s.credits - cost,
                conqueredSystems = nextConq,
                warpSites = sites,
                logs = appendLog(s.logs, "Built $label in ${GalaxyMap.systemById[systemId]?.name}!", 0xFFF38020)
            )
        }
    }

    // === AGENT CONTRACTS ===

    private fun rollContractTier(s: GameState, salt: Int): Int {
        var maxTier = when {
            s.agentStanding >= 4.0f || s.completedContractsCount >= 8 -> 3
            s.agentStanding >= 1.2f || s.completedContractsCount >= 3 -> 2
            else -> 1
        }
        if (s.currentSystem.security <= 0.15) maxTier = maxOf(maxTier, 2)
        val roll = kotlin.math.abs((s.completedContractsCount * 31 + s.contracts.size * 17 + salt + (System.currentTimeMillis() / 1000L).toInt())) % 100
        return when {
            maxTier >= 3 && roll < 35 -> 3
            maxTier >= 2 && roll < 70 -> 2
            else -> 1
        }
    }

    private fun pickContractBonusMineral(tier: Int, sec: Double): Pair<MineralType, Int> {
        if (tier >= 3 || sec <= 0.1) return MineralType.XENONITE to (if (tier >= 3) 45 else 25)
        if (tier == 2 || sec <= 0.45) return MineralType.AETHERIUM to (if (tier == 2) 80 else 45)
        return MineralType.CRYOLITE to 140
    }

    fun ensureContractsPopulated(s: GameState): GameState {
        if (s.contracts.size >= 6) return s
        val list = s.contracts.toMutableList()
        val secMult = maxOf(1.0, 2.3 - s.currentSystem.security) * s.currentSystem.marketPriceMultiplier
        val standMult = 1.0 + minOf(3.0, s.agentStanding * 0.20)
        val shipScale = kotlin.math.sqrt(maxOf(1.0, s.activeShip.price / 150_000.0)).coerceIn(1.0, 12.0)
        val baseMult = secMult * standMult * shipScale

        if (list.none { it.type == ContractType.MINING_QUOTA }) {
            val tier = rollContractTier(s, 11)
            val tierMult = if (tier == 3) 2.4 else if (tier == 2) 1.55 else 1.0
            val targetM3 = (140 * tier * maxOf(1.0, s.oreHoldCapacityM3() / 380.0)).toInt().coerceIn(140, 40_000)
            val (min, qty) = pickContractBonusMineral(tier, s.currentSystem.security)
            list += AgentContract(
                id = "cnt_mine_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Elite Strip-Mining Charter" else if (tier == 2) "Priority Ore Extraction" else "Ore Extraction Quota",
                description = "Mine %,d m3 of asteroid ore in any belt.".format(targetM3),
                type = ContractType.MINING_QUOTA,
                tier = tier,
                targetAmount = targetM3,
                rewardCr = (85_000 * baseMult * tierMult * kotlin.math.sqrt(targetM3 / 140.0)).toLong(),
                bonusMineral = min,
                bonusMineralQty = qty * tier,
                skillBoostSeconds = if (tier == 3) 90 else if (tier == 2) 45 else 20,
                standingGain = 0.25f * tier
            )
        }
        if (list.none { it.type == ContractType.BOUNTY_HUNT }) {
            val tier = rollContractTier(s, 23)
            val tierMult = if (tier == 3) 2.5 else if (tier == 2) 1.6 else 1.0
            val baseKills = if (s.currentSystem.security >= 0.5) 3 else if (s.currentSystem.security >= 0.1) 5 else 7
            val kills = baseKills + (tier - 1) * 2
            val (min, qty) = pickContractBonusMineral(tier, s.currentSystem.security)
            list += AgentContract(
                id = "cnt_hunt_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Black-Ops Pirate Purge" else if (tier == 2) "Syndicate Bounty Sweep" else "Pirate Patrol Clearance",
                description = "Destroy $kills hostile pirate ships in belts or anomalies.",
                type = ContractType.BOUNTY_HUNT,
                tier = tier,
                targetAmount = kills,
                rewardCr = (95_000 * kills * baseMult * tierMult).toLong(),
                bonusMineral = min,
                bonusMineralQty = (qty * tier * 1.2).toInt(),
                skillBoostSeconds = if (tier == 3) 105 else if (tier == 2) 50 else 25,
                standingGain = 0.35f * tier
            )
        }
        if (list.none { it.type == ContractType.RELIC_RECOVERY }) {
            val tier = rollContractTier(s, 37)
            val tierMult = if (tier == 3) 2.6 else if (tier == 2) 1.65 else 1.0
            val caches = if (tier == 3) 4 else if (tier == 2) 3 else 2
            list += AgentContract(
                id = "cnt_relic_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Precursor Vault Expedition" else if (tier == 2) "Priority Relic Recovery" else "Deep Space Relic Sweep",
                description = "Scan a system, warp to an Ancient Relic Vault, and crack $caches caches.",
                type = ContractType.RELIC_RECOVERY,
                tier = tier,
                targetAmount = caches,
                rewardCr = (220_000 * baseMult * tierMult).toLong(),
                bonusMineral = MineralType.ASTRALITE,
                bonusMineralQty = 35 * tier,
                skillBoostSeconds = if (tier == 3) 120 else if (tier == 2) 60 else 30,
                standingGain = 0.40f * tier
            )
        }
        if (list.none { it.type == ContractType.REFINING_ORDER }) {
            val tier = rollContractTier(s, 51)
            val tierMult = if (tier == 3) 2.3 else if (tier == 2) 1.5 else 1.0
            val targetUnits = (350 * tier * maxOf(1.0, s.oreHoldCapacityM3() / 500.0)).toInt().coerceIn(350, 30_000)
            val (min, qty) = pickContractBonusMineral(tier, s.currentSystem.security)
            list += AgentContract(
                id = "cnt_ref_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Foundry Bulk Reprocessing" else if (tier == 2) "Priority Refining Contract" else "Industrial Refining Order",
                description = "Refine %,d units of raw ore at any Starport Refinery.".format(targetUnits),
                type = ContractType.REFINING_ORDER,
                tier = tier,
                targetAmount = targetUnits,
                rewardCr = (90_000 * baseMult * tierMult).toLong(),
                bonusMineral = min,
                bonusMineralQty = qty * tier,
                skillBoostSeconds = if (tier == 3) 75 else if (tier == 2) 40 else 20,
                standingGain = 0.25f * tier
            )
        }
        if (list.none { it.type == ContractType.MARKET_DELIVERY }) {
            val tier = rollContractTier(s, 67)
            val tierMult = if (tier == 3) 2.4 else if (tier == 2) 1.55 else 1.0
            val targetKCr = (75 * tier * shipScale).toInt().coerceIn(75, 25_000)
            val (min, qty) = pickContractBonusMineral(tier, s.currentSystem.security)
            list += AgentContract(
                id = "cnt_mkt_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Syndicate Trade Manifesto" else if (tier == 2) "Regional Market Delivery" else "Commodity Trade Run",
                description = "Sell %,dk Cr of ore, minerals, or loot at Starport markets.".format(targetKCr),
                type = ContractType.MARKET_DELIVERY,
                tier = tier,
                targetAmount = targetKCr,
                rewardCr = (110_000 * baseMult * tierMult).toLong(),
                bonusMineral = min,
                bonusMineralQty = qty * tier,
                skillBoostSeconds = if (tier == 3) 80 else if (tier == 2) 45 else 20,
                standingGain = 0.30f * tier
            )
        }
        if (list.none { it.type == ContractType.SYSTEM_SURVEY }) {
            val tier = rollContractTier(s, 83)
            val tierMult = if (tier == 3) 2.2 else if (tier == 2) 1.5 else 1.0
            val scans = if (tier == 3) 5 else if (tier == 2) 3 else 2
            list += AgentContract(
                id = "cnt_scn_${System.nanoTime().toString(16).takeLast(6)}",
                title = if (tier == 3) "Deep-Space Cartography Sweep" else if (tier == 2) "Sector Recon Survey" else "Frontier System Survey",
                description = "Trigger $scans deep-space system scans while undocked.",
                type = ContractType.SYSTEM_SURVEY,
                tier = tier,
                targetAmount = scans,
                rewardCr = (75_000 * baseMult * tierMult).toLong(),
                bonusMineral = MineralType.NEBULITE,
                bonusMineralQty = 60 * tier,
                skillBoostSeconds = if (tier == 3) 60 else if (tier == 2) 35 else 15,
                standingGain = 0.20f * tier
            )
        }
        return s.copy(contracts = list)
    }

    private fun advanceContracts(s: GameState, type: ContractType, amount: Int): GameState {
        if (amount <= 0 || s.contracts.isEmpty()) return s
        var anyCompleted: AgentContract? = null
        val updated = s.contracts.map { c ->
            if (!c.accepted || c.type != type || c.completed) c
            else {
                val nextAmt = minOf(c.targetAmount, c.currentAmount + amount)
                val nextC = c.copy(currentAmount = nextAmt)
                if (nextC.completed) anyCompleted = nextC
                nextC
            }
        }
        val completed = anyCompleted
        return if (completed != null) {
            s.copy(
                contracts = updated,
                statusToast = "Contract complete: ${completed.title} â€” Claim in CONTRACTS!",
                logs = appendLog(s.logs, "Contract complete: ${completed.title}! Open CONTRACTS in the sidebar to claim.", 0xFF22C55E)
            )
        } else {
            s.copy(contracts = updated)
        }
    }

    fun acceptContract(contractId: String) {
        updateAndPersist { raw ->
            val s = ensureContractsPopulated(raw)
            val c = s.contracts.firstOrNull { it.id == contractId && !it.accepted } ?: return@updateAndPersist s
            val updated = s.contracts.map { if (it.id == contractId) it.copy(accepted = true) else it }
            s.copy(
                contracts = updated,
                statusToast = "Contract accepted: ${c.title}",
                logs = appendLog(s.logs, "Accepted Tier ${c.tier} Contract: ${c.title} (${formatCr(c.rewardCr)} + bonuses).", 0xFF38BDF8)
            )
        }
    }

    fun acceptAllContracts() {
        updateAndPersist { raw ->
            val s = ensureContractsPopulated(raw)
            val openCount = s.contracts.count { !it.accepted }
            if (openCount == 0) {
                return@updateAndPersist s.copy(statusToast = "All open contracts are already accepted.")
            }
            val updated = s.contracts.map { if (!it.accepted) it.copy(accepted = true) else it }
            s.copy(
                contracts = updated,
                statusToast = "Accepted $openCount contract${if (openCount == 1) "" else "s"}!",
                logs = appendLog(s.logs, "Accepted all $openCount open contracts.", 0xFF38BDF8)
            )
        }
    }

    fun abandonContract(contractId: String) {
        updateAndPersist { s ->
            val c = s.contracts.firstOrNull { it.id == contractId && it.accepted && !it.completed } ?: return@updateAndPersist s
            ensureContractsPopulated(
                s.copy(
                    contracts = s.contracts.filterNot { it.id == contractId },
                    contractStreak = 0,
                    statusToast = "Contract abandoned: ${c.title}",
                    logs = appendLog(s.logs, "Abandoned contract: ${c.title} (contract streak reset).", 0xFFEF4444)
                )
            )
        }
    }

    fun refreshContractBoard() {
        updateAndPersist { s ->
            val kept = s.contracts.filter { it.accepted }
            ensureContractsPopulated(
                s.copy(
                    contracts = kept,
                    statusToast = "Contract board refreshed!",
                    logs = appendLog(s.logs, "Refreshed open agent contracts on the board.", 0xFF38BDF8)
                )
            )
        }
    }

    fun claimContractReward(contractId: String) {
        updateAndPersist { s ->
            val c = s.contracts.firstOrNull { it.id == contractId && it.accepted && it.completed } ?: return@updateAndPersist s
            val streakMult = s.contractStreakMultiplier
            val reward = (c.rewardCr * s.incomeMultiplier * streakMult).toLong()
            val nextMinerals = s.hangarMinerals.toMutableMap()
            var bonusNote = ""
            if (c.bonusMineral != null && c.bonusMineralQty > 0) {
                nextMinerals[c.bonusMineral] = (nextMinerals[c.bonusMineral] ?: 0) + c.bonusMineralQty
                bonusNote += " +${c.bonusMineralQty} ${c.bonusMineral.displayName}"
            }
            val nextTrainings = if (c.skillBoostSeconds > 0 && s.activeTrainings.isNotEmpty()) {
                bonusNote += " -${c.skillBoostSeconds}s skill time"
                s.activeTrainings.map { it.copy(endsAtMs = maxOf(System.currentTimeMillis(), it.endsAtMs - c.skillBoostSeconds * 1000L)) }
            } else s.activeTrainings

            ensureContractsPopulated(
                s.copy(
                    credits = s.credits + reward,
                    hangarMinerals = nextMinerals,
                    activeTrainings = nextTrainings,
                    agentStanding = s.agentStanding + c.standingGain,
                    completedContractsCount = s.completedContractsCount + 1,
                    contractStreak = s.contractStreak + 1,
                    contracts = s.contracts.filterNot { it.id == contractId },
                    wealth = s.wealth.copy(sessionEarnedCr = s.wealth.sessionEarnedCr + reward),
                    statusToast = "Contract claimed: +${formatCr(reward)}!$bonusNote",
                    logs = appendLog(
                        s.logs,
                        "Contract paid: +${formatCr(reward)} (Streak x${"%.1f".format(streakMult)})$bonusNote (+${"%.2f".format(c.standingGain)} Standing).",
                        0xFF22C55E
                    )
                )
            )
        }
    }

    // === SKILLS & SETTINGS ===

    fun checkDailyLoginBonus() {
        updateAction { s ->
            val today = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).apply {
                timeZone = java.util.TimeZone.getTimeZone("UTC")
            }.format(java.util.Date())
            if (s.lastLoginBonusDate == today || s.pendingLoginBonus != null) return@updateAction s
            val yesterday = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).apply {
                timeZone = java.util.TimeZone.getTimeZone("UTC")
            }.format(java.util.Date(System.currentTimeMillis() - 86_400_000L))
            val nextDay = if (s.lastLoginBonusDate == yesterday) s.loginStreakDays + 1 else 1
            val creditsReward = if (nextDay == 1) 5_000_000L else (nextDay - 1) * 1_000_000L
            val cycleDay = ((nextDay - 1) % 7) + 1
            val offer = when (cycleDay) {
                1 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.FERRITE to 8_000, MineralType.PYROCLITE to 2_000),
                    lootReward = mapOf(LootItemType.SALVAGE_ALLOY to 2),
                    summary = if (nextDay == 1)
                        "FIRST LOGIN WELCOME BONUS: +5.00M Cr & fully insured starter ships! Log in tomorrow for +1.00M Cr â€” growing +1.00M Cr every consecutive day!"
                    else
                        "Day $nextDay Supply Drop: +${formatCr(creditsReward)} & core minerals (grows +1.00M Cr every consecutive day!)."
                )
                2 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.FERRITE to 15_000, MineralType.PYROCLITE to 4_000),
                    lootReward = mapOf(LootItemType.OPTICAL_CIRCUIT to 2),
                    summary = "Day $nextDay Supply Drop: +${formatCr(creditsReward)} & Optical Circuits."
                )
                3 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.FERRITE to 25_000, MineralType.CORUNDUM to 3_000),
                    lootReward = mapOf(LootItemType.ANCIENT_CORE to 1),
                    summary = "Day $nextDay Reserve Drop: +${formatCr(creditsReward)} & Ancient Relic Core."
                )
                4 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.FERRITE to 40_000, MineralType.CRYOLITE to 1_200),
                    lootReward = mapOf(LootItemType.ANCIENT_CORE to 2),
                    summary = "Day $nextDay Heavy Cache: +${formatCr(creditsReward)} & Cryolite stockpile."
                )
                5 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.NEBULITE to 500),
                    lootReward = mapOf(LootItemType.FACTION_DATACORE to 1),
                    summary = "Day $nextDay Vanguard Crate: +${formatCr(creditsReward)} & Faction Datacore."
                )
                6 -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.AETHERIUM to 250),
                    lootReward = mapOf(LootItemType.COVERT_CHIP to 1),
                    summary = "Day $nextDay Apex Crate: +${formatCr(creditsReward)} & Covert Nexus Chip."
                )
                else -> LoginBonusOffer(
                    dayStreak = nextDay, creditsReward = creditsReward,
                    mineralsReward = mapOf(MineralType.ASTRALITE to 150),
                    lootReward = mapOf(LootItemType.XENO_CORE to 1),
                    grantsFreeInsurance = true,
                    summary = "Day $nextDay Grand Supply Drop: +${formatCr(creditsReward)}, XenoCore & FREE Hull Insurance!"
                )
            }
            s.copy(pendingLoginBonus = offer)
        }
    }

    fun claimDailyLoginBonus() {
        updateAndPersist { s ->
            val offer = s.pendingLoginBonus ?: return@updateAndPersist s
            val nextMin = s.hangarMinerals.toMutableMap()
            offer.mineralsReward.forEach { (k, v) -> nextMin[k] = (nextMin[k] ?: 0) + v }
            val nextLoot = s.hangarLoot.toMutableMap()
            offer.lootReward.forEach { (k, v) -> nextLoot[k] = (nextLoot[k] ?: 0) + v }
            val nextInsured = if (offer.grantsFreeInsurance && s.activeShipId != "corvette_drifter")
                s.insuredShipIds + s.activeShipId else s.insuredShipIds
            val today = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).apply {
                timeZone = java.util.TimeZone.getTimeZone("UTC")
            }.format(java.util.Date())
            val yesterday = java.text.SimpleDateFormat("yyyy-MM-dd", java.util.Locale.US).apply {
                timeZone = java.util.TimeZone.getTimeZone("UTC")
            }.format(java.util.Date(System.currentTimeMillis() - 86_400_000L))
            val newStreak = if (s.lastLoginBonusDate == yesterday) s.loginStreakDays + 1 else offer.dayStreak
            s.copy(
                credits = s.credits + offer.creditsReward,
                hangarMinerals = nextMin,
                hangarLoot = nextLoot,
                insuredShipIds = nextInsured,
                loginStreakDays = newStreak,
                lastLoginBonusDate = today,
                pendingLoginBonus = null,
                wealth = s.wealth.copy(sessionEarnedCr = s.wealth.sessionEarnedCr + offer.creditsReward),
                statusToast = "Claimed Day ${offer.dayStreak} Login Bonus (+${formatCr(offer.creditsReward)})!",
                logs = appendLog(s.logs, "DAILY SUPPLY CLAIMED (Day ${offer.dayStreak}): +${formatCr(offer.creditsReward)} deposited to Hangar!", 0xFF22C55E)
            )
        }
    }

    private fun applyReturningPlayerRewards(s: GameState): Pair<GameState, Boolean> {
        val grants = ReturningPlayerRewards.detectUnclaimedRewards(s.claimedVeteranRewardIds)
        if (grants.isEmpty()) return s to false

        val nextClaimed = s.claimedVeteranRewardIds.toMutableSet()
        val nextModules = s.ownedModuleIds.toMutableList()
        var nextCredits = s.credits
        var nextSessionCr = s.wealth.sessionEarnedCr
        var nextLogs = s.logs

        val names = s.pendingVeteranReward?.sourceGameNames?.toMutableList() ?: mutableListOf()
        val grantedMods = s.pendingVeteranReward?.moduleIds?.toMutableList() ?: mutableListOf()
        val notes = s.pendingVeteranReward?.notes?.toMutableList() ?: mutableListOf()
        var bonusCr = s.pendingVeteranReward?.totalCreditsReward ?: 0L
        var any = false

        for (g in grants) {
            if (!nextClaimed.add(g.sourceGameId)) continue
            any = true
            if (g.sourceGameName !in names) names.add(g.sourceGameName)
            if (g.creditsReward > 0L) {
                nextCredits += g.creditsReward
                nextSessionCr += g.creditsReward
                bonusCr += g.creditsReward
            }
            val addedNames = mutableListOf<String>()
            for (modId in g.moduleIds) {
                val def = GameCatalog.moduleById[modId] ?: continue
                nextModules.add(modId)
                grantedMods.add(modId)
                addedNames.add(def.name)
            }
            notes.add("${g.sourceGameName}: ${g.note}")
            val rewardText = buildList {
                if (addedNames.isNotEmpty()) add(addedNames.joinToString(", "))
                if (g.creditsReward > 0L) add("+${formatCr(g.creditsReward)}")
            }.joinToString(" + ")
            nextLogs = appendLog(nextLogs, "THANK YOU for playing ${g.sourceGameName}! Returning player gift: $rewardText.", 0xFFFAAD3F)
        }

        if (!any) return s to false
        return s.copy(
            credits = nextCredits,
            ownedModuleIds = nextModules,
            claimedVeteranRewardIds = nextClaimed,
            wealth = s.wealth.copy(sessionEarnedCr = nextSessionCr),
            pendingVeteranReward = ReturningPlayerRewardNotice(
                sourceGameNames = names,
                totalCreditsReward = bonusCr,
                moduleIds = grantedMods,
                notes = notes
            ),
            logs = nextLogs
        ) to true
    }

    fun dismissVeteranReward() {
        _liveState.updateAndGet { it.copy(pendingVeteranReward = null) }
        _state.value = _liveState.value
    }

    fun setAutoTrainSkills(enabled: Boolean) {
        updateAndPersist { s ->
            s.copy(
                settings = s.settings.copy(autoTrainSkills = enabled),
                statusToast = if (enabled) "Auto-Train Skill Plan: ON" else "Auto-Train Skill Plan: OFF"
            )
        }
    }

    fun setSkillReserveCredits(reserve: Long) {
        updateAndPersist { s ->
            s.copy(settings = s.settings.copy(skillReserveCredits = reserve.coerceIn(0L, 9_000_000_000L)))
        }
    }

    fun startSkillTraining(skill: SkillType) {
        updateAndPersist { s ->
            val currentLvl = s.skillLevels[skill] ?: 0
            if (currentLvl >= 5) return@updateAndPersist s
            if (s.activeTrainings.any { it.skill == skill }) return@updateAndPersist s
            val maxSlots = s.maxConcurrentSkillTrainings()
            if (s.activeTrainings.size >= maxSlots) {
                return@updateAndPersist s.copy(
                    logs = appendLog(
                        s.logs,
                        "All $maxSlots skill training slots in use! Train Neural Multitasking for up to 5 concurrent slots.",
                        0xFFFAAD3F
                    )
                )
            }
            val targetLvl = currentLvl + 1
            val cost = skill.trainingCost(targetLvl)
            if (s.credits < cost) {
                return@updateAndPersist s.copy(
                    statusToast = "Need ${formatCr(cost)} to train ${skill.displayName} Lv.$targetLvl."
                )
            }
            val durationSec = skill.trainingDurationSec(currentLvl)
            val endsAt = System.currentTimeMillis() + durationSec * 1000L
            s.copy(
                credits = s.credits - cost,
                activeTrainings = s.activeTrainings + SkillTrainingState(skill, targetLvl, endsAt),
                logs = appendLog(
                    s.logs,
                    "Training ${skill.displayName} Lv $targetLvl (${formatDuration(durationSec)}) [${s.activeTrainings.size + 1}/$maxSlots slots].",
                    0xFF38BDF8
                )
            )
        }
    }

    fun cancelSkillTraining(skill: SkillType) {
        updateAndPersist { s ->
            if (s.activeTrainings.none { it.skill == skill }) return@updateAndPersist s
            s.copy(
                activeTrainings = s.activeTrainings.filterNot { it.skill == skill },
                logs = appendLog(s.logs, "Paused training for ${skill.displayName} â€” slot freed.", 0xFFFAAD3F)
            )
        }
    }

    fun setGameplayMode(mode: GameplayMode) {
        updateAndPersist { it.copy(gameplayMode = mode) }
    }

    fun setOverlay(overlay: ActiveOverlay) {
        updateAction { s ->
            val base = if (overlay == ActiveOverlay.CONTRACTS) ensureContractsPopulated(s) else s
            base.copy(activeOverlay = overlay)
        }
    }

    fun updateSettings(transform: (GameSettings) -> GameSettings) {
        updateAction { s ->
            val next = s.copy(settings = transform(s.settings))
            saveManager.save(next)
            next
        }
    }

    // === PROCEDURAL SITE & ENTITY GENERATION ===

    private fun generateSitesForSystem(
        sys: StarSystemDef,
        sov: ConqueredSystemState?,
        discoveredSiteIds: Set<String> = emptySet()
    ): List<WarpSite> {
        val list = mutableListOf<WarpSite>()
        val stName = sys.stationName ?: "${sys.name} Starport"
        list.add(WarpSite("station_${sys.id}", stName, WarpSiteType.STATION, "Safe Tether â€¢ Dock, Market, Refine, Shipyard", 2.2f))
        val oreNames = sys.availableOres().takeLast(3).joinToString(" / ") { it.displayName }
        for (i in 1..sys.beltCount) {
            list.add(
                WarpSite(
                    id = "belt_${sys.id}_$i",
                    name = "Asteroid Belt $i",
                    type = WarpSiteType.ASTEROID_BELT,
                    subtitle = oreNames,
                    distanceAu = 2.4f + i * 1.7f
                )
            )
        }
        list.add(
            WarpSite(
                id = "ice_${sys.id}_1",
                name = "${sys.name} Glacial Ice Field",
                type = WarpSiteType.ICE_FIELD,
                subtitle = "Subzero Ice Monoliths â€¢ Cold Arctic Space Fog",
                distanceAu = 16.8f
            )
        )
        val anomTiers = when (sys.securityBand) {
            SecurityBand.HIGH_SEC -> listOf("Pirate Hideout [Small]" to 1, "Pirate Refuge [Medium]" to 2)
            SecurityBand.LOW_SEC -> listOf(
                "Cartel Rally Point [Medium]" to 3,
                "Syndicate Den [Large]" to 4,
                "Pirate Commander Stronghold [Elite]" to 4
            )
            SecurityBand.NULL_SEC -> listOf("Null Raider Haven [Large]" to 5, "Dreadnought Sanctum [Elite]" to 6)
        }
        anomTiers.forEachIndexed { idx, (label, tier) ->
            val boostedTier = tier + (sov?.anomalyUpgradeLevel ?: 0)
            list.add(
                WarpSite(
                    id = "anom_${sys.id}_$idx",
                    name = label,
                    type = WarpSiteType.COMBAT_ANOMALY,
                    subtitle = "Combat Ratting â€¢ Tier $boostedTier",
                    distanceAu = 5.5f + idx * 3.1f,
                    difficultyTier = boostedTier
                )
            )
        }
        sys.moons.forEachIndexed { idx, moon ->
            list.add(
                WarpSite(
                    id = "moon_${moon.id}",
                    name = moon.name,
                    type = WarpSiteType.MOON,
                    subtitle = "Moon Mining â€¢ ${moon.oreType.displayName}",
                    distanceAu = 8.0f + idx * 2.5f,
                    moonId = moon.id
                )
            )
        }
        // 5 Hidden Deep-Space Sites (only revealed by scanning with an Explorer ship; stay on HUD permanently once scanned)
        val hiddenNames = listOf(
            "Ancient Relic Vault",
            "Derelict Freighter Cache",
            "Encrypted Sleeper Archive",
            "Collapsed Vault Beacon",
            "Hidden Syndicate Dead-Drop"
        )
        hiddenNames.forEachIndexed { idx, siteName ->
            val tier = idx + 1
            val siteId = "stash_${sys.id}_$tier"
            list.add(
                WarpSite(
                    id = siteId,
                    name = siteName,
                    type = WarpSiteType.STASH_SITE,
                    subtitle = "Hidden Signal â€¢ Tier $tier Multi-Million Vault",
                    distanceAu = 18.0f + tier * 2.1f,
                    difficultyTier = tier,
                    discovered = siteId in discoveredSiteIds
                )
            )
        }
        if (sys.isConquerable) {
            val isLowSec = sys.security > 0.0
            list.add(
                WarpSite(
                    id = "sov_${sys.id}",
                    name = if (sov != null) "Sovereignty Beacon [OWNED]" else "Sovereignty Conquest Beacon",
                    type = WarpSiteType.SOV_CONQUEST,
                    subtitle = if (sov != null) {
                        if (isLowSec) "Your Border-Sec Territory" else "Your Void-Sec Territory"
                    } else {
                        if (isLowSec) "Border-Sec Warfare â€¢ Clear & capture" else "Void-Sec Sov â€¢ Clear & capture"
                    },
                    distanceAu = 9.2f,
                    difficultyTier = when {
                        sys.security <= -0.65 -> 6
                        sys.security <= 0.0 -> 5
                        else -> 4
                    }
                )
            )
        }
        sys.connections.forEachIndexed { idx, destId ->
            val dest = GalaxyMap.systemById[destId] ?: return@forEachIndexed
            list.add(
                WarpSite(
                    id = "gate_${sys.id}_$destId",
                    name = "Jump Gate -> ${dest.name}",
                    type = WarpSiteType.STARGATE,
                    subtitle = "${dest.region} (${formatSec(dest.security)})",
                    distanceAu = 18.0f + idx * 3.5f,
                    targetSystemId = destId
                )
            )
        }
        return list
    }

    private fun generateEntitiesForSite(
        sys: StarSystemDef,
        site: WarpSite,
        sov: ConqueredSystemState?,
        isGateArrival: Boolean = false
    ): List<SpaceEntity> {
        val list = mutableListOf<SpaceEntity>()
        val rng = if (isGateArrival) Random(System.nanoTime()) else Random(site.id.hashCode() + (System.currentTimeMillis() / 60_000L).toInt())

        when (site.type) {
            WarpSiteType.STATION -> {
                list.add(
                    SpaceEntity(
                        id = "ent_${site.id}",
                        name = site.name,
                        type = EntityType.STATION,
                        x = 0f, y = 0.5f, z = -12f, radius = 4.2f
                    )
                )
                list.add(
                    SpaceEntity(
                        id = "citadel_sentry_l_${sys.id}",
                        name = "${sys.name} Starport Defense Turret I",
                        type = EntityType.SENTRY_TURRET,
                        x = -8.5f, y = 1.0f, z = -9.5f, radius = 0.85f
                    )
                )
                list.add(
                    SpaceEntity(
                        id = "citadel_sentry_r_${sys.id}",
                        name = "${sys.name} Starport Defense Turret II",
                        type = EntityType.SENTRY_TURRET,
                        x = 8.5f, y = -0.8f, z = -9.5f, radius = 0.85f
                    )
                )
                spawnInitialCitadelTraffic(list, 4.2f)
            }
            WarpSiteType.ASTEROID_BELT -> {
                val ores = sys.availableOres().filter { !it.isIce }.ifEmpty { listOf(OreType.VELDITE) }
                val rockCount = 14 + (sov?.oreUpgradeLevel ?: 0) * 2
                val sizeBoost = 1.0 + (sov?.oreUpgradeLevel ?: 0) * 0.35
                for (i in 0 until rockCount) {
                    val angle = (i.toFloat() / rockCount) * (PI * 1.4f).toFloat() - 2.2f
                    val dist = 7.5f + rng.nextFloat() * 11f
                    val ore = ores[rng.nextInt(ores.size)]
                    val baseVolumeM3 = 16_000.0 + rng.nextDouble() * 8_000.0
                    val totalVolumeM3 = baseVolumeM3 * sizeBoost
                    val units = (totalVolumeM3 / ore.volumeM3).toInt().coerceAtLeast(100)
                    list.add(
                        SpaceEntity(
                            id = "rock_${site.id}_$i",
                            name = "${ore.displayName} Asteroid",
                            type = EntityType.ASTEROID,
                            x = cos(angle) * dist,
                            y = (rng.nextFloat() - 0.5f) * 3.5f,
                            z = sin(angle) * dist - 4f,
                            radius = 1.2f + rng.nextFloat() * 1.2f,
                            oreType = ore,
                            remainingUnits = units,
                            maxUnits = units,
                            seed = rng.nextFloat() * 100f
                        )
                    )
                }
                // Massive decorative orbitable rock centerpiece in every Ore Anomaly
                list.add(
                    SpaceEntity(
                        id = "anom_rock_${site.id}",
                        name = "Colossal Drift Megalith",
                        type = EntityType.LANDMARK,
                        x = 0f, y = -2.0f, z = -22f, radius = 7.5f
                    )
                )
                // Belt pirates across all security bands (Core-Sec: 1 raider, Border-Sec: 1, Void-Sec: 2)
                val beltRats = if (sys.security <= 0.0) 2 else 1
                val tier = if (sys.security <= -0.5) 4 else if (sys.security <= 0.0) 3 else if (sys.security <= 0.4) 2 else 1
                for (r in 0 until beltRats) {
                    val sx = if (beltRats == 1) 14f else -9f + r * 12f
                    val sz = if (sys.security >= 0.5) -15f else -12f
                    list.add(createPirateRat("belt_rat_${site.id}_$r", tier, sx, sz, rng))
                }
                addOuterRimNpcMiners(list, rng, site.id)
            }
            WarpSiteType.ICE_FIELD -> {
                val iceType = when {
                    sys.security > 0.4 -> OreType.ICE_GLACIER
                    sys.security > 0.0 -> OreType.ICE_CLEARICING
                    sys.security > -0.5 -> OreType.ICE_BLUE_GLAZE
                    else -> OreType.ICE_DARK_GLAZE
                }
                val rockCount = 16 + rng.nextInt(8)
                for (i in 0 until rockCount) {
                    val angle = (i.toFloat() / rockCount) * (PI * 1.7f).toFloat() - 2.5f
                    val dist = 8.5f + rng.nextFloat() * 12f
                    val units = (2_200 + rng.nextInt(2_800))
                    list.add(
                        SpaceEntity(
                            id = "ice_${site.id}_$i",
                            name = iceType.displayName,
                            type = EntityType.ASTEROID,
                            x = cos(angle) * dist,
                            y = (rng.nextFloat() - 0.5f) * 4.5f,
                            z = sin(angle) * dist - 4f,
                            radius = 2.2f + rng.nextFloat() * 1.8f,
                            oreType = iceType,
                            remainingUnits = units,
                            maxUnits = units,
                            seed = rng.nextFloat() * 100f
                        )
                    )
                }
                // Massive decorative orbitable cryo rock centerpiece in Ice Field
                list.add(
                    SpaceEntity(
                        id = "anom_rock_${site.id}",
                        name = "Colossal Cryo Megalith",
                        type = EntityType.LANDMARK,
                        x = 0f, y = -2.0f, z = -22f, radius = 7.5f
                    )
                )
                if (sys.security <= 0.4) {
                    val beltRats = if (sys.security <= 0.0) 2 else 1
                    val tier = if (sys.security <= -0.5) 4 else if (sys.security <= 0.0) 3 else 2
                    for (r in 0 until beltRats) {
                        list.add(createPirateRat("ice_rat_${site.id}_$r", tier, -9f + r * 6f, -12f, rng))
                    }
                }
                addOuterRimNpcMiners(list, rng, site.id)
            }
            WarpSiteType.COMBAT_ANOMALY -> {
                list.add(
                    SpaceEntity(
                        id = "anom_combat_${site.id}",
                        name = if (sys.security <= 0.0) "Colossal Void Relay Monolith" else "Colossal Pirate Relay Bastion",
                        type = EntityType.LANDMARK,
                        x = 0f, y = 0f, z = -14f, radius = 8.0f
                    )
                )
                val wave1Roles = if (sys.security >= 0.7) {
                    mutableListOf(EnemyRole.INTERCEPTOR, EnemyRole.SKIRMISHER)
                } else {
                    mutableListOf(EnemyRole.INTERCEPTOR, EnemyRole.SKIRMISHER, EnemyRole.BRAWLER)
                }
                if (sys.security < 0.7 && site.difficultyTier >= 2) wave1Roles.add(EnemyRole.SNIPER)
                if (sys.security <= 0.0 && site.difficultyTier >= 3) wave1Roles.add(EnemyRole.EWAR)
                for (i in wave1Roles.indices) {
                    val angle = (i.toFloat() / wave1Roles.size) * (PI * 2f).toFloat()
                    val dist = if (wave1Roles[i] == EnemyRole.SNIPER || wave1Roles[i] == EnemyRole.EWAR) 22f else 16f
                    val ratTier = if (sys.security >= 0.7) 1 else (site.difficultyTier - 1).coerceAtLeast(1).coerceAtMost(5)
                    var rat = createPirateRat("rat_${site.id}_w1_$i", ratTier, cos(angle) * dist, sin(angle) * dist - 12f, rng, roleOverride = wave1Roles[i])
                    if (sys.security >= 0.7) {
                        rat = rat.copy(dps = rat.dps * 0.52f, shield = rat.shield * 0.65f, maxShield = rat.maxShield * 0.65f, armor = rat.armor * 0.65f, maxArmor = rat.maxArmor * 0.65f, hull = rat.hull * 0.65f, maxHull = rat.maxHull * 0.65f)
                    }
                    list.add(rat)
                }
            }
            WarpSiteType.MOON -> {
                val moon = sys.moons.firstOrNull { it.id == site.moonId }
                list.add(
                    SpaceEntity(
                        id = "moon_ent_${site.moonId}",
                        name = moon?.name ?: site.name,
                        type = EntityType.MOON_NODE,
                        x = 0f, y = 1.2f, z = -15f, radius = 3.8f,
                        moonId = site.moonId
                    )
                )
            }
            WarpSiteType.STASH_SITE -> {
                // Massive orbitable Ancient Relic Megastructure with vaults hidden inside/around its alcoves
                list.add(
                    SpaceEntity(
                        id = "anom_relic_${site.id}",
                        name = "${site.name} Megastructure",
                        type = EntityType.LANDMARK,
                        x = 0f, y = 0f, z = -14f, radius = 10.5f
                    )
                )
                val stashCount = 3
                for (i in 0 until stashCount) {
                    val baseAng = i * (PI.toFloat() * 2f / 3f) + rng.nextFloat() * 0.75f + 0.35f
                    val dist = 8.5f + rng.nextFloat() * 4.8f
                    val vaultY = when (i) {
                        0 -> 4.6f + rng.nextFloat() * 2.0f
                        1 -> -4.4f - rng.nextFloat() * 1.8f
                        else -> (rng.nextFloat() - 0.5f) * 3.2f
                    }
                    val loot = mutableMapOf<LootItemType, Int>()
                    loot[LootItemType.ANCIENT_CORE] = rng.nextInt(2, 5)
                    loot[LootItemType.FACTION_DATACORE] = rng.nextInt(1, 3)
                    loot[LootItemType.COVERT_CHIP] = if (sys.security <= 0.2 || site.difficultyTier >= 4) rng.nextInt(1, 3) else 1
                    val baseCacheCr = when {
                        sys.security > 0.4 -> 45_000L + site.difficultyTier * 20_000L
                        sys.security > 0.0 -> 160_000L + site.difficultyTier * 60_000L
                        else -> 420_000L + site.difficultyTier * 140_000L
                    }
                    val cr = (baseCacheCr * sys.marketPriceMultiplier * (1.6 - sys.security * 0.45)).toLong()
                    list.add(
                        SpaceEntity(
                            id = "stash_${site.id}_$i",
                            name = if (i == 0) "${site.name} Core" else "Encrypted Vault Cache $i",
                            type = EntityType.STASH,
                            x = cos(baseAng) * dist,
                            y = vaultY,
                            z = sin(baseAng) * dist - 14f,
                            radius = 1.2f,
                            lootItems = loot,
                            lootCredits = cr
                        )
                    )
                }
            }
            WarpSiteType.SOV_CONQUEST -> {
                val alreadyOwned = sov != null
                list.add(
                    SpaceEntity(
                        id = "sov_beacon_${sys.id}",
                        name = if (alreadyOwned) "${sys.name} Sovereignty [CLAIMED]" else "${sys.name} Sovereignty Beacon",
                        type = EntityType.SOV_BEACON,
                        x = 0f, y = 0f, z = -11f, radius = 2.4f,
                        crackProgress = if (alreadyOwned) 1f else 0f
                    )
                )
                if (!alreadyOwned) {
                    if (sys.id == "apex_throne") {
                        // FINAL BOSS ARENA: Stationary Gothic Fortress Structure
                        val baseBoss = createPirateRat("final_boss_obsidian_sovereign", 6, 0f, -16f, rng, isApexBoss = true, roleOverride = EnemyRole.DREADNOUGHT)
                        list.add(
                            baseBoss.copy(
                                name = "The Obsidian Sovereign [FINAL BOSS]",
                                isFinalBossStructure = true,
                                isDreadnought = true,
                                radius = 15.0f,
                                shield = 120_000f, maxShield = 120_000f,
                                armor = 160_000f, maxArmor = 160_000f,
                                hull = 120_000f, maxHull = 120_000f,
                                attackRangeKm = 150f,
                                scramStrength = 99
                            )
                        )
                    } else {
                        val sovRoles = when {
                            sys.security <= -0.65 -> listOf(EnemyRole.COMMANDER, EnemyRole.LOGISTICS, EnemyRole.EWAR, EnemyRole.SNIPER, EnemyRole.BRAWLER, EnemyRole.INTERCEPTOR)
                            else -> listOf(EnemyRole.COMMANDER, EnemyRole.LOGISTICS, EnemyRole.BRAWLER, EnemyRole.SKIRMISHER, EnemyRole.INTERCEPTOR)
                        }
                        for (i in sovRoles.indices) {
                            val angle = (i.toFloat() / sovRoles.size) * (PI * 2f).toFloat()
                            val defTier = if (sys.security > 0.0 && i > 0) (site.difficultyTier - 1).coerceAtLeast(3) else site.difficultyTier
                            list.add(createPirateRat("sov_def_${sys.id}_$i", defTier, cos(angle) * 14f, sin(angle) * 14f - 9f, rng, isApexBoss = false, roleOverride = sovRoles[i]))
                        }
                    }
                }
            }
            WarpSiteType.STARGATE -> {
                list.add(
                    SpaceEntity(
                        id = "gate_ent_${site.id}",
                        name = site.name,
                        type = EntityType.STARGATE,
                        x = 0f, y = 0.4f, z = -12f, radius = 3.4f,
                        targetSystemId = site.targetSystemId
                    )
                )
                spawnInitialStargateTraffic(list)
                when {
                    sys.security >= 0.5 -> {
                        // Safe Core-Sec Aegis gate protection + stationary Gate Police (High-Sec ONLY)
                        list.add(SpaceEntity("concord_l_${site.id}", "Aegis Gate Sentry I", EntityType.SENTRY_TURRET, -7.2f, 0.8f, -10f, 0.8f))
                        list.add(SpaceEntity("concord_r_${site.id}", "Aegis Gate Sentry II", EntityType.SENTRY_TURRET, 7.2f, -0.5f, -10f, 0.8f))
                        list.add(createPoliceShip("police_gate_1_${site.id}", "AEGIS Gate Police I", "GUNNER", -11.5f, 0.8f, -10.5f))
                        list.add(createPoliceShip("police_gate_2_${site.id}", "AEGIS Gate Police II", "GUNNER", 11.5f, -0.6f, -10.5f))
                        // Rare (18%) bold pirate skirmish at High-Sec gates â€” AEGIS Police immediately engage them
                        if (rng.nextFloat() < 0.18f) {
                            list.add(createPirateRat("hs_gate_raider1_${site.id}", 1, -4.5f, -3.5f, rng).copy(name = "Pirate Gate Raider"))
                            if (rng.nextFloat() < 0.45f) {
                                list.add(createPirateRat("hs_gate_raider2_${site.id}", 1, 5.0f, -4.5f, rng).copy(name = "Pirate Gate Raider"))
                            }
                        }
                    }
                    sys.security >= 0.1 -> {
                        // Low-Sec: ~52% chance of Pirate Gatecamp with Warp Scrambler Tackler (reducible if you conquer & build Defense Grid)
                        val defReduction = (sov?.defenseLevel ?: 0) * 0.16f
                        if (rng.nextFloat() < (0.52f - defReduction)) {
                            list.add(createPirateRat("gate_tackler_${site.id}", 2, -4.5f, -6.5f, rng, isTackler = true, scram = 2))
                            list.add(createPirateRat("gate_rat1_${site.id}", 3, 5.5f, -8.5f, rng))
                            if (rng.nextFloat() < 0.5f) {
                                list.add(createPirateRat("gate_rat2_${site.id}", 3, 0f, -15f, rng))
                            }
                        }
                    }
                    else -> {
                        // Null-Sec & Deep Null: high chance of Gatecamp + Warp Interdiction Bubble
                        val defReduction = (sov?.defenseLevel ?: 0) * 0.25f
                        val deepNull = sys.security <= -0.65
                        val campChance = (if (deepNull) 0.90f else 0.75f) - defReduction
                        if (rng.nextFloat() < campChance) {
                            val bubbleRad = if (deepNull) 13.5f else 11.5f
                            list.add(
                                SpaceEntity(
                                    id = "bubble_${site.id}",
                                    name = "Warp Disruption Bubble",
                                    type = EntityType.WARP_BUBBLE,
                                    x = 0f, y = 0f, z = -5f, radius = bubbleRad,
                                    bubbleRadius = bubbleRad,
                                    shield = 400f, maxShield = 400f,
                                    armor = 400f, maxArmor = 400f,
                                    hull = 600f, maxHull = 600f
                                )
                            )
                            val ratCount = if (deepNull) 5 else 4
                            val baseTier = if (deepNull) 5 else 3
                            list.add(createPirateRat("gate_tackler_${site.id}", if (deepNull) 4 else 2, -4.0f, -5.0f, rng, isTackler = true, scram = if (deepNull) 3 else 2))
                            for (i in 1 until ratCount) {
                                val ang = (i.toFloat() / ratCount) * (PI * 2f).toFloat()
                                val isApexBoss = sys.id == "apex_throne" && i == 1
                                val tier = if (isApexBoss || (deepNull && i == 1)) 6 else (baseTier + (i % 2)).coerceAtMost(5)
                                list.add(createPirateRat("gate_camp_${site.id}_$i", tier, cos(ang) * 8.5f, sin(ang) * 8.5f - 8f, rng, isApexBoss = isApexBoss))
                            }
                        }
                    }
                }
            }
        }
        // Guarantee a clean central landing zone at (0, 0) in asteroid fields so player never lands inside an ore rock!
        for (i in list.indices) {
            val e = list[i]
            if (e.type != EntityType.ASTEROID) continue
            val minClear = e.radius + 9.5f
            val d = hypot(e.x, e.z)
            if (d < minClear) {
                val nx = if (d > 0.01f) e.x / d else cos(i * 1.37f)
                val nz = if (d > 0.01f) e.z / d else sin(i * 1.37f)
                list[i] = e.copy(x = nx * minClear, z = nz * minClear)
            }
        }

        // Guarantee minimum separation between spawned NPC ships so large hulls never overlap!
        for (pass in 0 until 4) {
            for (i in list.indices) {
                if (list[i].type != EntityType.PIRATE_RAT) continue
                for (j in i + 1 until list.size) {
                    if (list[j].type != EntityType.PIRATE_RAT) continue
                    val a = list[i]; val b = list[j]
                    val minSep = (a.radius + b.radius) * 5.2f + 4.0f
                    val dx = b.x - a.x; val dz = b.z - a.z
                    val d = hypot(dx, dz)
                    if (d < minSep) {
                        val nx = if (d > 0.01f) dx / d else 1f
                        val nz = if (d > 0.01f) dz / d else 0f
                        val push = (minSep - d) * 0.55f
                        list[i] = a.copy(x = a.x - nx * push, z = a.z - nz * push)
                        list[j] = b.copy(x = b.x + nx * push, z = b.z + nz * push)
                    }
                }
            }
        }
        if (site.id.startsWith("anom_")) {
            list.removeAll { it.type == EntityType.NPC_MINER || (it.type == EntityType.NPC_ALLY && !it.isWingman) || it.isPolice }
        }
        if (liveState.wingmanHired) {
            for (i in list.indices) {
                val r = list[i]
                if (r.type == EntityType.PIRATE_RAT && !r.isPolice) {
                    list[i] = r.copy(
                        shield = r.shield * 1.35f, maxShield = r.maxShield * 1.35f,
                        armor = r.armor * 1.35f, maxArmor = r.maxArmor * 1.35f,
                        hull = r.hull * 1.35f, maxHull = r.maxHull * 1.35f,
                        dps = r.dps * 1.25f,
                        bountyCr = (r.bountyCr * 1.25).toLong()
                    )
                }
            }
        }
        deduplicateFleetHullShapes(list)
        return list
    }

    private fun createPirateRat(
        id: String,
        tier: Int,
        x: Float,
        z: Float,
        rng: Random,
        isTackler: Boolean = false,
        scram: Int = 0,
        isApexBoss: Boolean = false,
        roleOverride: EnemyRole? = null
    ): SpaceEntity {
        val role = roleOverride ?: when {
            isApexBoss -> EnemyRole.DREADNOUGHT
            isTackler -> EnemyRole.INTERCEPTOR
            else -> when (rng.nextInt(5)) {
                0 -> EnemyRole.INTERCEPTOR
                1 -> EnemyRole.SKIRMISHER
                2 -> EnemyRole.BRAWLER
                3 -> EnemyRole.SNIPER
                else -> if (tier >= 2) EnemyRole.EWAR else EnemyRole.SKIRMISHER
            }
        }
        val labelSuffix = if (isTackler) " [Tackler]" else ""
        val seedVal = rng.nextFloat() * 100f
        val strafeDir = if (rng.nextFloat() < 0.5f) -1f else 1f
        val fireCd = 0.8f + rng.nextFloat() * 1.0f
        val vertOff = (rng.nextFloat() - 0.5f) * 4.5f
        val variant = rng.nextInt(3)
        val base = when (tier.coerceIn(1, 6)) {
            1 -> SpaceEntity(
                id,
                when (variant) { 0 -> "Onyx Fang"; 1 -> "Viper-Bane Mantis"; else -> "Rustclaw Gunship" } + labelSuffix,
                EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z,
                if (variant == 2) 0.82f else 0.72f,
                shield = 110f, maxShield = 110f, armor = 80f, maxArmor = 80f, hull = 70f, maxHull = 70f,
                dps = 22f, attackRangeKm = 18f, bountyCr = 2_500L + rng.nextLong(700L), speedMs = if (isTackler) 340f else 240f,
                shipShapeId = when (variant) { 0 -> 10; 1 -> 9; else -> 11 }, seed = seedVal, scramStrength = scram,
                aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
            )
            2 -> SpaceEntity(
                id,
                when (variant) { 0 -> "Cinder Fang"; 1 -> "Razor Mantis"; else -> "Blood-Iron Ravager" } + labelSuffix,
                EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z,
                if (variant == 2) 0.95f else 0.85f,
                shield = 280f, maxShield = 280f, armor = 220f, maxArmor = 220f, hull = 180f, maxHull = 180f,
                dps = 30f, attackRangeKm = 20f, bountyCr = 18_000L + rng.nextLong(6_000L), speedMs = if (isTackler) 350f else 230f,
                shipShapeId = when (variant) { 0 -> 10; 1 -> 9; else -> 11 }, seed = seedVal, scramStrength = scram,
                aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
            )
            3 -> SpaceEntity(
                id,
                when (variant) { 0 -> "Obsidian Stalker"; 1 -> "Abyssal Mantis"; else -> "Void-Reaver Gunship" } + labelSuffix,
                EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z, 1.05f,
                shield = 720f, maxShield = 720f, armor = 580f, maxArmor = 580f, hull = 460f, maxHull = 460f,
                dps = 48f, attackRangeKm = 22f, bountyCr = 68_000L + rng.nextLong(20_000L), speedMs = if (isTackler) 290f else 195f,
                shipShapeId = when (variant) { 0 -> 10; 1 -> 9; else -> 11 }, seed = seedVal, scramStrength = scram,
                aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
            )
            4 -> SpaceEntity(
                id, (if (variant == 1) "Syndicate Mantis Cruiser" else "Cartel Hammerhead Cruiser") + labelSuffix,
                EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z, 1.3f,
                shield = 1_950f, maxShield = 1_950f, armor = 1_550f, maxArmor = 1_550f, hull = 1_200f, maxHull = 1_200f,
                dps = 95f, attackRangeKm = 28f, bountyCr = 210_000L + rng.nextLong(60_000L), speedMs = if (isTackler) 240f else 165f,
                shipShapeId = if (variant == 1) 9 else 11, seed = seedVal, scramStrength = scram,
                aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
            )
            5 -> SpaceEntity(
                id, "Null Warlord Battlecruiser$labelSuffix", EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z, 1.65f,
                shield = 4_800f, maxShield = 4_800f, armor = 3_900f, maxArmor = 3_900f, hull = 3_100f, maxHull = 3_100f,
                dps = 195f, attackRangeKm = 34f, bountyCr = 520_000L + rng.nextLong(130_000L), speedMs = 140f,
                shipShapeId = 11, seed = seedVal, scramStrength = scram,
                aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
            )
            else -> if (isApexBoss) {
                val capScale = 1.77f
                SpaceEntity(
                    id, "Voidforge Sovereign Dreadnought$labelSuffix", EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z, 5.4f,
                    shield = 72_000f * capScale, maxShield = 72_000f * capScale, armor = 68_000f * capScale, maxArmor = 68_000f * capScale, hull = 60_000f * capScale, maxHull = 60_000f * capScale,
                    dps = 2_450f * capScale, attackRangeKm = 9999f, bountyCr = (12_500_000L * capScale).toLong(), speedMs = 0f,
                    shipShapeId = 12, seed = seedVal, scramStrength = scram, isDreadnought = true,
                    aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
                )
            } else {
                SpaceEntity(
                    id, "Void Overlord Battleship$labelSuffix", EntityType.PIRATE_RAT, x, (rng.nextFloat() - 0.5f) * 2f, z, 1.95f,
                    shield = 8_500f, maxShield = 8_500f, armor = 6_800f, maxArmor = 6_800f, hull = 5_400f, maxHull = 5_400f,
                    dps = 280f, attackRangeKm = 38f, bountyCr = 850_000L + rng.nextLong(220_000L), speedMs = 115f,
                    shipShapeId = 5, seed = seedVal, scramStrength = scram, isDreadnought = false,
                    aiStrafeDir = strafeDir, aiFireCooldown = fireCd, aiVertOffset = vertOff
                )
            }
        }
        val sig = when (role) {
            EnemyRole.INTERCEPTOR -> 38f; EnemyRole.SKIRMISHER -> 62f; EnemyRole.EWAR -> 78f
            EnemyRole.LOGISTICS -> 95f; EnemyRole.SNIPER -> 88f; EnemyRole.BRAWLER -> 130f
            EnemyRole.COMMANDER -> 210f; EnemyRole.DREADNOUGHT -> 1400f
        }
        val dmgType = when (role) {
            EnemyRole.INTERCEPTOR, EnemyRole.EWAR -> DamageType.EM
            EnemyRole.SNIPER, EnemyRole.COMMANDER -> DamageType.KINETIC
            EnemyRole.BRAWLER -> DamageType.EXPLOSIVE
            else -> DamageType.THERMAL
        }
        val ap = when (role) {
            EnemyRole.DREADNOUGHT -> 0.45f; EnemyRole.SNIPER -> 0.35f; EnemyRole.COMMANDER -> 0.28f; EnemyRole.BRAWLER -> 0.22f; else -> 0.12f
        }
        val roleName = when (role) {
            EnemyRole.LOGISTICS -> (if (tier >= 4) "Void Logistics Cruiser" else "Syndicate Repair Frigate") + labelSuffix
            EnemyRole.EWAR -> (if (tier >= 4) "Abyssal Sensor Disruptor" else "Pirate EWAR Jammer") + labelSuffix
            EnemyRole.SNIPER -> (if (tier >= 4) "Void-Lance Sniper" else "Longbow Rail-Hunter") + labelSuffix
            EnemyRole.COMMANDER -> "Syndicate Commander$labelSuffix"
            else -> base.name
        }
        val dpsMult = when (role) {
            EnemyRole.LOGISTICS -> 0.35f; EnemyRole.EWAR -> 0.55f; EnemyRole.SNIPER -> 1.12f; EnemyRole.COMMANDER -> 1.35f; else -> 1.0f
        }
        val rngBonus = when (role) {
            EnemyRole.SNIPER -> 14f; EnemyRole.EWAR -> 10f; EnemyRole.LOGISTICS -> 8f; else -> 0f
        }
        return base.copy(
            name = roleName,
            role = role,
            weaponDamageType = dmgType,
            armorPenetration = ap,
            signatureRadius = sig,
            dps = base.dps * dpsMult,
            attackRangeKm = base.attackRangeKm + rngBonus,
            ewarCooldown = 2.5f + rng.nextFloat() * 2.5f,
            repairCooldown = 1.5f + rng.nextFloat() * 1.5f
        )
    }

    fun startNewGame() {
        var pushResetToCloud = false
        updateAndPersist { old ->
            val now = System.currentTimeMillis()
            pushResetToCloud = old.settings.syncServerUrl.isNotBlank()
            val fresh = GameState(
                settings = old.settings,
                gameplayMode = old.gameplayMode,
                syncRevision = old.syncRevision,
                lastActiveAtMs = now,
                saveUpdatedAtMs = now
            )
            hydrateShipAndSystem(fresh, warpToBeltOnFreshStart = true)
        }
        initialSyncDone = true
        if (pushResetToCloud) {
            uploadSaveToServer(force = true)
        }
    }

    private fun lerpAngle(a: Float, b: Float, t: Float): Float {
        var diff = (b - a) % (2f * PI.toFloat())
        if (diff > PI.toFloat()) diff -= 2f * PI.toFloat()
        if (diff < -PI.toFloat()) diff += 2f * PI.toFloat()
        return a + diff * t.coerceIn(0f, 1f)
    }

    private fun appendLog(logs: List<CombatLogEntry>, msg: String, colorHex: Long): List<CombatLogEntry> {
        return (listOf(CombatLogEntry(System.currentTimeMillis(), msg, colorHex)) + logs).take(24)
    }

    private fun lerp(a: Float, b: Float, t: Float): Float = a + (b - a) * t.coerceIn(0f, 1f)

    // ===================== LOCAL CHAT, NPC MINERS, GANK GANG & ALLIED HELP =====================

    private val npcMinerNames: List<String> get() = listOf(
        "Miner Korv (Sifter)",
        "Miner Lyra (Excavator)",
        "Miner Dax (Harvester)",
        "Miner Sera (Barge)",
        "Miner Torin (Prospector)"
    )

    private val profanityTokens = listOf(
        "fuck", "fuk", "fk", "shit", "bitch", "asshole", "bastard", "dick", "cunt",
        "stfu", "shut up", "suck", "idiot", "moron", "trash", "noob", "motherfucker",
        "pussy", "kill you", "fight me", "come at me", "coward", "loser", "scum", "damn", "wtf"
    )

    private val helpTokens = listOf(
        "help", "sos", "mayday", "save me", "backup", "assist", "gank", "under attack",
        "killing me", "dying", "police", "concord", "security", "send help", "need help", "im dying", "i'm dying"
    )

    private fun addOuterRimNpcMiners(list: MutableList<SpaceEntity>, rng: Random, siteId: String) {
        val rocks = list.filter { it.type == EntityType.ASTEROID }
        for (i in 0 until 3) {
            val mx: Float
            val my: Float
            val mz: Float
            val yaw: Float
            if (rocks.isNotEmpty()) {
                val rock = rocks[(i * rocks.size / 3).coerceIn(0, rocks.size - 1)]
                val outAng = atan2(rock.z + 4f, rock.x) + (rng.nextFloat() - 0.5f) * 0.45f
                val offset = rock.radius + 5.5f + rng.nextFloat() * 3.5f
                mx = rock.x + cos(outAng) * offset
                my = rock.y + (rng.nextFloat() - 0.5f) * 1.8f
                mz = rock.z + sin(outAng) * offset
                yaw = atan2(rock.x - mx, rock.z - mz)
            } else {
                val angle = -(PI * 0.65).toFloat() + i * (PI * 0.65).toFloat() + (rng.nextFloat() - 0.5f) * 0.25f
                val rad = 20f + rng.nextFloat() * 4f
                mx = cos(angle) * rad
                my = (rng.nextFloat() - 0.5f) * 3f
                mz = sin(angle) * rad - 4f
                yaw = angle + (PI * 0.5).toFloat()
            }
            list.add(
                SpaceEntity(
                    id = "npc_miner_${siteId}_$i",
                    name = npcMinerNames[i % npcMinerNames.size],
                    type = EntityType.NPC_MINER,
                    x = mx,
                    y = my,
                    z = mz,
                    radius = 1.6f,
                    shipShapeId = if (i % 2 == 0) 1 else 2,
                    shield = 4_500f, maxShield = 4_500f,
                    armor = 3_800f, maxArmor = 3_800f,
                    hull = 3_200f, maxHull = 3_200f,
                    speedMs = 95f,
                    headingYaw = yaw
                )
            )
        }
    }

    private fun spawnWormholeVfx(explosions: MutableList<ExplosionVfx>, x: Float, y: Float, z: Float, isHostile: Boolean, scale: Float = 6.5f) {
        explosions.add(
            ExplosionVfx(
                x = x, y = y, z = z, radius = scale,
                r = if (isHostile) 0.68f else 0.36f,
                g = if (isHostile) 0.14f else 0.42f,
                b = 0.98f, age = 0f, maxAge = 1.45f
            )
        )
        explosions.add(
            ExplosionVfx(
                x = x, y = y, z = z, radius = scale * 0.52f,
                r = if (isHostile) 1.00f else 0.30f,
                g = if (isHostile) 0.24f else 0.96f,
                b = if (isHostile) 0.45f else 0.92f,
                age = 0f, maxAge = 0.85f
            )
        )
    }

    private fun computeAmbientGankInterval(security: Double): Float = when {
        security >= 0.9 -> 999_999f // Starter Core-Sec (+0.9 / +1.0): safe from ambient ganks
        security >= 0.5 -> 1200f + Random.nextFloat() * 600f // Core-Sec: 20-30 min (very rare)
        security > 0.0  -> 480f + Random.nextFloat() * 300f  // Border-Sec: 8-13 min
        else            -> 240f + Random.nextFloat() * 240f  // Void-Sec: 4-8 min
    }

    private fun spawnGankSquad(entities: MutableList<SpaceEntity>, explosions: MutableList<ExplosionVfx>, cx: Float, cy: Float, cz: Float, targetEntityId: String?) {
        val gid = System.currentTimeMillis().toString().takeLast(6)
        entities.add(
            configureWarpIn(
                SpaceEntity(
                    id = "gank_tackler_$gid",
                    name = "Vex's Tackler",
                    type = EntityType.PIRATE_RAT,
                    isGanker = true,
                    gankerRole = "TACKLER",
                    role = EnemyRole.INTERCEPTOR,
                    npcTargetEntityId = targetEntityId,
                    x = cx + 9f, y = cy + 1.5f, z = cz - 7f,
                    radius = 1.15f, shipShapeId = 3,
                    shield = 18_000f, maxShield = 18_000f,
                    armor = 16_000f, maxArmor = 16_000f,
                    hull = 14_000f, maxHull = 14_000f,
                    dps = 75f, attackRangeKm = 26f, speedMs = 340f,
                    scramStrength = 8, bountyCr = 120_000L,
                    weaponDamageType = DamageType.THERMAL, armorPenetration = 0.22f
                ),
                cx + 9f, cy + 1.5f, cz - 7f, 1.6f
            )
        )
        entities.add(
            configureWarpIn(
                SpaceEntity(
                    id = "gank_bubbler_$gid",
                    name = "Vex's Bubbler",
                    type = EntityType.PIRATE_RAT,
                    isGanker = true,
                    gankerRole = "BUBBLER",
                    role = EnemyRole.EWAR,
                    npcTargetEntityId = targetEntityId,
                    x = cx - 10f, y = cy - 1.2f, z = cz - 8f,
                    radius = 1.55f, shipShapeId = 4,
                    shield = 26_000f, maxShield = 26_000f,
                    armor = 24_000f, maxArmor = 24_000f,
                    hull = 20_000f, maxHull = 20_000f,
                    dps = 95f, attackRangeKm = 28f, speedMs = 230f,
                    scramStrength = 3, bountyCr = 180_000L,
                    bubbleCooldown = 14f,
                    weaponDamageType = DamageType.EM, armorPenetration = 0.25f
                ),
                cx - 10f, cy - 1.2f, cz - 8f, 1.9f
            )
        )
        entities.add(
            configureWarpIn(
                SpaceEntity(
                    id = "gank_destroyer_$gid",
                    name = "Vex's Destroyer",
                    type = EntityType.PIRATE_RAT,
                    isGanker = true,
                    gankerRole = "DESTROYER",
                    role = EnemyRole.BRAWLER,
                    npcTargetEntityId = targetEntityId,
                    x = cx + 2f, y = cy + 2.2f, z = cz + 11f,
                    radius = 1.75f, shipShapeId = 5,
                    shield = 32_000f, maxShield = 32_000f,
                    armor = 30_000f, maxArmor = 30_000f,
                    hull = 26_000f, maxHull = 26_000f,
                    dps = 165f, attackRangeKm = 30f, speedMs = 200f,
                    scramStrength = 2, bountyCr = 250_000L,
                    weaponDamageType = DamageType.KINETIC, armorPenetration = 0.30f
                ),
                cx + 2f, cy + 2.2f, cz + 11f, 2.2f
            )
        )
        entities.add(
            SpaceEntity(
                id = "gank_bubble_$gid",
                name = "Gank Interdiction Bubble",
                type = EntityType.WARP_BUBBLE,
                isGanker = true,
                x = cx, y = cy, z = cz,
                radius = 2.2f, bubbleRadius = 22f,
                shield = 12_000f, maxShield = 12_000f,
                armor = 10_000f, maxArmor = 10_000f,
                hull = 10_000f, maxHull = 10_000f
            )
        )
        spawnWormholeVfx(explosions, cx + 9f, cy + 1.5f, cz - 7f, isHostile = true, scale = 6.0f)
        spawnWormholeVfx(explosions, cx - 10f, cy - 1.2f, cz - 8f, isHostile = true, scale = 7.5f)
        spawnWormholeVfx(explosions, cx + 2f, cy + 2.2f, cz + 11f, isHostile = true, scale = 8.5f)
    }

    private fun configureWarpIn(e: SpaceEntity, goalX: Float, goalY: Float, goalZ: Float, duration: Float = 2.0f): SpaceEntity {
        val ang = Random.nextFloat() * 2f * PI.toFloat()
        val dist = 165f + Random.nextFloat() * 35f
        val startX = goalX + cos(ang) * dist
        val startY = goalY + (Random.nextFloat() - 0.5f) * 16f
        val startZ = goalZ + sin(ang) * dist
        npcWarpInSfxCounter++
        return e.copy(
            x = startX, y = startY, z = startZ,
            warpStartX = startX, warpStartY = startY, warpStartZ = startZ,
            trafficGoalX = goalX, trafficGoalY = goalY, trafficGoalZ = goalZ,
            headingYaw = atan2(goalX - startX, goalZ - startZ),
            aiState = 4,
            aiTimer = 0f,
            warpDuration = duration,
            warpVisualProgress = 0.01f
        )
    }

    private fun spawnAlliedHelp(entities: MutableList<SpaceEntity>, explosions: MutableList<ExplosionVfx>, sx: Float, sy: Float, sz: Float, teamSize: Int = 2) {
        val existing = entities.count { it.type == EntityType.NPC_ALLY && !it.isWingman }
        val toSpawn = minOf(teamSize, 8 - existing)
        if (toSpawn <= 0) return

        val policeOnGrid = entities.any { it.isPolice }
        val dreadNeeded = policeOnGrid || entities.any { it.isDreadnought }
        if (policeOnGrid && !stationWarActive) {
            stationWarActive = true
            stationWarSiteId = liveState.currentSiteId
            stationWarReinforceTimer = 2.0f
        }

        val aid = System.currentTimeMillis().toString().takeLast(5)
        val usedShapes = entities
            .filter { it.type == EntityType.NPC_ALLY && !it.isWingman && !it.isDreadnought }
            .map { it.shipShapeId }
            .toMutableSet()

        data class AllyClass(val shape: Int, val role: String, val radius: Float, val sh: Float, val ar: Float, val hu: Float, val dps: Float, val spd: Float)
        val classes = listOf(
            AllyClass(0, "Defense Tackler",       0.95f,  2_800f,  2_200f,  1_800f,  95f, 340f),
            AllyClass(1, "Defense Interdictor",   1.15f,  3_600f,  3_000f,  2_400f, 125f, 290f),
            AllyClass(2, "Defense Destroyer",     1.40f,  5_200f,  4_400f,  3_600f, 165f, 245f),
            AllyClass(3, "Defense Cruiser",       1.75f,  8_500f,  7_200f,  5_800f, 210f, 205f),
            AllyClass(4, "Defense Battlecruiser", 2.15f, 13_500f, 11_000f,  9_000f, 275f, 175f),
            AllyClass(6, "Defense Heavy Striker", 1.60f,  7_400f,  6_200f,  5_000f, 195f, 225f),
            AllyClass(7, "Defense Recon",         1.20f,  4_200f,  3_400f,  2_800f, 140f, 305f)
        )

        for (i in 0 until toSpawn) {
            val available = classes.filter { it.shape !in usedShapes }
            val cls = if (available.isNotEmpty()) available[Random.nextInt(available.size)] else classes[(existing + i) % classes.size]
            usedShapes.add(cls.shape)

            val ang = (existing + i) * 1.35f + 0.4f
            val rad = 14f + ((existing + i) % 3) * 4.0f
            val ax = sx + cos(ang) * rad
            val ay = sy + 1.5f + ((i % 2) * 1.2f)
            val az = sz + sin(ang) * rad
            val ally = SpaceEntity(
                id = "npc_ally_${aid}_$i",
                name = "${cls.role} ${existing + i + 1}",
                type = EntityType.NPC_ALLY,
                x = ax, y = ay, z = az,
                radius = cls.radius, shipShapeId = cls.shape,
                shield = cls.sh, maxShield = cls.sh,
                armor = cls.ar, maxArmor = cls.ar,
                hull = cls.hu, maxHull = cls.hu,
                dps = cls.dps, speedMs = cls.spd, attackRangeKm = 45f
            )
            entities.add(configureWarpIn(ally, ax, ay, az, 1.7f + i * 0.25f))
        }

        if (dreadNeeded && entities.none { it.type == EntityType.NPC_ALLY && it.isDreadnought }) {
            val dx = sx - 58f
            val dz = sz + 44f
            val dread = SpaceEntity(
                id = "npc_ally_dread_$aid",
                name = "Mercenary Siege Dreadnought",
                type = EntityType.NPC_ALLY,
                isDreadnought = true,
                x = dx, y = sy + 4f, z = dz,
                radius = 4.4f, shipShapeId = 5,
                shield = 24_000f, maxShield = 24_000f,
                armor = 24_000f, maxArmor = 24_000f,
                hull = 20_000f, maxHull = 20_000f,
                dps = 280f, speedMs = 24f, attackRangeKm = 95f
            )
            entities.add(configureWarpIn(dread, dx, sy + 4f, dz, 2.0f))
        }
        allyCleanupTimer = 0f
    }

    private fun dist3d(ax: Float, ay: Float, az: Float, bx: Float, by: Float, bz: Float): Float {
        val dx = ax - bx; val dy = ay - by; val dz = az - bz
        return sqrt(dx * dx + dy * dy + dz * dz)
    }

    fun setPlayerPortrait(portraitId: Int) {
        updateAndPersist { s -> s.copy(playerPortraitId = portraitId.coerceIn(0, 7)) }
    }

    fun hireWingmanById(candidateIndex: Int) {
        updateAndPersist { s ->
            val idx = candidateIndex.coerceIn(0, 3)
            val (name, gender, pid, spec) = when (idx) {
                0 -> listOf("Kaelen Voss", "Male", "0", "+2 Gunnery & +15% Combat DPS")
                1 -> listOf("Dax Mercer",  "Male", "1", "+2 Mining & +18% Ore Yield")
                2 -> listOf("Sera Vance",  "Female", "4", "+2 Drones & +15% Shield/Tank")
                else -> listOf("Nyla Corvus", "Female", "5", "+2 Navigation & +20% Bounty Payout")
            }
            val cleanedEntities = s.entities.filterNot { it.isWingman }
            s.copy(
                wingmanHired = true,
                wingmanGender = gender,
                wingmanName = name,
                wingmanPortraitId = pid.toInt(),
                wingmanRunStartCredits = s.credits,
                entities = cleanedEntities,
                statusToast = "Contracted Wingman: $name",
                logs = appendLog(s.logs, "[LOCAL] $name (Wingman): Contract signed ($spec). I'll match your hull & skills and watch your back.", 0xFF22C55E)
            )
        }
    }

    fun hireOrSwitchWingman(gender: String, portraitId: Int? = null) {
        hireWingmanById(if (gender.equals("Male", ignoreCase = true)) 0 else 2)
    }

    fun dismissWingman() {
        updateAndPersist { s ->
            if (!s.wingmanHired) return@updateAndPersist s
            val prevName = s.wingmanName
            s.copy(
                wingmanHired = false,
                entities = s.entities.filterNot { it.isWingman },
                statusToast = "Wingman contract ended: $prevName",
                logs = appendLog(s.logs, "[LOCAL] $prevName: Contract closed. Fly safe out there.", 0xFFA1A1AA)
            )
        }
    }

    private fun startStationUndockWar(
        s: GameState,
        entities: MutableList<SpaceEntity>,
        logs: List<CombatLogEntry>
    ): List<CombatLogEntry> {
        if (stationWarActive && stationWarSiteId == s.currentSiteId) return logs
        stationWarActive = true
        stationWarSiteId = s.currentSiteId
        stationWarReinforceTimer = 1.5f
        var outLogs = appendLog(logs, "[LOCAL] AEGIS Fleet Command: RED ALERT! Cartel gank fleet on station undock! Cyno lit â€” ALL AEGIS capitals and subcaps, JUMP JUMP JUMP!", 0xFF38BDF8)
        outLogs = appendLog(outLogs, "[LOCAL] Vex \"Reaper\" Kane: OH SHIT, AEGIS LIT A CYNO! ALL CARTEL DREADNOUGHTS AND FLEETS â€” COUNTER-DROP ON STATION UNDOCK! BURN THEM ALL!", 0xFFEF4444)
        return spawnStationWarWave(s, entities, outLogs, spawnPolice = true, spawnGankers = true)
    }

    private val subcapHullShapes: List<Int> get() = listOf(0, 1, 2, 3, 4, 6, 7)

    private fun pickUniqueHullShape(entities: List<SpaceEntity>, forPolice: Boolean): Int {
        val used = entities
            .filter { it.type == EntityType.PIRATE_RAT && it.isPolice == forPolice && !it.isDreadnought }
            .map { it.shipShapeId }
            .toSet()
        val unused = subcapHullShapes.filter { it !in used }
        return if (unused.isNotEmpty()) unused[Random.nextInt(unused.size)] else subcapHullShapes[Random.nextInt(subcapHullShapes.size)]
    }

    private fun deduplicateFleetHullShapes(entities: MutableList<SpaceEntity>) {
        val usedByFaction = mutableMapOf<Int, MutableSet<Int>>()
        for (i in entities.indices) {
            val e = entities[i]
            if (e.type != EntityType.PIRATE_RAT || e.isDreadnought) continue
            val factionKey = if (e.isPolice) 1 else if (e.isAlien) 2 else 0
            val used = usedByFaction.getOrPut(factionKey) { mutableSetOf() }
            if (!used.add(e.shipShapeId)) {
                val unused = subcapHullShapes.filter { it !in used }
                if (unused.isNotEmpty()) {
                    val picked = unused[Random.nextInt(unused.size)]
                    entities[i] = e.copy(shipShapeId = picked)
                    used.add(picked)
                }
            }
        }
    }

    private fun spawnStationWarWave(
        s: GameState,
        entities: MutableList<SpaceEntity>,
        logs: List<CombatLogEntry>,
        spawnPolice: Boolean,
        spawnGankers: Boolean
    ): List<CombatLogEntry> {
        val station = entities.firstOrNull { it.type == EntityType.STATION }
        val bx = station?.x ?: s.shipX
        val by = station?.y ?: s.shipY
        val bz = (station?.z ?: s.shipZ) + 18f
        val tag = System.currentTimeMillis().toString()
        var outLogs = logs

        if (spawnPolice) {
            val polCount = entities.count { it.isPolice }
            val toAdd = (7 - polCount).coerceIn(0, 3)
            val roles = listOf("INTERCEPTOR", "GUNNER", "BATTLECRUISER")
            for (i in 0 until toAdd) {
                val role = roles[Random.nextInt(roles.size)]
                val a = Random.nextDouble() * Math.PI * 2.0
                val r = 14f + Random.nextFloat() * 14f
                val px = bx + cos(a).toFloat() * r
                val pz = bz + sin(a).toFloat() * r
                val pShape = pickUniqueHullShape(entities, forPolice = true)
                entities.add(createPoliceShip("war_pol_${tag}_$i", "AEGIS War $role", role, px, by + Random.nextInt(-3, 4), pz).copy(shipShapeId = pShape))
                npcWarpInSfxCounter++
            }
            if (entities.none { it.isPolice && it.isDreadnought }) {
                entities.add(
                    SpaceEntity(
                        id = "war_pol_dread_$tag", name = "AEGIS Sovereign Dreadnought", type = EntityType.PIRATE_RAT,
                        isPolice = true, policeRole = "DREADNOUGHT", isDreadnought = true, shipShapeId = 5,
                        x = bx - 64f, y = by + 4f, z = bz + 48f, radius = 4.4f,
                        shield = 22_000f, maxShield = 22_000f, armor = 22_000f, maxArmor = 22_000f, hull = 18_000f, maxHull = 18_000f,
                        dps = 260f, speedMs = 24f, attackRangeKm = 95f, scramStrength = 0
                    )
                )
                npcWarpInSfxCounter++
                outLogs = appendLog(outLogs, "[LOCAL] AEGIS Sovereign Dreadnought: Cyno lock acquired â€” siege green at long range!", 0xFF38BDF8)
            }
        }

        if (spawnGankers) {
            val gankCount = entities.count { it.isGanker }
            val toAdd = (7 - gankCount).coerceIn(0, 3)
            for (i in 0 until toAdd) {
                val tier = Random.nextInt(3)
                val a = Random.nextDouble() * Math.PI * 2.0
                val r = 16f + Random.nextFloat() * 14f
                val gx = bx + cos(a).toFloat() * r
                val gz = bz + sin(a).toFloat() * r
                val gShape = pickUniqueHullShape(entities, forPolice = false)
                val name = when (tier) { 0 -> "Cartel War Interceptor"; 1 -> "Cartel War Brawler"; else -> "Cartel War Battlecruiser" }
                entities.add(
                    SpaceEntity(
                        id = "war_gank_${tag}_$i", name = name, type = EntityType.PIRATE_RAT,
                        isGanker = true, gankerRole = "WAR", shipShapeId = gShape,
                        x = gx, y = by + Random.nextInt(-3, 4), z = gz, radius = if (tier == 2) 2.1f else if (tier == 1) 1.4f else 0.9f,
                        shield = if (tier == 2) 6200f else if (tier == 1) 1800f else 500f,
                        maxShield = if (tier == 2) 6200f else if (tier == 1) 1800f else 500f,
                        armor = if (tier == 2) 5000f else if (tier == 1) 1400f else 350f,
                        maxArmor = if (tier == 2) 5000f else if (tier == 1) 1400f else 350f,
                        hull = if (tier == 2) 3800f else if (tier == 1) 1100f else 260f,
                        maxHull = if (tier == 2) 3800f else if (tier == 1) 1100f else 260f,
                        dps = if (tier == 2) 140f else if (tier == 1) 65f else 30f, speedMs = if (tier == 0) 290f else 165f
                    )
                )
                npcWarpInSfxCounter++
            }
            if (entities.none { it.isGanker && it.isDreadnought }) {
                entities.add(
                    SpaceEntity(
                        id = "war_gank_dread_$tag", name = "Cartel Reaper Dreadnought", type = EntityType.PIRATE_RAT,
                        isGanker = true, gankerRole = "DREADNOUGHT", isDreadnought = true, shipShapeId = 5,
                        x = bx + 64f, y = by + 4f, z = bz + 48f, radius = 4.4f,
                        shield = 22_000f, maxShield = 22_000f, armor = 22_000f, maxArmor = 22_000f, hull = 18_000f, maxHull = 18_000f,
                        dps = 260f, speedMs = 24f, attackRangeKm = 95f
                    )
                )
                npcWarpInSfxCounter++
                outLogs = appendLog(outLogs, "[LOCAL] Cartel Reaper Dreadnought: Counter-cyno hot! Siege cycle active at long range!", 0xFFEF4444)
            }
        }
        return outLogs
    }

    private val spyEncryptedTransmissions = listOf(
        "0x7F::A9C2-E41B [CIPHER:VOID-256] :: 4B 6F 72 76 2D 39 1A :: <DECRYPTION KEY REQUIRED>",
        "§§9X-4410::[ENC-BURST]:: Qm91bnR5LUxvY2stMDE= :: 0xE8F1A0 :: <RECIPIENT ONLY>",
        "::SIG-LOCK:: [8C:4D:FA:09:77:B2] // 99.41.07-Δ // <ENCRYPTED TELEMETRY>",
        "0xD4::77B1-C09E [CIPHER:NULL-RSA] :: 56 45 58 2D 47 4E 4B :: <UNREADABLE PAYLOAD>",
        "Δ-RELAY::[SHA-VOID] 3F8A-992C-00E1-BB47 :: <PRIVATE CHANNEL — NO LOCAL KEY>"
    )

    private fun tickSpyShipAmbush(
        entities: MutableList<SpaceEntity>,
        explosions: MutableList<ExplosionVfx>,
        outLogs: MutableList<Pair<String, Long>>,
        dt: Float,
        shipX: Float,
        shipY: Float,
        shipZ: Float
    ) {
        if (spyAmbushPhase == 0) return
        val live = _state.value
        val stillInOreField = live.flightMode != FlightMode.DOCKED &&
            live.flightMode != FlightMode.WARPING &&
            live.flightMode != FlightMode.JUMPING &&
            live.currentSiteId == spyAmbushSiteId &&
            live.currentSystem.security < 0.9
        if (!stillInOreField) {
            entities.removeAll { it.type == EntityType.NPC_TRAFFIC && it.gankerRole == "SPY" }
            spyAmbushPhase = 0
            spyAmbushTimer = 0f
            spyAmbushSiteId = null
            spyChatSent = false
            return
        }

        val spyIdx = entities.indexOfFirst { it.type == EntityType.NPC_TRAFFIC && it.gankerRole == "SPY" }

        when (spyAmbushPhase) {
            1 -> {
                // Waiting briefly in ore field before the spy ship warps in
                if (entities.any { it.type == EntityType.PIRATE_RAT && it.isGanker }) return
                spyAmbushTimer -= dt
                if (spyAmbushTimer <= 0f) {
                    val ang = Random.nextFloat() * (PI * 2.0).toFloat()
                    val watchDist = 34f + Random.nextFloat() * 8f
                    val gx = shipX + cos(ang) * watchDist
                    val gy = shipY + 3.5f + (Random.nextFloat() - 0.5f) * 3f
                    val gz = shipZ + sin(ang) * watchDist
                    val sx = gx + cos(ang) * 165f
                    val sy = gy + (Random.nextFloat() - 0.5f) * 14f
                    val sz = gz + sin(ang) * 165f
                    npcWarpInSfxCounter++
                    entities.add(
                        SpaceEntity(
                            id = "gank_spy_${System.currentTimeMillis().toString().takeLast(6)}",
                            name = "Unidentified Recon [???]",
                            type = EntityType.NPC_TRAFFIC,
                            gankerRole = "SPY",
                            x = sx, y = sy, z = sz,
                            warpStartX = sx, warpStartY = sy, warpStartZ = sz,
                            trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                            radius = 1.25f,
                            shipShapeId = 3,
                            shield = 8_000f, maxShield = 8_000f,
                            armor = 6_000f, maxArmor = 6_000f,
                            hull = 5_000f, maxHull = 5_000f,
                            speedMs = 310f,
                            headingYaw = atan2(gx - sx, gz - sz),
                            aiState = 4, // Warping in
                            aiTimer = 0f,
                            warpDuration = 2.4f,
                            warpVisualProgress = 0f
                        )
                    )
                    spyAmbushPhase = 2
                }
            }
            2 -> {
                // Spy ship warping in
                if (spyIdx < 0) {
                    spyAmbushPhase = 0
                    return
                }
                val spy = entities[spyIdx]
                val nt = spy.aiTimer + dt
                val u = (nt / spy.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                val inv = 1f - u
                val ease = 1f - inv * inv * inv
                if (u >= 1f) {
                    entities[spyIdx] = spy.copy(
                        x = spy.trafficGoalX, y = spy.trafficGoalY, z = spy.trafficGoalZ,
                        headingYaw = atan2(shipX - spy.trafficGoalX, shipZ - spy.trafficGoalZ),
                        aiState = 0, aiTimer = 0f, warpVisualProgress = 0f
                    )
                    spyAmbushPhase = 3
                    spyAmbushTimer = 30f
                    spyChatSent = false
                } else {
                    entities[spyIdx] = spy.copy(
                        x = spy.warpStartX + (spy.trafficGoalX - spy.warpStartX) * ease,
                        y = spy.warpStartY + (spy.trafficGoalY - spy.warpStartY) * ease,
                        z = spy.warpStartZ + (spy.trafficGoalZ - spy.warpStartZ) * ease,
                        aiTimer = nt,
                        warpVisualProgress = sin(u * PI.toFloat())
                    )
                }
            }
            3 -> {
                // Spy ship silently watching the player for 30 seconds
                if (spyIdx < 0) {
                    spyAmbushPhase = 0
                    return
                }
                val spy = entities[spyIdx]
                spyAmbushTimer -= dt
                val watchYaw = atan2(shipX - spy.x, shipZ - spy.z)
                if (!spyChatSent && spyAmbushTimer <= 20f) {
                    spyChatSent = true
                    val cipher = spyEncryptedTransmissions[Random.nextInt(spyEncryptedTransmissions.size)]
                    outLogs.add("[LOCAL] [ENCRYPTED // ???]: $cipher" to 0xFFC084FC)
                }
                if (spyAmbushTimer <= 0f) {
                    val outAng = atan2(spy.z - shipZ, spy.x - shipX) + (Random.nextFloat() - 0.5f) * 0.4f
                    val gx = spy.x + cos(outAng) * 175f
                    val gy = spy.y + (Random.nextFloat() - 0.5f) * 14f
                    val gz = spy.z + sin(outAng) * 175f
                    npcWarpOutSfxCounter++
                    entities[spyIdx] = spy.copy(
                        warpStartX = spy.x, warpStartY = spy.y, warpStartZ = spy.z,
                        trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                        headingYaw = atan2(gx - spy.x, gz - spy.z),
                        aiState = 5, // Warping out
                        aiTimer = 0f,
                        warpDuration = 2.2f,
                        warpVisualProgress = 0f
                    )
                    spyAmbushPhase = 4
                } else {
                    entities[spyIdx] = spy.copy(headingYaw = watchYaw, warpVisualProgress = 0f)
                }
            }
            4 -> {
                // Spy ship warping out
                if (spyIdx < 0) {
                    spyAmbushPhase = 5
                    spyAmbushTimer = 30f
                    return
                }
                val spy = entities[spyIdx]
                val nt = spy.aiTimer + dt
                val u = (nt / spy.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                val ease = u * u * u
                if (u >= 1f) {
                    entities.removeAt(spyIdx)
                    spyAmbushPhase = 5
                    spyAmbushTimer = 30f
                } else {
                    entities[spyIdx] = spy.copy(
                        x = spy.warpStartX + (spy.trafficGoalX - spy.warpStartX) * ease,
                        y = spy.warpStartY + (spy.trafficGoalY - spy.warpStartY) * ease,
                        z = spy.warpStartZ + (spy.trafficGoalZ - spy.warpStartZ) * ease,
                        aiTimer = nt,
                        warpVisualProgress = sin(u * PI.toFloat())
                    )
                }
            }
            5 -> {
                // 30 seconds after spy ship warps out -> gankers warp in and bubble!
                spyAmbushTimer -= dt
                if (spyAmbushTimer <= 0f) {
                    spyAmbushPhase = 0
                    spyAmbushSiteId = null
                    spyChatSent = false
                    if (entities.none { it.type == EntityType.PIRATE_RAT && it.isGanker }) {
                        spawnGankSquad(entities, explosions, shipX, shipY, shipZ, null)
                        outLogs.add("[LOCAL] Vex \"Reaper\" Kane: Thanks for the warp-in, ghost. Bubble's up—nowhere to run, miner!" to 0xFFEF4444)
                    }
                }
            }
        }
    }

    private fun tickNpcMinersAndAllies(
        entities: MutableList<SpaceEntity>,
        beams: MutableList<ActiveBeamVfx>,
        explosions: MutableList<ExplosionVfx>,
        lockedIds: MutableList<String>,
        dt: Float,
        shipX: Float,
        shipY: Float,
        shipZ: Float
    ): List<Pair<String, Long>> {
        val outLogs = mutableListOf<Pair<String, Long>>()

        // 1. Subtle mining beams & periodic warp-in / warp-out cycle for outer-rim NPC miners
        npcMinerBeamTimer -= dt
        val miners = entities.filter { it.type == EntityType.NPC_MINER }
        val activeMiners = miners.filter { it.aiState == 0 }
        if (npcMinerBeamTimer <= 0f && activeMiners.isNotEmpty()) {
            npcMinerBeamTimer = 1.5f
            val rocks = entities.filter { it.type == EntityType.ASTEROID }
            if (rocks.isNotEmpty()) {
                for (m in activeMiners) {
                    val rock = rocks.minByOrNull { dist3d(m.x, m.y, m.z, it.x, it.y, it.z) }
                    if (rock != null && dist3d(m.x, m.y, m.z, rock.x, rock.y, rock.z) <= 32f) {
                        beams.add(
                            ActiveBeamVfx(
                                id = "npc_mine_${m.id}",
                                fromX = m.x, fromY = m.y, fromZ = m.z,
                                toX = rock.x, toY = rock.y, toZ = rock.z,
                                r = 0.95f, g = 0.78f, b = 0.25f, width = 1.0f, isMining = true, ttl = 1.4f
                            )
                        )
                    }
                }
            }
        }
        val gankersActive = entities.any { it.type == EntityType.PIRATE_RAT && it.isGanker }
        for (i in entities.indices) {
            val m = entities[i]
            if (m.type != EntityType.NPC_MINER) continue
            when (m.aiState) {
                0 -> {
                    if (!gankersActive) {
                        val nt = (if (m.aiTimer <= 0f) 45f + Random.nextFloat() * 45f else m.aiTimer) - dt
                        if (nt <= 0f) {
                            val outAng = atan2(m.z + 8f, m.x) + (Random.nextFloat() - 0.5f) * 0.5f
                            val gx = cos(outAng) * 165f
                            val gy = m.y + (Random.nextFloat() - 0.5f) * 14f
                            val gz = sin(outAng) * 165f - 8f
                            npcWarpOutSfxCounter++
                            entities[i] = m.copy(
                                warpStartX = m.x, warpStartY = m.y, warpStartZ = m.z,
                                trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                                headingYaw = atan2(gx - m.x, gz - m.z),
                                aiState = 5, aiTimer = 0f, warpDuration = 2.0f, warpVisualProgress = 0f
                            )
                        } else {
                            entities[i] = m.copy(aiTimer = nt, warpVisualProgress = 0f)
                        }
                    }
                }
                5 -> {
                    val nt = m.aiTimer + dt
                    val u = (nt / m.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val ease = u * u * u
                    if (u >= 1f) {
                        entities[i] = m.copy(
                            x = 9999f, aiState = 3,
                            aiTimer = 14f + Random.nextFloat() * 16f,
                            warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = m.copy(
                            x = m.warpStartX + (m.trafficGoalX - m.warpStartX) * ease,
                            y = m.warpStartY + (m.trafficGoalY - m.warpStartY) * ease,
                            z = m.warpStartZ + (m.trafficGoalZ - m.warpStartZ) * ease,
                            aiTimer = nt,
                            warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
                3 -> {
                    val nt = m.aiTimer - dt
                    if (nt <= 0f) {
                        val rocks = entities.filter { it.type == EntityType.ASTEROID }
                        val gx: Float
                        val gy: Float
                        val gz: Float
                        val angle: Float
                        if (rocks.isNotEmpty()) {
                            val rock = rocks[Random.nextInt(rocks.size)]
                            angle = atan2(rock.z + 4f, rock.x) + (Random.nextFloat() - 0.5f) * 0.45f
                            val offset = rock.radius + 5.5f + Random.nextFloat() * 3.5f
                            gx = rock.x + cos(angle) * offset
                            gy = rock.y + (Random.nextFloat() - 0.5f) * 1.8f
                            gz = rock.z + sin(angle) * offset
                        } else {
                            angle = Random.nextFloat() * (PI * 2.0).toFloat()
                            val rad = 20f + Random.nextFloat() * 4f
                            gx = cos(angle) * rad
                            gy = (Random.nextFloat() - 0.5f) * 3f
                            gz = sin(angle) * rad - 4f
                        }
                        val sx = cos(angle) * 175f
                        val sy = gy + (Random.nextFloat() - 0.5f) * 12f
                        val sz = sin(angle) * 175f - 4f
                        npcWarpInSfxCounter++
                        entities[i] = m.copy(
                            x = sx, y = sy, z = sz,
                            warpStartX = sx, warpStartY = sy, warpStartZ = sz,
                            trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                            headingYaw = atan2(gx - sx, gz - sz),
                            aiState = 4, aiTimer = 0f, warpDuration = 2.3f, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = m.copy(aiTimer = nt, warpVisualProgress = 0f)
                    }
                }
                4 -> {
                    val nt = m.aiTimer + dt
                    val u = (nt / m.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val inv = 1f - u
                    val ease = 1f - inv * inv * inv
                    if (u >= 1f) {
                        entities[i] = m.copy(
                            x = m.trafficGoalX, y = m.trafficGoalY, z = m.trafficGoalZ,
                            aiState = 0, aiTimer = 45f + Random.nextFloat() * 45f,
                            warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = m.copy(
                            x = m.warpStartX + (m.trafficGoalX - m.warpStartX) * ease,
                            y = m.warpStartY + (m.trafficGoalY - m.warpStartY) * ease,
                            z = m.warpStartZ + (m.trafficGoalZ - m.warpStartZ) * ease,
                            aiTimer = nt,
                            warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
            }
        }

            // 2. Heavily tanked ganker regen & ensure ambient gankers stay on on-grid NPC miners first
            val onGridMiners = miners.filter { it.aiState == 0 && abs(it.x) < 500f }
            val anyMiner = onGridMiners.firstOrNull()
            for (i in entities.indices) {
                val e = entities[i]
                if (e.type == EntityType.PIRATE_RAT && e.isGanker) {
                    var nextTarget = e.npcTargetEntityId
                    if (!nextTarget.isNullOrEmpty() && nextTarget != "DESPAWN" && entities.none { it.id == nextTarget && it.type == EntityType.NPC_MINER && it.aiState != 3 && abs(it.x) < 500f }) {
                        nextTarget = anyMiner?.id ?: "DESPAWN"
                    }
                    entities[i] = e.copy(
                        npcTargetEntityId = nextTarget,
                        shield = min(e.maxShield, e.shield + e.maxShield * 0.012f * dt),
                        armor = min(e.maxArmor, e.armor + e.maxArmor * 0.008f * dt)
                    )
                }
            }

        // 3. Periodic ambient ganking of outer-rim NPC miners (disabled in +0.9/+1.0 starter Core-Sec, much rarer in Core-Sec)
        val sysSecurity = _state.value.currentSystem.security
        if (sysSecurity < 0.9 && onGridMiners.isNotEmpty() && entities.none { it.type == EntityType.PIRATE_RAT && it.isGanker }) {
            ambientGankTimer -= dt
            if (ambientGankTimer <= 0f) {
                ambientGankTimer = computeAmbientGankInterval(sysSecurity)
                val victim = onGridMiners[Random.nextInt(onGridMiners.size)]
                spawnGankSquad(entities, explosions, victim.x, victim.y, victim.z, victim.id)
                minerUnderAttackRewardPending = true
                outLogs.add("[LOCAL] Vex \"Reaper\" Kane: Drop the ore, ${victim.name}, or I will fucking destroy your ship and sell the scraps!" to 0xFFEF4444)
                outLogs.add("[LOCAL] ${victim.name}: MAYDAY! Anyone in local, please help me! Red gank squad just bubbled and scrammed me on the outer rim!" to 0xFFFAAD3F)
            }
        }

        // 3b. Ore Field Spy Ship -> 30s creepy watch + encrypted chat -> warp out -> 30s later gankers warp in & bubble
        tickSpyShipAmbush(entities, explosions, outLogs, dt, shipX, shipY, shipZ)

        // 4. Allied Response Ships & AEGIS Gate Police hunt and destroy non-police hostiles on grid
        val stationEntity = entities.firstOrNull { it.type == EntityType.STATION }
        if (stationWarActive) {
            if (liveState.flightMode == FlightMode.DOCKED || liveState.currentSiteId != stationWarSiteId || stationEntity == null) {
                stationWarActive = false
                stationWarSiteId = null
            } else {
                stationWarReinforceTimer -= dt
                if (stationWarReinforceTimer <= 0f) {
                    stationWarReinforceTimer = 4.5f
                    val polCount = entities.count { it.isPolice && it.hull > 0f }
                    val gankCount = entities.count { it.isGanker && it.hull > 0f }
                    val policeInvolved = polCount > 0
                    if (!policeInvolved && gankCount == 0) {
                        stationWarActive = false
                        stationWarSiteId = null
                    } else if (policeInvolved) {
                        val needPol = polCount < 6 || entities.none { it.isPolice && it.isDreadnought }
                        val needGank = gankCount < 6 || entities.none { it.isGanker && it.isDreadnought }
                        if (needPol || needGank) {
                            val beforeSize = outLogs.size
                            val tmpLogs = spawnStationWarWave(liveState, entities, emptyList(), spawnPolice = needPol, spawnGankers = needGank)
                            for (entry in tmpLogs) outLogs.add(entry.message to entry.colorHex)
                            if (outLogs.size == beforeSize) { /* no-op */ }
                        }
                    }
                }
                val polList = entities.filter { it.isPolice && it.hull > 0f }
                val gankIndices = entities.indices.filter { entities[it].isGanker && entities[it].hull > 0f }
                if (polList.isNotEmpty() && gankIndices.isNotEmpty()) {
                    for (gi in gankIndices) {
                        if (gi >= entities.size) continue
                        val g = entities[gi]
                        val target = polList.minByOrNull { hypot(g.x - it.x, g.z - it.z) } ?: continue
                        val dx = target.x - g.x; val dy = target.y - g.y; val dz = target.z - g.z
                        val dist = sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.01f)
                        var nx = g.x; var ny = g.y; var nz = g.z; var nyaw = g.headingYaw
                        val holdDist = if (g.isDreadnought) 82f else if (target.isDreadnought) 26f else if (g.radius <= 1.0f) 13f else if (g.radius >= 2.0f) 22f else 16f
                        val fireRange = if (g.isDreadnought) 95f else 44f
                        val isMoving = !g.isDreadnought
                        if (isMoving) {
                            val spd = (g.speedMs.coerceAtLeast(155f) / 50f) * dt
                            val dirX = dx / dist; val dirY = dy / dist; val dirZ = dz / dist
                            val orbitSign = if ((g.id.hashCode() and 1) == 0) 1f else -1f
                            val tanX = -dirZ * orbitSign; val tanZ = dirX * orbitSign
                            val radial = if (dist > holdDist + 3f) 0.85f else if (dist < holdDist - 2.5f) -0.45f else 0.0f
                            val tanWeight = if (dist <= holdDist + 10f) 0.90f else 0.25f
                            var vx = dirX * radial + tanX * tanWeight
                            var vz = dirZ * radial + tanZ * tanWeight
                            val vLen = sqrt(vx * vx + vz * vz)
                            if (vLen > 0.01f) { vx /= vLen; vz /= vLen }
                            nx += vx * spd; ny += dirY * spd * 0.35f; nz += vz * spd
                            val desiredYaw = atan2(vx, vz)
                            var yawDiff = desiredYaw - nyaw
                            while (yawDiff > PI.toFloat()) yawDiff -= (PI * 2.0).toFloat()
                            while (yawDiff < -PI.toFloat()) yawDiff += (PI * 2.0).toFloat()
                            nyaw += yawDiff * min(1f, dt * 3.5f)
                        }
                        var cd = g.aiFireCooldown - dt
                        if (cd <= 0f && dist <= fireRange) {
                            cd = if (g.isDreadnought) 1.15f else 0.95f
                            val siegeMult = if (g.isDreadnought) (if (isMoving) 0.65f else 1.60f) else 1.30f
                            beams.add(
                                ActiveBeamVfx(
                                    id = "war_g_${g.id}_$tickCounter",
                                    fromX = nx, fromY = ny, fromZ = nz,
                                    toX = target.x, toY = target.y, toZ = target.z,
                                    r = 1.0f, g = 0.25f, b = 0.18f, width = if (g.isDreadnought) 4.0f else 2.0f, isMining = false, ttl = 0.45f
                                )
                            )
                            applyDamageToRat(entities, target.id, maxOf(75f, g.dps * siegeMult), explosions, lockedIds, damageType = DamageType.THERMAL, armorPen = 0.30f, hitLabel = "ALLY")
                        }
                        if (gi < entities.size && entities[gi].id == g.id) {
                            entities[gi] = g.copy(x = nx, y = ny, z = nz, headingYaw = nyaw, aiFireCooldown = cd)
                        }
                    }
                }
            }
        }
        // Station defensive cannons fire directly on nearby NPC gankers
        if (stationEntity != null && npcMinerBeamTimer <= dt) {
            val nearestGanker = entities
                .filter { it.isGanker && it.hull > 0f }
                .minByOrNull { hypot(stationEntity.x - it.x, stationEntity.z - it.z) }
            if (nearestGanker != null && hypot(stationEntity.x - nearestGanker.x, stationEntity.z - nearestGanker.z) <= 65f) {
                beams.add(
                    ActiveBeamVfx(
                        id = "station_def_gun_$tickCounter",
                        fromX = stationEntity.x, fromY = stationEntity.y + 3f, fromZ = stationEntity.z,
                        toX = nearestGanker.x, toY = nearestGanker.y, toZ = nearestGanker.z,
                        r = 0.22f, g = 0.85f, b = 1.0f, width = 3.8f, isMining = false, ttl = 0.45f
                    )
                )
                applyDamageToRat(entities, nearestGanker.id, 220f, explosions, lockedIds, damageType = DamageType.EM, armorPen = 0.35f, hitLabel = "ALLY")
            }
        }
        val hostiles = entities.filter { (it.type == EntityType.PIRATE_RAT && !it.isPolice) || (it.type == EntityType.WARP_BUBBLE && it.isGanker) }
        val policeIndices = entities.indices.filter { entities[it].type == EntityType.PIRATE_RAT && entities[it].isPolice }
        if (policeIndices.isNotEmpty() && hostiles.isNotEmpty() && liveState.getRegionStanding() >= 0) {
            for (pi in policeIndices) {
                if (pi >= entities.size) continue
                val pol = entities[pi]
                val target = hostiles.firstOrNull { it.type == EntityType.PIRATE_RAT && it.hull > 0f } ?: continue
                val dx = target.x - pol.x
                val dy = target.y - pol.y
                val dz = target.z - pol.z
                val dist = sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.01f)
                var nx = pol.x; var ny = pol.y; var nz = pol.z; var nyaw = pol.headingYaw
                val polOrbitDist = if (pol.isDreadnought) 82f else if (target.isDreadnought) 26f else if (pol.policeRole == "INTERCEPTOR") 13f else if (pol.policeRole == "BATTLECRUISER") 22f else 16f
                val polFireRange = if (pol.isDreadnought) 95f else 42f
                if (!pol.isDreadnought) {
                    val spd = (pol.speedMs.coerceAtLeast(180f) / 50f) * dt
                    val dirX = dx / dist; val dirY = dy / dist; val dirZ = dz / dist
                    val orbitSign = if ((pol.id.hashCode() and 1) == 0) 1f else -1f
                    val tanX = -dirZ * orbitSign; val tanZ = dirX * orbitSign
                    val radial = if (dist > polOrbitDist + 3f) 0.85f else if (dist < polOrbitDist - 2.5f) -0.45f else 0.0f
                    val tanWeight = if (dist <= polOrbitDist + 10f) 0.90f else 0.25f
                    var vx = dirX * radial + tanX * tanWeight
                    var vz = dirZ * radial + tanZ * tanWeight
                    val vLen = sqrt(vx * vx + vz * vz)
                    if (vLen > 0.01f) { vx /= vLen; vz /= vLen }
                    nx += vx * spd; ny += dirY * spd * 0.35f; nz += vz * spd
                    val desiredYaw = atan2(vx, vz)
                    var yawDiff = desiredYaw - nyaw
                    while (yawDiff > PI.toFloat()) yawDiff -= (PI * 2.0).toFloat()
                    while (yawDiff < -PI.toFloat()) yawDiff += (PI * 2.0).toFloat()
                    nyaw += yawDiff * min(1f, dt * 3.5f)
                }
                var cd = pol.aiFireCooldown - dt
                if (cd <= 0f && dist <= polFireRange) {
                    cd = if (pol.isDreadnought) 1.15f else 0.9f
                    val siegeMult = if (pol.isDreadnought) 1.60f else 1.40f
                    beams.add(
                        ActiveBeamVfx(
                            id = "pol_${pol.id}_${tickCounter}",
                            fromX = nx, fromY = ny, fromZ = nz,
                            toX = target.x, toY = target.y, toZ = target.z,
                            r = 0.22f, g = 0.72f, b = 1.0f, width = if (pol.isDreadnought) 4.0f else 2.2f, isMining = false, ttl = 0.42f
                        )
                    )
                    applyDamageToRat(entities, target.id, maxOf(85f, pol.dps * siegeMult), explosions, lockedIds, damageType = DamageType.EM, armorPen = 0.35f, hitLabel = "ALLY")
                }
                if (pi < entities.size && entities[pi].id == pol.id) {
                    entities[pi] = pol.copy(x = nx, y = ny, z = nz, headingYaw = nyaw, aiFireCooldown = cd)
                }
            }
        }
        if (allyHelpActive) {
            if (hostiles.isEmpty()) {
                allyHelpActive = false
                allyReinforceWavesSpawned = 0
            } else {
                allyReinforceTimer -= dt
                if (allyReinforceTimer <= 0f && entities.count { it.type == EntityType.NPC_ALLY } < 10) {
                    allyReinforceWavesSpawned++
                    val waveSize = 2 + Random.nextInt(2) // 2-3 ships per reinforcement team
                    spawnAlliedHelp(entities, explosions, shipX, shipY, shipZ, waveSize)
                    outLogs.add("[LOCAL] Defense Fleet Reinforcements: Team #$allyReinforceWavesSpawned ($waveSize ships) warping in to assist!" to 0xFF22C55E)
                    allyReinforceTimer = 5.5f
                }
            }
        }

        // Wingman escort & combat support (warps in right AFTER player arrives, orbits naturally nearby!)
        if (liveState.wingmanHired && liveState.flightMode != FlightMode.DOCKED && liveState.flightMode != FlightMode.WARPING && liveState.flightMode != FlightMode.JUMPING) {
            if (wingmanMoonScoutTimer > 0f) {
                wingmanMoonScoutTimer -= dt
                if (wingmanMoonScoutTimer <= 0f) {
                    wingmanWarpDelay = 0.2f
                    outLogs.add("[LOCAL] ${liveState.wingmanName} (Wingman): Back from moon recon — orbital grid looks clear." to 0xFF22C55E)
                }
            } else {
            if (wingmanLastSiteId != liveState.currentSiteId) {
                wingmanLastSiteId = liveState.currentSiteId
                wingmanWarpDelay = 1.6f
                wingmanTargetRockId = null
                entities.removeAll { it.isWingman }
            }
            val wmIdx = entities.indexOfFirst { it.isWingman }
            val gunSkill = liveState.skillLevels[SkillType.GUNNERY] ?: 0
            val wmDps = (38.0 * liveState.wingmanBonusMultiplier * (1.0 + gunSkill * 0.14)).toFloat()
            if (wmIdx < 0) {
                wingmanWarpDelay -= dt
                if (wingmanWarpDelay <= 0f) {
                    val gx = shipX + 14f; val gy = shipY + 1.5f; val gz = shipZ - 10f
                    val wmShip = SpaceEntity(
                        id = "wingman_ship",
                        name = "${liveState.wingmanName} (Wingman)",
                        type = EntityType.NPC_ALLY,
                        isWingman = true,
                        shipShapeId = liveState.activeShip.hullShapeId,
                        x = gx, y = gy, z = gz,
                        radius = if (liveState.activeShip.hullShapeId >= 5) 2.4f else 1.1f,
                        shield = liveState.maxShield, maxShield = liveState.maxShield,
                        armor = liveState.maxArmor, maxArmor = liveState.maxArmor,
                        hull = liveState.maxHull, maxHull = liveState.maxHull,
                        dps = wmDps,
                        speedMs = liveState.activeShip.maxSpeedMs.coerceAtLeast(190f)
                    )
                    val backX = -sin(liveState.shipYaw)
                    val backZ = -cos(liveState.shipYaw)
                    val sxW = gx + backX * 165f; val syW = gy + 3f; val szW = gz + backZ * 165f
                    npcWarpInSfxCounter++
                    entities.add(
                        wmShip.copy(
                            x = sxW, y = syW, z = szW,
                            warpStartX = sxW, warpStartY = syW, warpStartZ = szW,
                            trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                            headingYaw = liveState.shipYaw,
                            aiState = 4, aiTimer = 0f, warpDuration = 1.9f, warpVisualProgress = 0.01f
                        )
                    )
                }
            } else {
                val wm = entities[wmIdx]
                if (wm.aiState == 4) {
                    val nt = wm.aiTimer + dt
                    val u = (nt / wm.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val inv = 1f - u; val ease = 1f - inv * inv * inv
                    val wx = wm.warpStartX + (wm.trafficGoalX - wm.warpStartX) * ease
                    val wy = wm.warpStartY + (wm.trafficGoalY - wm.warpStartY) * ease
                    val wz = wm.warpStartZ + (wm.trafficGoalZ - wm.warpStartZ) * ease
                    entities[wmIdx] = if (u >= 1f) wm.copy(x = wm.trafficGoalX, y = wm.trafficGoalY, z = wm.trafficGoalZ, aiState = 0, warpVisualProgress = 0f)
                    else wm.copy(x = wx, y = wy, z = wz, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat()))
                } else {
                    val orbitDist = when {
                        wingmanKeepDistanceMode -> 36f
                        wingmanFollowMode -> 10f
                        wingmanScatterMode -> 28f
                        else -> 18f
                    }
                    val dx = shipX - wm.x; val dy = shipY - wm.y; val dz = shipZ - wm.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.01f)
                    val dirX = dx / dist; val dirY = dy / dist; val dirZ = dz / dist
                    val tanX = -dirZ; val tanZ = dirX
                    val radial = if (dist > orbitDist + 6f) 0.85f else if (dist < orbitDist - 4f) -0.45f else 0.0f
                    val tanWeight = if (dist <= orbitDist + 14f) 0.85f else 0.25f
                    var vx = dirX * radial + tanX * tanWeight
                    var vz = dirZ * radial + tanZ * tanWeight
                    val vLen = sqrt(vx * vx + vz * vz)
                    if (vLen > 0.01f) { vx /= vLen; vz /= vLen }
                    val spd = (wm.speedMs.coerceAtLeast(180f) / 48f) * dt
                    val nx = wm.x + vx * spd; val ny = wm.y + dirY * spd * 0.35f; val nz = wm.z + vz * spd
                    val desiredYaw = atan2(vx, vz)
                    var yawDiff = desiredYaw - wm.headingYaw
                    while (yawDiff > PI.toFloat()) yawDiff -= (PI * 2.0).toFloat()
                    while (yawDiff < -PI.toFloat()) yawDiff += (PI * 2.0).toFloat()
                    val nyaw = wm.headingYaw + yawDiff * min(1f, dt * 3.5f)
                    var cd = wm.aiFireCooldown - dt
                    // Self-sufficient active tank: Wingman runs her own Shield Booster & Armor Repairer when damaged
                    var curShield = wm.shield
                    var curArmor = wm.armor
                    wingmanRepairTimer -= dt
                    if (wingmanRepairTimer <= 0f) {
                        wingmanRepairTimer = 2.2f
                        if (curShield < liveState.maxShield * 0.85f) curShield = (curShield + liveState.maxShield * 0.18f).coerceAtMost(liveState.maxShield)
                        if (curArmor < liveState.maxArmor * 0.90f) curArmor = (curArmor + liveState.maxArmor * 0.14f).coerceAtMost(liveState.maxArmor)
                    }
                    wingmanDroneTimer -= dt
                    val wmDroneCount = liveState.activeShip.droneBandwidth

                    if (!wingmanPassiveMode && liveState.gateCloakRemainingSec <= 0f && cd <= 0f) {
                        val hostiles = entities.filter { it.type == EntityType.PIRATE_RAT && !it.isPolice && it.hull > 0f }
                        val playerPrimary = liveState.selectedEntityId ?: liveState.lockedEntityIds.firstOrNull()
                        val hostile = (if (!wingmanScatterMode && playerPrimary != null) hostiles.firstOrNull { it.id == playerPrimary } else null)
                            ?: (if (wingmanScatterMode && playerPrimary != null) hostiles.firstOrNull { it.id != playerPrimary } else null)
                            ?: hostiles.minByOrNull { hypot(nx - it.x, nz - it.z) }
                        if (hostile != null && hypot(nx - hostile.x, nz - hostile.z) <= 44f) {
                            cd = 1.05f
                            beams.add(
                                ActiveBeamVfx(
                                    id = "wingman_atk_$tickCounter",
                                    fromX = nx, fromY = ny, fromZ = nz,
                                    toX = hostile.x, toY = hostile.y, toZ = hostile.z,
                                    r = 0.18f, g = 0.92f, b = 0.55f, width = 2.2f, isMining = false, ttl = 0.40f
                                )
                            )
                            applyDamageToRat(entities, hostile.id, wmDps, explosions, lockedIds, damageType = DamageType.THERMAL, armorPen = 0.25f, hitLabel = "ALLY")
                        }
                    }
                    // Wingman's active drones attack hostiles or mine nearby asteroids just like player drones!
                    if (wmDroneCount > 0 && wingmanDroneTimer <= 0f && liveState.gateCloakRemainingSec <= 0f) {
                        val hostiles = if (!wingmanPassiveMode) entities.filter { it.type == EntityType.PIRATE_RAT && !it.isPolice && it.hull > 0f } else emptyList()
                        val hostile = hostiles.minByOrNull { hypot(nx - it.x, nz - it.z) }
                        if (hostile != null && hypot(nx - hostile.x, nz - hostile.z) <= 48f) {
                            wingmanDroneTimer = 1.75f
                            val droneMult = 1.0 + (liveState.skillLevels[SkillType.DRONE_OPS] ?: 0) * 0.12
                            val droneDps = (16.0 * wmDroneCount * droneMult * liveState.wingmanBonusMultiplier).toFloat()
                            for (di in 0 until wmDroneCount) {
                                beams.add(
                                    ActiveBeamVfx(
                                        id = "wm_drone_atk_${di}_$tickCounter",
                                        fromX = nx, fromY = ny, fromZ = nz,
                                        toX = hostile.x, toY = hostile.y, toZ = hostile.z,
                                        r = 1.00f, g = 0.72f, b = 0.24f, width = 1.1f, isMining = false, ttl = 0.45f
                                    )
                                )
                            }
                            applyDamageToRat(entities, hostile.id, droneDps, explosions, lockedIds, damageType = DamageType.KINETIC, armorPen = 0.22f, hitLabel = "ALLY")
                        } else if (!wingmanFollowMode && !wingmanKeepDistanceMode) {
                            val rock = entities.filter { it.type == EntityType.ASTEROID && it.remainingUnits > 0 && hypot(nx - it.x, nz - it.z) <= 38f }
                                .minByOrNull { hypot(nx - it.x, nz - it.z) }
                            if (rock != null) {
                                wingmanDroneTimer = 2.0f
                                for (di in 0 until wmDroneCount) {
                                    beams.add(
                                        ActiveBeamVfx(
                                            id = "wm_drone_mine_${di}_$tickCounter",
                                            fromX = nx, fromY = ny, fromZ = nz,
                                            toX = rock.x, toY = rock.y, toZ = rock.z,
                                            r = 1.00f, g = 0.78f, b = 0.28f, width = 1.0f, isMining = true, ttl = 0.55f
                                        )
                                    )
                                }
                            }
                        }
                    }
                    if (wmIdx < entities.size && entities[wmIdx].isWingman) {
                        entities[wmIdx] = wm.copy(
                            shipShapeId = liveState.activeShip.hullShapeId,
                            shield = curShield, armor = curArmor,
                            maxShield = liveState.maxShield, maxArmor = liveState.maxArmor, maxHull = liveState.maxHull,
                            dps = wmDps, x = nx, y = ny, z = nz, headingYaw = nyaw, aiFireCooldown = cd
                        )
                    }
                }
            }
            }
        }
        // Ship-to-ship separation so ships never pile up in one clump
        val shipIdxList = entities.indices.filter {
            val t = entities[it].type
            t == EntityType.PIRATE_RAT || t == EntityType.NPC_MINER || t == EntityType.NPC_ALLY
        }
        for (aPos in shipIdxList.indices) {
            val ia = shipIdxList[aPos]
            for (bPos in aPos + 1 until shipIdxList.size) {
                val ib = shipIdxList[bPos]
                val a = entities[ia]
                val b = entities[ib]
                val minSep = a.radius.coerceAtLeast(0.8f) + b.radius.coerceAtLeast(0.8f) + if (a.isDreadnought || b.isDreadnought) 8.0f else 3.8f
                val dx = b.x - a.x; val dy = b.y - a.y; val dz = b.z - a.z
                val d2 = dx * dx + dy * dy + dz * dz
                if (d2 < minSep * minSep) {
                    val d = sqrt(d2).coerceAtLeast(0.01f)
                    val overlap = (minSep - d) * 0.55f
                    val nx = dx / d; val ny = dy / d; val nz = dz / d
                    if (!a.isDreadnought) entities[ia] = a.copy(x = a.x - nx * overlap, y = a.y - ny * overlap * 0.3f, z = a.z - nz * overlap)
                    if (!b.isDreadnought) entities[ib] = b.copy(x = b.x + nx * overlap, y = b.y + ny * overlap * 0.3f, z = b.z + nz * overlap)
                }
            }
        }
        val allyIndices = entities.indices.filter { entities[it].type == EntityType.NPC_ALLY && !entities[it].isWingman }
        if (allyIndices.isNotEmpty()) {
            if (hostiles.isEmpty()) {
                allyCleanupTimer += dt
                if (allyCleanupTimer >= 6f) {
                    entities.removeAll { it.type == EntityType.NPC_ALLY && !it.isWingman }
                    outLogs.add("[LOCAL] Cmdr. Vance (Defense Fleet): Hostiles eliminated. Defense wing warping back to Starport. Fly safe!" to 0xFF22C55E)
                }
            } else {
                allyCleanupTimer = 0f
                for (ai in allyIndices) {
                    if (ai >= entities.size) continue
                    val ally = entities[ai]
                    if (ally.aiState == 4) { // WarpingIn deceleration
                        val nt = ally.aiTimer + dt
                        val u = (nt / ally.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                        val inv = 1f - u
                        val ease = 1f - inv * inv * inv
                        val wx = ally.warpStartX + (ally.trafficGoalX - ally.warpStartX) * ease
                        val wy = ally.warpStartY + (ally.trafficGoalY - ally.warpStartY) * ease
                        val wz = ally.warpStartZ + (ally.trafficGoalZ - ally.warpStartZ) * ease
                        entities[ai] = if (u >= 1f) {
                            ally.copy(x = ally.trafficGoalX, y = ally.trafficGoalY, z = ally.trafficGoalZ, aiState = 0, aiTimer = 0f, warpVisualProgress = 0f)
                        } else {
                            ally.copy(x = wx, y = wy, z = wz, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat()))
                        }
                        continue
                    }
                    val target = hostiles.minByOrNull { dist3d(ally.x, ally.y, ally.z, it.x, it.y, it.z) } ?: continue
                    val dx = target.x - ally.x
                    val dy = target.y - ally.y
                    val dz = target.z - ally.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz).coerceAtLeast(0.01f)
                    var nx = ally.x; var ny = ally.y; var nz = ally.z; var nyaw = ally.headingYaw
                    val allyOrbitDist = if (target.isDreadnought) 26f else 15f
                    val spd = (ally.speedMs.coerceAtLeast(160f) / 50f) * dt
                    val dirX = dx / dist; val dirY = dy / dist; val dirZ = dz / dist
                    val orbitSign = if ((ally.id.hashCode() and 1) == 0) 1f else -1f
                    val tanX = -dirZ * orbitSign; val tanZ = dirX * orbitSign
                    val radial = if (dist > allyOrbitDist + 3f) 0.85f else if (dist < allyOrbitDist - 2.5f) -0.45f else 0.0f
                    val tanWeight = if (dist <= allyOrbitDist + 10f) 0.90f else 0.25f
                    var vx = dirX * radial + tanX * tanWeight
                    var vz = dirZ * radial + tanZ * tanWeight
                    val vLen = sqrt(vx * vx + vz * vz)
                    if (vLen > 0.01f) { vx /= vLen; vz /= vLen }
                    nx += vx * spd; ny += dirY * spd * 0.35f; nz += vz * spd
                    val desiredYaw = atan2(vx, vz)
                    var yawDiff = desiredYaw - nyaw
                    while (yawDiff > PI.toFloat()) yawDiff -= (PI * 2.0).toFloat()
                    while (yawDiff < -PI.toFloat()) yawDiff += (PI * 2.0).toFloat()
                    nyaw += yawDiff * min(1f, dt * 3.5f)
                    var cd = ally.aiFireCooldown - dt
                    if (cd <= 0f && dist <= ally.attackRangeKm) {
                        cd = 0.85f
                        beams.add(
                            ActiveBeamVfx(
                                id = "ally_${ally.id}_${tickCounter}",
                                fromX = nx, fromY = ny, fromZ = nz,
                                toX = target.x, toY = target.y, toZ = target.z,
                                r = 0.18f, g = 0.95f, b = 0.62f, width = 2.4f, isMining = false, ttl = 0.40f
                            )
                        )
                        if (target.type == EntityType.PIRATE_RAT) {
                            applyDamageToRat(entities, target.id, ally.dps * 0.85f, explosions, lockedIds, damageType = DamageType.EM, armorPen = 0.45f, hitLabel = "ALLY")
                        } else {
                            val tidx = entities.indexOfFirst { it.id == target.id }
                            if (tidx >= 0) {
                                val nh = (entities[tidx].hull - ally.dps * 0.85f).coerceAtLeast(0f)
                                if (nh <= 0f) {
                                    explosions.add(ExplosionVfx(target.x, target.y, target.z, 5f, 0.85f, 0.25f, 0.95f, 0f, 1.0f))
                                    entities.removeAt(tidx)
                                } else {
                                    entities[tidx] = entities[tidx].copy(hull = nh)
                                }
                            }
                        }
                    }
                    val curIdx = entities.indexOfFirst { it.id == ally.id }
                    if (curIdx >= 0) {
                        entities[curIdx] = entities[curIdx].copy(x = nx, y = ny, z = nz, headingYaw = nyaw, aiFireCooldown = cd)
                    }
                }
            }
        }
        tickCitadelTraffic(entities, explosions, outLogs, dt)
        tickStargateTraffic(entities, explosions, dt)
        return outLogs
    }

    private fun spawnInitialStargateTraffic(list: MutableList<SpaceEntity>) {
        val gx = 0f
        val gz = -12f
        val names = arrayOf(
            "Trade Hauler 'Valkyrie'", "Courier 'Zephyr'", "Bulk Freighter 'Helios'",
            "Shuttle 'Orion'", "Escort Transport 'Aegis'"
        )
        for (i in 0 until 2) {
            val ang = if (i == 0) 0.65f else -2.15f
            val arrivalDist = 36f + i * 8f
            val sx = gx + cos(ang) * 155f
            val sy = if (i == 0) 3.5f else -2.5f
            val sz = gz + sin(ang) * 155f
            val tx = gx + cos(ang) * arrivalDist
            val ty = sy * 0.4f
            val tz = gz + sin(ang) * arrivalDist
            val isFreighter = i == 0
            list.add(
                SpaceEntity(
                    id = "npc_gate_in_$i",
                    name = names[i],
                    type = EntityType.NPC_TRAFFIC,
                    x = sx, y = sy, z = sz,
                    warpStartX = sx, warpStartY = sy, warpStartZ = sz,
                    trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                    radius = if (isFreighter) 2.8f else 1.35f,
                    shipShapeId = if (isFreighter) 7 else 2,
                    speedMs = if (isFreighter) 58f else 140f,
                    headingYaw = atan2(tx - sx, tz - sz),
                    aiState = 4,
                    aiTimer = 0f,
                    warpDuration = 2.4f + i * 0.5f,
                    seed = i * 2.3f
                )
            )
        }
        for (i in 0 until 2) {
            val outAng = if (i == 0) -0.9f else 1.9f
            val sx = gx + cos(outAng) * (9f + i * 5f)
            val sy = if (i == 0) 1.8f else -2.0f
            val sz = gz + sin(outAng) * (9f + i * 5f)
            val tx = gx + cos(outAng) * 44f
            val ty = sy * 1.4f
            val tz = gz + sin(outAng) * 44f
            list.add(
                SpaceEntity(
                    id = "npc_gate_out_$i",
                    name = names[2 + i],
                    type = EntityType.NPC_TRAFFIC,
                    x = sx, y = sy, z = sz,
                    trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                    radius = 1.45f,
                    shipShapeId = if (i == 0) 4 else 0,
                    speedMs = 135f,
                    headingYaw = atan2(tx - sx, tz - sz),
                    aiState = 1,
                    aiTimer = 0f,
                    seed = 5.1f + i * 1.7f
                )
            )
        }
    }

    private fun tickStargateTraffic(
        entities: MutableList<SpaceEntity>,
        explosions: MutableList<ExplosionVfx>,
        dt: Float
    ) {
        val gate = entities.firstOrNull { it.type == EntityType.STARGATE } ?: return
        val gx = gate.x; val gy = gate.y; val gz = gate.z
        for (i in entities.indices) {
            val ship = entities[i]
            if (ship.type != EntityType.NPC_TRAFFIC) continue
            val nSeed = ship.seed + dt
            val worldSpd = (ship.speedMs / 52f) * dt
            when (ship.aiState) {
                1 -> {
                    val dx = ship.trafficGoalX - ship.x
                    val dy = ship.trafficGoalY - ship.y
                    val dz = ship.trafficGoalZ - ship.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz)
                    if (dist < 3.0f) {
                        val outAng = atan2(ship.z - gz, ship.x - gx)
                        val tx = gx + cos(outAng) * 165f
                        val ty = ship.y + (Random.nextFloat() - 0.5f) * 10f
                        val tz = gz + sin(outAng) * 165f
                        npcWarpOutSfxCounter++
                        entities[i] = ship.copy(
                            warpStartX = ship.x, warpStartY = ship.y, warpStartZ = ship.z,
                            trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                            headingYaw = atan2(tx - ship.x, tz - ship.z),
                            seed = nSeed, aiState = 5, aiTimer = 0f, warpDuration = 1.9f, warpVisualProgress = 0f
                        )
                    } else {
                        val desiredYaw = atan2(dx, dz)
                        val nyaw = normalizeAngle(ship.headingYaw + normalizeAngle(desiredYaw - ship.headingYaw) * (dt * 2.5f).coerceIn(0f, 1f))
                        entities[i] = ship.copy(
                            x = ship.x + (dx / dist) * worldSpd,
                            y = ship.y + (dy / dist) * worldSpd * 0.6f,
                            z = ship.z + (dz / dist) * worldSpd,
                            headingYaw = nyaw, seed = nSeed, warpVisualProgress = 0f
                        )
                    }
                }
                2 -> {
                    val dx = gx - ship.x; val dy = gy - ship.y; val dz = gz - ship.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz)
                    if (dist < 6.5f) {
                        explosions.add(ExplosionVfx(gx, gy, gz, 5.2f, 0.24f, 0.84f, 1.0f, 0f, 0.95f))
                        entities[i] = ship.copy(x = gx + 9999f, seed = nSeed, aiState = 3, aiTimer = 4.0f + Random.nextFloat() * 6.0f, warpVisualProgress = 0f)
                    } else {
                        val slowFactor = if (dist < 14f) (dist / 14f).coerceIn(0.35f, 1f) else 1f
                        val desiredYaw = atan2(dx, dz)
                        val nyaw = normalizeAngle(ship.headingYaw + normalizeAngle(desiredYaw - ship.headingYaw) * (dt * 2.5f).coerceIn(0f, 1f))
                        entities[i] = ship.copy(
                            x = ship.x + (dx / dist) * worldSpd * slowFactor,
                            y = ship.y + (dy / dist) * worldSpd * slowFactor * 0.6f,
                            z = ship.z + (dz / dist) * worldSpd * slowFactor,
                            headingYaw = nyaw, seed = nSeed, warpVisualProgress = 0f
                        )
                    }
                }
                3 -> {
                    val nt = ship.aiTimer - dt
                    if (nt <= 0f) {
                        if (Random.nextFloat() < 0.55f) {
                            val inAng = Random.nextFloat() * (PI * 2.0).toFloat()
                            val arrDist = 36f + Random.nextFloat() * 12f
                            val sx = gx + cos(inAng) * 165f
                            val sy = (Random.nextFloat() - 0.5f) * 10f
                            val sz = gz + sin(inAng) * 165f
                            val tx = gx + cos(inAng) * arrDist
                            val ty = sy * 0.4f
                            val tz = gz + sin(inAng) * arrDist
                            npcWarpInSfxCounter++
                            entities[i] = ship.copy(
                                x = sx, y = sy, z = sz,
                                warpStartX = sx, warpStartY = sy, warpStartZ = sz,
                                trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                                headingYaw = atan2(tx - sx, tz - sz),
                                seed = nSeed, aiState = 4, aiTimer = 0f, warpDuration = 2.3f, warpVisualProgress = 0f
                            )
                        } else {
                            val outAng = Random.nextFloat() * (PI * 2.0).toFloat()
                            val sx = gx + cos(outAng) * 8f
                            val sy = (Random.nextFloat() - 0.5f) * 3f
                            val sz = gz + sin(outAng) * 8f
                            val tx = gx + cos(outAng) * 44f
                            val ty = sy * 1.4f
                            val tz = gz + sin(outAng) * 44f
                            explosions.add(ExplosionVfx(gx, gy, gz, 4.8f, 0.24f, 0.84f, 1.0f, 0f, 0.95f))
                            entities[i] = ship.copy(
                                x = sx, y = sy, z = sz,
                                trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                                headingYaw = atan2(tx - sx, tz - sz),
                                seed = nSeed, aiState = 1, warpVisualProgress = 0f
                            )
                        }
                    } else {
                        entities[i] = ship.copy(seed = nSeed, aiTimer = nt, warpVisualProgress = 0f)
                    }
                }
                4 -> {
                    val nt = ship.aiTimer + dt
                    val u = (nt / ship.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val inv = 1f - u
                    val ease = 1f - inv * inv * inv
                    if (u >= 1f) {
                        entities[i] = ship.copy(
                            x = ship.trafficGoalX, y = ship.trafficGoalY, z = ship.trafficGoalZ,
                            seed = nSeed, aiState = 2, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = ship.copy(
                            x = ship.warpStartX + (ship.trafficGoalX - ship.warpStartX) * ease,
                            y = ship.warpStartY + (ship.trafficGoalY - ship.warpStartY) * ease,
                            z = ship.warpStartZ + (ship.trafficGoalZ - ship.warpStartZ) * ease,
                            seed = nSeed, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
                5 -> {
                    val nt = ship.aiTimer + dt
                    val u = (nt / ship.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val ease = u * u * u
                    if (u >= 1f) {
                        entities[i] = ship.copy(
                            x = gx + 9999f, seed = nSeed, aiState = 3,
                            aiTimer = 4.0f + Random.nextFloat() * 6.0f, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = ship.copy(
                            x = ship.warpStartX + (ship.trafficGoalX - ship.warpStartX) * ease,
                            y = ship.warpStartY + (ship.trafficGoalY - ship.warpStartY) * ease,
                            z = ship.warpStartZ + (ship.trafficGoalZ - ship.warpStartZ) * ease,
                            seed = nSeed, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
            }
        }
    }

    private fun spawnInitialCitadelTraffic(list: MutableList<SpaceEntity>, citadelRadius: Float) {
        val cx = 0f
        val cz = -12f
        val freighterNames = arrayOf("Bulk Freighter 'Borealis'", "Heavy Hauler 'Aegis'", "Orbital Freighter 'Titan-IV'")
        val civilianNames = arrayOf("Courier 'Vega'", "Shuttle 'Lyra'", "Trade Barge 'Onyx'", "Hauler 'Kestrel'", "Transport 'Nova'")

        // 3 ships docked outside in tether berths (including 1 massive Titan Freighter with Space-Time Rift Jump Drive)
        for (i in 0 until 3) {
            val isTitan = i == 0
            val ang = if (isTitan) -0.55f else (-0.75f + i * 1.15f)
            val dist = citadelRadius + if (isTitan) 17.5f else 9.5f + i * 2.0f
            val bx = cx + cos(ang) * dist
            val by = if (isTitan) 1.2f else (i - 1) * 2.0f
            val bz = cz + sin(ang) * dist
            list.add(
                SpaceEntity(
                    id = "npc_traffic_dock_$i",
                    name = if (isTitan) "Titan Freighter 'Aurelia Prime'" else civilianNames[i % civilianNames.size],
                    type = EntityType.NPC_TRAFFIC,
                    x = bx, y = by, z = bz,
                    trafficGoalX = bx, trafficGoalY = by, trafficGoalZ = bz,
                    radius = if (isTitan) 4.4f else 1.3f,
                    shipShapeId = if (isTitan) 7 else if (i == 1) 2 else 4,
                    speedMs = if (isTitan) 42f else 125f,
                    headingYaw = ang + (PI * 0.5).toFloat(),
                    isTitanFreighter = isTitan,
                    isTethered = true,
                    aiState = 0, // DockedOutside (tethered)
                    aiTimer = if (isTitan) 16f else (28f + i * 14f),
                    seed = i * 1.7f
                )
            )
        }

        // 2 ships flying out of the citadel bay (1 massive freighter + 1 shuttle)
        for (i in 0 until 2) {
            val isFreighter = i == 0
            val outAng = if (i == 0) 0.55f else 2.35f
            val startDist = citadelRadius + 4.5f + i * 5f
            val sx = cx + cos(outAng) * startDist
            val sy = if (isFreighter) -1.6f else 2.0f
            val sz = cz + sin(outAng) * startDist
            val gx = cx + cos(outAng) * 48f
            val gy = sy * 1.3f
            val gz = cz + sin(outAng) * 48f
            list.add(
                SpaceEntity(
                    id = "npc_traffic_out_$i",
                    name = if (isFreighter) freighterNames[1] else civilianNames[2 + i],
                    type = EntityType.NPC_TRAFFIC,
                    x = sx, y = sy, z = sz,
                    trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                    radius = if (isFreighter) 3.0f else 1.2f,
                    shipShapeId = if (isFreighter) 7 else 0,
                    speedMs = if (isFreighter) 52f else 145f,
                    headingYaw = atan2(gx - sx, gz - sz),
                    aiState = 1, // FlyingOut
                    aiTimer = 0f,
                    seed = 4.2f + i * 2.1f
                )
            )
        }

        // 2 ships flying in toward the citadel to dock
        for (i in 0 until 2) {
            val inAng = if (i == 0) -2.2f else 1.45f
            val startDist = 34f + i * 9f
            val sx = cx + cos(inAng) * startDist
            val sy = if (i == 0) 2.6f else -2.2f
            val sz = cz + sin(inAng) * startDist
            val gx = cx + cos(inAng) * (citadelRadius + 2.5f)
            val gy = 0.5f
            val gz = cz + sin(inAng) * (citadelRadius + 2.5f)
            list.add(
                SpaceEntity(
                    id = "npc_traffic_in_$i",
                    name = civilianNames[(i + 3) % civilianNames.size],
                    type = EntityType.NPC_TRAFFIC,
                    x = sx, y = sy, z = sz,
                    trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                    radius = 1.4f,
                    shipShapeId = if (i == 0) 1 else 5,
                    speedMs = 135f,
                    headingYaw = atan2(gx - sx, gz - sz),
                    aiState = 2, // FlyingIn
                    aiTimer = 0f,
                    seed = 8.1f + i * 1.9f
                )
            )
        }

        // 1 massive freighter scheduled to warp in shortly
        list.add(
            SpaceEntity(
                id = "npc_traffic_warp_0",
                name = freighterNames[2],
                type = EntityType.NPC_TRAFFIC,
                x = cx + 9999f, y = 2.2f, z = cz + 26f,
                trafficGoalX = cx + citadelRadius + 4f, trafficGoalY = 0.5f, trafficGoalZ = cz + 4f,
                radius = 3.05f,
                shipShapeId = 7,
                speedMs = 50f,
                headingYaw = -2.0f,
                aiState = 3, // WarpingIn
                aiTimer = 3.5f,
                seed = 12.4f
            )
        )
    }

    private fun tickCitadelTraffic(
        entities: MutableList<SpaceEntity>,
        explosions: MutableList<ExplosionVfx>,
        outLogs: MutableList<Pair<String, Long>>,
        dt: Float
    ) {
        val citadel = entities.firstOrNull { it.type == EntityType.STATION } ?: return
        val cx = citadel.x
        val cz = citadel.z
        val cr = citadel.radius

        for (i in entities.indices) {
            val ship = entities[i]
            if (ship.type != EntityType.NPC_TRAFFIC) continue
            val nSeed = ship.seed + dt
            val worldSpd = (ship.speedMs / 52f) * dt

            if (ship.isTitanFreighter) {
                when (ship.aiState) {
                    0 -> {
                        val ny = ship.trafficGoalY + sin(nSeed * 0.7f) * 0.28f
                        val nt = ship.aiTimer - dt
                        if (nt <= 0f) {
                            outLogs.add("[LOCAL] ${ship.name}: Opening Space-Time Rift â€” jumping high-value convoy to tethered berth in neighboring system." to 0xFF38BDF8)
                            entities[i] = ship.copy(y = ny, seed = nSeed, isTethered = true, aiState = 6, riftPhase = 0.01f)
                        } else {
                            entities[i] = ship.copy(y = ny, seed = nSeed, isTethered = true, riftPhase = 0f, aiTimer = nt)
                        }
                    }
                    6 -> {
                        val prevPhase = ship.riftPhase
                        val nextPhase = prevPhase + dt
                        if (prevPhase < 2.4f && nextPhase >= 2.4f) {
                            npcWarpOutSfxCounter++
                        }
                        if (nextPhase >= 4.2f) {
                            entities[i] = ship.copy(
                                x = cx + 9999f, seed = nSeed, isTethered = true,
                                aiState = 3, riftPhase = 0f,
                                aiTimer = 24f + Random.nextFloat() * 14f
                            )
                        } else {
                            entities[i] = ship.copy(seed = nSeed, isTethered = true, riftPhase = nextPhase)
                        }
                    }
                    3 -> {
                        val nt = ship.aiTimer - dt
                        if (nt <= 0f) {
                            explosions.add(ExplosionVfx(ship.trafficGoalX, ship.trafficGoalY, ship.trafficGoalZ, 9.0f, 0.32f, 0.86f, 1.0f, 0f, 1.1f))
                            npcWarpInSfxCounter++
                            entities[i] = ship.copy(
                                x = ship.trafficGoalX, y = ship.trafficGoalY, z = ship.trafficGoalZ,
                                seed = nSeed, isTethered = true, aiState = 0, riftPhase = 0f,
                                aiTimer = 30f + Random.nextFloat() * 18f
                            )
                        } else {
                            entities[i] = ship.copy(seed = nSeed, aiTimer = nt)
                        }
                    }
                }
                continue
            }

            when (ship.aiState) {
                0 -> { // DockedOutside (tethered)
                    val ny = ship.trafficGoalY + sin(nSeed * 0.9f) * 0.35f
                    val nt = ship.aiTimer - dt
                    if (nt <= 0f) {
                        val outAng = atan2(ship.z - cz, ship.x - cx) + (Random.nextFloat() - 0.5f) * 0.6f
                        val distOut = 46f + Random.nextFloat() * 12f
                        entities[i] = ship.copy(
                            y = ny, seed = nSeed, isTethered = false, aiState = 1, warpVisualProgress = 0f,
                            trafficGoalX = cx + cos(outAng) * distOut,
                            trafficGoalY = (Random.nextFloat() - 0.5f) * 6f,
                            trafficGoalZ = cz + sin(outAng) * distOut
                        )
                    } else {
                        entities[i] = ship.copy(y = ny, seed = nSeed, isTethered = true, aiTimer = nt, warpVisualProgress = 0f)
                    }
                }
                1 -> { // FlyingOut -> WarpOut at perimeter
                    val dx = ship.trafficGoalX - ship.x
                    val dy = ship.trafficGoalY - ship.y
                    val dz = ship.trafficGoalZ - ship.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz)
                    if (dist < 2.8f) {
                        val outAng = atan2(ship.z - cz, ship.x - cx)
                        val tx = cx + cos(outAng) * 165f
                        val ty = ship.y + (Random.nextFloat() - 0.5f) * 10f
                        val tz = cz + sin(outAng) * 165f
                        npcWarpOutSfxCounter++
                        entities[i] = ship.copy(
                            warpStartX = ship.x, warpStartY = ship.y, warpStartZ = ship.z,
                            trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                            headingYaw = atan2(tx - ship.x, tz - ship.z),
                            seed = nSeed, isTethered = false, aiState = 5, aiTimer = 0f, warpDuration = 1.9f, warpVisualProgress = 0f
                        )
                    } else {
                        val desiredYaw = atan2(dx, dz)
                        val nyaw = normalizeAngle(ship.headingYaw + normalizeAngle(desiredYaw - ship.headingYaw) * (dt * 2.5f).coerceIn(0f, 1f))
                        entities[i] = ship.copy(
                            x = ship.x + (dx / dist) * worldSpd,
                            y = ship.y + (dy / dist) * worldSpd * 0.6f,
                            z = ship.z + (dz / dist) * worldSpd,
                            headingYaw = nyaw, seed = nSeed, isTethered = false, warpVisualProgress = 0f
                        )
                    }
                }
                2 -> { // FlyingIn -> dock inside or berth outside
                    val dx = ship.trafficGoalX - ship.x
                    val dy = ship.trafficGoalY - ship.y
                    val dz = ship.trafficGoalZ - ship.z
                    val dist = sqrt(dx * dx + dy * dy + dz * dz)
                    if (dist < 3.2f) {
                        if (Random.nextFloat() < 0.38f) {
                            val ang = atan2(ship.z - cz, ship.x - cx)
                            val berthDist = cr + if (ship.shipShapeId == 7) 14.5f else 10.5f
                            entities[i] = ship.copy(
                                seed = nSeed, isTethered = true, aiState = 0, warpVisualProgress = 0f,
                                trafficGoalX = cx + cos(ang) * berthDist,
                                trafficGoalY = (Random.nextFloat() - 0.5f) * 4f,
                                trafficGoalZ = cz + sin(ang) * berthDist,
                                aiTimer = 22f + Random.nextFloat() * 24f
                            )
                        } else {
                            val outAng = Random.nextFloat() * (PI * 2.0).toFloat()
                            val sx = cx + cos(outAng) * (cr + 2.5f)
                            val sy = (Random.nextFloat() - 0.5f) * 2.5f
                            val sz = cz + sin(outAng) * (cr + 2.5f)
                            val distOut = 46f + Random.nextFloat() * 12f
                            val gx = cx + cos(outAng) * distOut
                            val gy = (Random.nextFloat() - 0.5f) * 6f
                            val gz = cz + sin(outAng) * distOut
                            entities[i] = ship.copy(
                                x = sx, y = sy, z = sz,
                                trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                                headingYaw = atan2(gx - sx, gz - sz),
                                seed = nSeed, isTethered = false, aiState = 1, warpVisualProgress = 0f
                            )
                        }
                    } else {
                        val slowFactor = if (dist < 12f) (dist / 12f).coerceIn(0.32f, 1f) else 1f
                        val desiredYaw = atan2(dx, dz)
                        val nyaw = normalizeAngle(ship.headingYaw + normalizeAngle(desiredYaw - ship.headingYaw) * (dt * 2.5f).coerceIn(0f, 1f))
                        entities[i] = ship.copy(
                            x = ship.x + (dx / dist) * worldSpd * slowFactor,
                            y = ship.y + (dy / dist) * worldSpd * slowFactor * 0.6f,
                            z = ship.z + (dz / dist) * worldSpd * slowFactor,
                            headingYaw = nyaw, seed = nSeed, isTethered = false, warpVisualProgress = 0f
                        )
                    }
                }
                3 -> { // OffGrid cooldown -> start WarpingIn from deep space
                    val nt = ship.aiTimer - dt
                    if (nt <= 0f) {
                        val inAng = Random.nextFloat() * (PI * 2.0).toFloat()
                        val arrDist = 46f + Random.nextFloat() * 12f
                        val sx = cx + cos(inAng) * 165f
                        val sy = (Random.nextFloat() - 0.5f) * 10f
                        val sz = cz + sin(inAng) * 165f
                        val tx = cx + cos(inAng) * arrDist
                        val ty = sy * 0.4f
                        val tz = cz + sin(inAng) * arrDist
                        npcWarpInSfxCounter++
                        entities[i] = ship.copy(
                            x = sx, y = sy, z = sz,
                            warpStartX = sx, warpStartY = sy, warpStartZ = sz,
                            trafficGoalX = tx, trafficGoalY = ty, trafficGoalZ = tz,
                            headingYaw = atan2(tx - sx, tz - sz),
                            seed = nSeed, aiState = 4, aiTimer = 0f, warpDuration = 2.3f, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = ship.copy(seed = nSeed, aiTimer = nt, warpVisualProgress = 0f)
                    }
                }
                4 -> { // WarpingIn deceleration
                    val nt = ship.aiTimer + dt
                    val u = (nt / ship.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val inv = 1f - u
                    val ease = 1f - inv * inv * inv
                    if (u >= 1f) {
                        val inAng = atan2(ship.trafficGoalZ - cz, ship.trafficGoalX - cx)
                        val gx = cx + cos(inAng) * (cr + 2.5f)
                        val gy = (Random.nextFloat() - 0.5f) * 2f
                        val gz = cz + sin(inAng) * (cr + 2.5f)
                        entities[i] = ship.copy(
                            x = ship.trafficGoalX, y = ship.trafficGoalY, z = ship.trafficGoalZ,
                            trafficGoalX = gx, trafficGoalY = gy, trafficGoalZ = gz,
                            headingYaw = atan2(gx - ship.trafficGoalX, gz - ship.trafficGoalZ),
                            seed = nSeed, aiState = 2, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = ship.copy(
                            x = ship.warpStartX + (ship.trafficGoalX - ship.warpStartX) * ease,
                            y = ship.warpStartY + (ship.trafficGoalY - ship.warpStartY) * ease,
                            z = ship.warpStartZ + (ship.trafficGoalZ - ship.warpStartZ) * ease,
                            seed = nSeed, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
                5 -> { // WarpingOut acceleration
                    val nt = ship.aiTimer + dt
                    val u = (nt / ship.warpDuration.coerceAtLeast(0.2f)).coerceIn(0f, 1f)
                    val ease = u * u * u
                    if (u >= 1f) {
                        entities[i] = ship.copy(
                            x = cx + 9999f, seed = nSeed, aiState = 3,
                            aiTimer = 3.5f + Random.nextFloat() * 5.0f, warpVisualProgress = 0f
                        )
                    } else {
                        entities[i] = ship.copy(
                            x = ship.warpStartX + (ship.trafficGoalX - ship.warpStartX) * ease,
                            y = ship.warpStartY + (ship.trafficGoalY - ship.warpStartY) * ease,
                            z = ship.warpStartZ + (ship.trafficGoalZ - ship.warpStartZ) * ease,
                            seed = nSeed, aiTimer = nt, warpVisualProgress = sin(u * PI.toFloat())
                        )
                    }
                }
            }
        }
    }

    private fun normalizeAngle(a: Float): Float {
        var r = a
        val twoPi = (PI * 2.0).toFloat()
        val pi = PI.toFloat()
        while (r > pi) r -= twoPi
        while (r < -pi) r += twoPi
        return r
    }

    private val quickHagglePhrases = listOf(
        "Can you cut me a deal on that?",
        "How about a discount?",
        "Too expensive â€” lower the price?",
        "Let's barter, what's the best you can do?",
        "Knock a bit off the price and we have a deal."
    )

    fun sendQuickHaggleChat() {
        sendChatMessage(quickHagglePhrases[Random.nextInt(quickHagglePhrases.size)])
    }

    fun sendChatMessage(rawText: String) {
        val text = rawText.trim()
        if (text.isEmpty()) return
        val lower = text.lowercase()
        updateAction { s ->
            s.copy(logs = appendLog(s.logs, "[LOCAL] You: $text", 0xFF38BDF8))
        }
        scope.launch {
            delay(1900L)
            updateAction { s ->
                var logs = s.logs
                val entities = s.entities.toMutableList()
                val explosions = s.explosions.toMutableList()

                if (s.flightMode == FlightMode.DOCKED) {
                    val handled = tryHandleDockedTradeChat(s, text, lower)
                    if (handled != null) return@updateAction handled
                }

                if (helpTokens.any { lower.contains(it) }) {
                    if (s.flightMode == FlightMode.DOCKED) {
                        logs = appendLog(logs, "[LOCAL] Local Patrol: You're safe inside the Starport hangar, pilot.", 0xFF22C55E)
                    } else if (entities.any { it.type == EntityType.PIRATE_RAT }) {
                        logs = appendLog(logs, "[LOCAL] Cmdr. Vance (Defense Fleet): Copy that! First defense team warping in now â€” additional teams on standby until hostiles are cleared!", 0xFF22C55E)
                        spawnAlliedHelp(entities, explosions, s.shipX, s.shipY, s.shipZ, teamSize = 3)
                        allyHelpActive = true
                        allyReinforceWavesSpawned = 1
                        allyReinforceTimer = 5.5f
                    } else {
                        logs = appendLog(logs, "[LOCAL] Local Patrol: Scanners show your grid is clear, pilot. Call again if hostiles drop on you.", 0xFF22C55E)
                    }
                } else if (s.wingmanHired && (lower.contains("whats your name") || lower.contains("what's your name") || lower.contains("what is your name") || lower.contains("your name") || lower.contains("who is this"))) {
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Name's ${s.wingmanName}, your contracted Wingman (Loyalty Rank ${s.wingmanLoyaltyRank}/10). Ready on your frequency.", 0xFF22C55E)
                } else if (s.wingmanHired && (lower.contains("who are you") || lower.contains("tell me about yourself") || lower.contains("what do you do") || lower.contains("your specialty") || lower.contains("your role"))) {
                    val roleDesc = when (s.wingmanName) {
                        "Kaelen Voss" -> "ex-Navy gunnery specialist (+2 Gunnery & +15% Combat DPS)"
                        "Dax Mercer" -> "deep-belt industrial prospector (+2 Mining & +18% Ore Yield)"
                        "Sera Vance" -> "drone & shield warfare tactician (+2 Drones & +15% Shield/Tank)"
                        else -> "Border-Sec recon & bounty hunter (+2 Navigation & +20% Bounty Payout)"
                    }
                    val pct = Math.round(s.wingmanCutRate * 100.0).toInt()
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): I'm ${s.wingmanName} — $roleDesc. I match your hull, take a $pct% run cut, and fly on your wing.", 0xFF22C55E)
                } else if (s.wingmanHired && (lower.contains("where are you from") || lower.contains("homeworld") || lower.contains("where were you born") || lower.contains("your origin"))) {
                    val origin = when (s.wingmanName) {
                        "Kaelen Voss" -> "Raised on the orbital shipyards of Iron Reach in Core-Sec before going freelance."
                        "Dax Mercer" -> "Born in the Solaris Belt mining habitats — cut my teeth cracking Veldspar before I could walk."
                        "Sera Vance" -> "Graduated from the Aegis Orbital Defense Academy in Helios Prime, then signed on as a private escort."
                        else -> "Grew up running recon skiffs along the Outer Border-Sec fringes. Quiet sectors make me nervous."
                    }
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): $origin", 0xFF22C55E)
                } else if (s.wingmanHired && (lower.contains("status") || lower.contains("sitrep") || lower.contains("how are you") || lower.contains("you good"))) {
                    val mode = when {
                        wingmanPassiveMode -> "Hold Fire"
                        wingmanKeepDistanceMode -> "Keep Distance (36 km)"
                        wingmanFollowMode -> "Close Formation (10 km)"
                        wingmanScatterMode -> "Scatter / Flank"
                        else -> "Standard Escort & Mining"
                    }
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Systems green. Stance: $mode | Loyalty Rank ${s.wingmanLoyaltyRank}/10 | Runs completed: ${s.wingmanRunsCompleted}.", 0xFF22C55E)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("come here") || lower.contains("stay close") || lower.contains("follow me") || lower.contains("form up") || lower.contains("on my wing") || lower.contains("stick with me") || lower.contains("regroup"))) {
                    wingmanFollowMode = true
                    wingmanKeepDistanceMode = false
                    wingmanTargetRockId = null
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Copy — closing in and holding tight on your wing!", 0xFF22C55E)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("move away") || lower.contains("back off") || lower.contains("stay back") || lower.contains("keep distance") || lower.contains("give me space") || lower.contains("too close") || lower.contains("get back"))) {
                    wingmanKeepDistanceMode = true
                    wingmanFollowMode = false
                    wingmanTargetRockId = null
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Roger — widening orbit to 36 km and giving you room.", 0xFF22C55E)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("other rock") || lower.contains("different rock") || lower.contains("different ore") || lower.contains("move further") || lower.contains("mine another"))) {
                    wingmanFollowMode = false
                    wingmanKeepDistanceMode = false
                    val nextRock = entities
                        .filter { it.type == EntityType.ASTEROID && it.remainingUnits > 0 && it.id != wingmanTargetRockId && it.id != s.selectedEntityId }
                        .maxByOrNull { hypot(it.x - s.shipX, it.z - s.shipZ) }
                    if (nextRock != null) {
                        wingmanTargetRockId = nextRock.id
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Copy, moving further out to mine ${nextRock.name}.", 0xFF22C55E)
                    } else {
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): No other rocks left on this grid.", 0xFFFAAD3F)
                    }
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("mine") || lower.contains("harvest"))) {
                    wingmanFollowMode = false
                    wingmanKeepDistanceMode = false
                    val rock = entities
                        .filter { it.type == EntityType.ASTEROID && it.remainingUnits > 0 && it.id != s.selectedEntityId }
                        .minByOrNull { hypot(it.x - s.shipX, it.z - s.shipZ) }
                        ?: entities.firstOrNull { it.type == EntityType.ASTEROID && it.remainingUnits > 0 }
                    if (rock != null) {
                        wingmanTargetRockId = rock.id
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Copy — spooling mining lasers on ${rock.name}!", 0xFF22C55E)
                    } else {
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): No asteroids on this grid to mine.", 0xFFFAAD3F)
                    }
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("hold fire") || lower.contains("stand down") || lower.contains("cease fire") || lower.contains("passive"))) {
                    wingmanPassiveMode = true
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Weapons safed — holding fire until you say the word.", 0xFFFAAD3F)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("focus fire") || lower.contains("focus") || lower.contains("primary") || lower.contains("on my target"))) {
                    wingmanScatterMode = false
                    wingmanPassiveMode = false
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Roger — focusing fire on your primary target!", 0xFF22C55E)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && ((lower.contains("kill") && !lower.contains("kill you")) || lower.contains("attack") || lower.contains("engage") || lower.contains("open fire") || lower.contains("weapons free") || lower.contains("shoot"))) {
                    wingmanPassiveMode = false
                    wingmanFollowMode = false
                    val hostileCount = entities.count { it.type == EntityType.PIRATE_RAT && !it.isPolice && it.hull > 0f }
                    logs = if (hostileCount > 0) {
                        appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Weapons hot! Engaging $hostileCount hostile(s) on grid!", 0xFF22C55E)
                    } else {
                        appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Weapons free — grid is clear of hostiles right now.", 0xFFA1A1AA)
                    }
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("spread out") || lower.contains("scatter") || lower.contains("split up") || lower.contains("flank") || lower.contains("fan out"))) {
                    wingmanScatterMode = true
                    wingmanFollowMode = false
                    wingmanKeepDistanceMode = false
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Copy — spreading out to flank and engage secondary targets!", 0xFF22C55E)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("warp to the moon") || lower.contains("scout moon"))) {
                    entities.removeAll { it.isWingman }
                    npcWarpOutSfxCounter++
                    wingmanMoonScoutTimer = 6.0f
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Warping out to recon the moon — I'll be right back!", 0xFF38BDF8)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("look around") || lower.contains("scout") || lower.contains("recon") || lower.contains("scan") || lower.contains("sweep"))) {
                    val hostiles = entities.count { it.type == EntityType.PIRATE_RAT && !it.isPolice && it.hull > 0f }
                    val rocks = entities.count { it.type == EntityType.ASTEROID && it.remainingUnits > 0 }
                    val wrecks = entities.count { it.type == EntityType.WRECK }
                    val stashes = entities.count { it.type == EntityType.STASH }
                    logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Grid scan complete — $hostiles hostile(s), $rocks asteroid(s), $wrecks wreck(s), $stashes encrypted stash(es).", 0xFF38BDF8)
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("loot") || lower.contains("scoop") || lower.contains("salvage"))) {
                    val wrecks = entities.filter { it.type == EntityType.WRECK }
                    if (wrecks.isNotEmpty()) {
                        var totCr = 0L
                        val nextLoot = s.lootHold.toMutableMap()
                        val nextOre = s.oreHold.toMutableMap()
                        for (w in wrecks) {
                            totCr += w.lootCredits
                            w.lootItems.forEach { (k, v) -> nextLoot[k] = (nextLoot[k] ?: 0) + v }
                            w.lootOres.forEach { (k, v) -> nextOre[k] = (nextOre[k] ?: 0) + v }
                        }
                        entities.removeAll { it.type == EntityType.WRECK }
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Scooped ${wrecks.size} wreck(s) (+${formatCr(totCr)}) into your hold!", 0xFF22C55E)
                        return@updateAction s.copy(credits = s.credits + totCr, lootHold = nextLoot, oreHold = nextOre, entities = entities, logs = logs, explosions = explosions)
                    } else {
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): No wrecks on grid to loot.", 0xFFA1A1AA)
                    }
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("decrypt") || lower.contains("hack") || lower.contains("crack") || lower.contains("stash"))) {
                    val stashes = entities.filter { it.type == EntityType.STASH }
                    if (stashes.isNotEmpty()) {
                        var totCr = 0L
                        val nextLoot = s.lootHold.toMutableMap()
                        for (st in stashes) {
                            totCr += maxOf(50_000L, st.lootCredits)
                            st.lootItems.forEach { (k, v) -> nextLoot[k] = (nextLoot[k] ?: 0) + v }
                        }
                        entities.removeAll { it.type == EntityType.STASH }
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Decrypted ${stashes.size} stash(es) (+${formatCr(totCr)})!", 0xFF22C55E)
                        return@updateAction s.copy(credits = s.credits + totCr, lootHold = nextLoot, entities = entities, logs = logs, explosions = explosions)
                    } else {
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): No encrypted stashes on this grid.", 0xFFA1A1AA)
                    }
                } else if (s.wingmanHired && s.flightMode != FlightMode.DOCKED && (lower.contains("warp out") || lower.contains("warp off") || lower.contains("bug out") || lower.contains("evac") || lower.contains("retreat"))) {
                    val safeSite = s.warpSites.firstOrNull { it.type == WarpSiteType.STATION } ?: s.warpSites.firstOrNull()
                    if (safeSite != null) {
                        logs = appendLog(logs, "[LOCAL] ${s.wingmanName} (Wingman): Copy — warping out to ${safeSite.name}!", 0xFF38BDF8)
                        scope.launch { warpToSite(safeSite.id) }
                    }
                } else if (profanityTokens.any { lower.contains(it) }) {
                    if (npcProvocationLevel == 0) {
                        npcProvocationLevel = 1
                        logs = appendLog(logs, "[LOCAL] Vex \"Reaper\" Kane: Shut the fuck up! Keep running your mouth and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444)
                    } else {
                        npcProvocationLevel = 0
                        if (s.flightMode == FlightMode.DOCKED) {
                            logs = appendLog(logs, "[LOCAL] Vex \"Reaper\" Kane: Talking shit from inside the station? Undock and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444)
                        } else if (s.isInCitadelTether) {
                            logs = appendLog(logs, "[LOCAL] Vex \"Reaper\" Kane: Hiding on station tether, coward?! Step off that tether and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444)
                            spawnGankSquad(entities, explosions, s.shipX, s.shipY, s.shipZ, null)
                            if (entities.any { it.type == EntityType.STATION }) {
                                logs = startStationUndockWar(s, entities, logs)
                            }
                        } else {
                            logs = appendLog(logs, "[LOCAL] Vex \"Reaper\" Kane: That's it, motherfucker! Boys, bubble and warp-scram this bastard! I will fucking destroy your ship and sell the scraps!", 0xFFEF4444)
                            spawnGankSquad(entities, explosions, s.shipX, s.shipY, s.shipZ, null)
                            if (entities.any { it.type == EntityType.STATION }) {
                                logs = startStationUndockWar(s, entities, logs)
                            }
                        }
                    }
                } else if (minerUnderAttackRewardPending && (lower.contains("omw") || lower.contains("coming") || lower.contains("on my way") || lower.contains("got you") || lower.contains("hold on"))) {
                    val victim = entities.firstOrNull { it.type == EntityType.NPC_MINER }
                    logs = appendLog(logs, "[LOCAL] ${victim?.name ?: "Miner"}: Hurry! They've got me bubbled and scrammedâ€”watch out, they're heavily tanked!", 0xFFFAAD3F)
                } else {
                    val miner = entities.firstOrNull { it.type == EntityType.NPC_MINER }
                    if (miner != null) {
                        val replies = listOf(
                            "o7 fly safe out there. Keep an eye on the outer rim for red gankers.",
                            "Good ore out here today, just hoping Vex's gang doesn't drop on us.",
                            "Copy that. Watch your overviewâ€”if red gankers show up, don't mess with them unless you're in a Battleship or Dreadnought!"
                        )
                        logs = appendLog(logs, "[LOCAL] ${miner.name}: ${replies[Random.nextInt(replies.size)]}", 0xFFA1A1AA)
                    } else {
                        logs = appendLog(logs, "[LOCAL] Local Relay: Signal received. Watch your six out in the belts, pilot.", 0xFFA1A1AA)
                    }
                }

                s.copy(logs = logs, entities = entities, explosions = explosions)
            }
        }
    }

    // ===================== DOCK TRADE, BARTER CHAT, SHIP LEASING & FOREMEN =====================

    private val dockTraderNames = listOf(
        "Maren \"Scrap\" Vex", "Kaelen Vos", "Sera \"Lowball\" Rook", "Dax Orlov",
        "Juno Halcyon", "Tarkin Crowe", "Nyla Vance", "Bram Kestrel"
    )
    private val dockTraderRoles = listOf(
        "Salvage Broker", "Arms & Fit Dealer", "Hull Liquidator", "Freeport Quartermaster", "Surplus Outfitter"
    )
    private val lesseeCorpNames = listOf(
        "Aurelia Mining Co.", "Helios Freight Guild", "Rimward Prospectors",
        "Vanguard Escort Wing", "Solis Ore Syndicate", "Deep-Core Contractors"
    )
    private val foremanFirstNames = listOf(
        "Foreman Briggs", "Foreman Talia", "Foreman Kowalski", "Foreman Rourke",
        "Foreman Vega", "Foreman Lindqvist", "Foreman Okafor", "Foreman Reyes"
    )
    private val barterChatTokens = listOf(
        "barter", "haggle", "discount", "cheaper", "lower", "deal", "offer",
        "negotiate", "price", "knock off", "cut me", "trade", "best you can do", "too much", "expensive"
    )

    fun ensureDockTradeOffers(forceRefresh: Boolean = false, filterShipId: String? = null) {
        updateAndPersist { s -> ensureDockTradeOffersInternal(s, forceRefresh, filterShipId) }
    }

    private fun ensureDockTradeOffersInternal(s: GameState, forceRefresh: Boolean, filterShipId: String? = null): GameState {
        val targetShipId = if (filterShipId.isNullOrEmpty()) s.activeShipId else filterShipId
        val shipDef = GameCatalog.shipById[targetShipId] ?: s.activeShip
        val resolvedShipId = shipDef.id

        val now = System.currentTimeMillis()
        val expired = (now - s.dockTradeLastRefreshMs) > 15 * 60 * 1000L
        if (!forceRefresh && s.dockTradeOffers.isNotEmpty() && s.dockTradeSystemId == s.currentSystemId && s.dockTradeShipId == resolvedShipId && !expired) {
            return s
        }

        val baseModuleIds = mutableListOf<String>()
        if (resolvedShipId == s.activeShipId && s.modules.isNotEmpty()) {
            for (fm in s.modules) {
                val bId = GameCatalog.getBaseModuleId(fm.moduleId)
                if (bId !in baseModuleIds && GameCatalog.moduleById.containsKey(bId)) {
                    baseModuleIds.add(bId)
                }
            }
        }
        if (baseModuleIds.isEmpty()) {
            for (dm in shipDef.defaultModules) {
                val bId = GameCatalog.getBaseModuleId(dm)
                if (bId !in baseModuleIds && GameCatalog.moduleById.containsKey(bId)) {
                    baseModuleIds.add(bId)
                }
            }
        }
        // Always stock illicit EWAR, Shield Siphon, and high-tier weapon tech on the Black Market
        for (bmStockId in listOf("ecm_mk1", "shield_siphon_mk1", "painter_mk1", "disruptor_mk1", "eccm_mk1", "rail_mk2", "missile_mk2", "tachyon_mk3")) {
            if (bmStockId !in baseModuleIds && GameCatalog.moduleById.containsKey(bmStockId)) {
                baseModuleIds.add(bmStockId)
            }
        }

        val offers = mutableListOf<NpcTradeOffer>()
        var idx = 0
        for (baseId in baseModuleIds) {
            val baseMod = GameCatalog.moduleById[baseId] ?: continue
            val koId = GameCatalog.getBlackMarketVariantId(baseId, BlackMarketTier.KNOCKOFF)
            val bmId = GameCatalog.getBlackMarketVariantId(baseId, BlackMarketTier.BLACKMARKET)
            val bmMod = GameCatalog.moduleById[bmId] ?: continue
            val origin = GameCatalog.getBlackMarketOrigin(baseId)

            // 1. Cheap Knockoff: 45% - 60% off store price
            offers.add(
                NpcTradeOffer(
                    id = "bm_ko_${idx++}_${Random.nextInt(1000, 9999)}",
                    traderName = dockTraderNames[Random.nextInt(dockTraderNames.size)],
                    traderRole = "Scrap-Yard Fence",
                    isShip = false,
                    itemId = koId,
                    baseModuleId = baseId,
                    shipId = resolvedShipId,
                    tier = BlackMarketTier.KNOCKOFF,
                    originTag = "Cheap Knockoff (-20% output, +15% cap)",
                    basePrice = maxOf(1_000L, baseMod.price),
                    discountPct = Random.nextInt(45, 61),
                    tradeInBonusPct = 0,
                    barterAttemptsLeft = 0,
                    barterLocked = true,
                    sold = false
                )
            )

            // 2. Normal (Store-Grade Surplus): 15% - 30% off store price
            offers.add(
                NpcTradeOffer(
                    id = "bm_nm_${idx++}_${Random.nextInt(1000, 9999)}",
                    traderName = dockTraderNames[Random.nextInt(dockTraderNames.size)],
                    traderRole = "Surplus Broker",
                    isShip = false,
                    itemId = baseId,
                    baseModuleId = baseId,
                    shipId = resolvedShipId,
                    tier = BlackMarketTier.NORMAL,
                    originTag = "Store-Grade Surplus (100% standard stats)",
                    basePrice = maxOf(1_000L, baseMod.price),
                    discountPct = Random.nextInt(15, 31),
                    tradeInBonusPct = 0,
                    barterAttemptsLeft = 0,
                    barterLocked = true,
                    sold = false
                )
            )

            // 3. Blackmarket (Modded Store / NPC Industry Modified): 15% - 25% off blackmarket value
            offers.add(
                NpcTradeOffer(
                    id = "bm_md_${idx++}_${Random.nextInt(1000, 9999)}",
                    traderName = dockTraderNames[Random.nextInt(dockTraderNames.size)],
                    traderRole = "Syndicate Arms Dealer",
                    isShip = false,
                    itemId = bmId,
                    baseModuleId = baseId,
                    shipId = resolvedShipId,
                    tier = BlackMarketTier.BLACKMARKET,
                    originTag = "$origin (+30% output, -12% cycle)",
                    basePrice = maxOf(1_500L, bmMod.price),
                    discountPct = Random.nextInt(15, 26),
                    tradeInBonusPct = 0,
                    barterAttemptsLeft = 0,
                    barterLocked = true,
                    sold = false
                )
            )
        }
        return s.copy(
            dockTradeOffers = offers,
            dockTradeSystemId = s.currentSystemId,
            dockTradeShipId = resolvedShipId,
            dockTradeLastRefreshMs = now,
            selectedTradeOfferId = offers.firstOrNull()?.id
        )
    }

    fun selectTradeOffer(offerId: String) {
        updateAction { s -> s.copy(selectedTradeOfferId = offerId) }
    }

    fun getTradeInValue(isShip: Boolean, itemId: String, bonusPct: Int = 0): Long {
        val baseVal = if (isShip) {
            GameCatalog.shipById[itemId]?.price ?: 0L
        } else {
            GameCatalog.moduleById[itemId]?.price ?: 0L
        }
        val pct = (0.75 + bonusPct / 100.0).coerceIn(0.75, 0.92)
        return (baseVal * pct).toLong()
    }

    private fun getOfferItemName(offer: NpcTradeOffer): String =
        if (offer.isShip) GameCatalog.shipById[offer.itemId]?.name ?: offer.itemId
        else GameCatalog.moduleById[offer.itemId]?.name ?: offer.itemId

    private fun resolveTradeOffer(s: GameState, offerId: String?): NpcTradeOffer? {
        if (!offerId.isNullOrEmpty()) {
            s.dockTradeOffers.firstOrNull { it.id == offerId && !it.sold }?.let { return it }
        }
        if (!s.selectedTradeOfferId.isNullOrEmpty()) {
            s.dockTradeOffers.firstOrNull { it.id == s.selectedTradeOfferId && !it.sold }?.let { return it }
        }
        return s.dockTradeOffers.firstOrNull { !it.sold }
    }

    fun barterWithTrader(offerId: String? = null, customMessage: String? = null) {
        updateAndPersist { raw ->
            if (raw.flightMode != FlightMode.DOCKED) {
                return@updateAndPersist raw.copy(statusToast = "Dock at a Starport to barter with NPC traders.")
            }
            val s = ensureDockTradeOffersInternal(raw, false)
            val offer = resolveTradeOffer(s, offerId)
                ?: return@updateAndPersist s.copy(statusToast = "No active trader offers available. Refresh the Trade Floor.")
            barterWithTraderInternal(s, offer, customMessage)
        }
    }

    private fun barterWithTraderInternal(s: GameState, offer: NpcTradeOffer, chatText: String?): GameState {
        val itemName = getOfferItemName(offer)
        if (offer.sold) {
            return s.copy(logs = appendLog(s.logs, "[DOCK TRADE] ${offer.traderName}: Already sold that $itemName, pilot.", 0xFFA1A1AA))
        }
        if (offer.barterLocked || offer.barterAttemptsLeft <= 0) {
            return s.copy(
                selectedTradeOfferId = offer.id,
                statusToast = "${offer.traderName}: Price locked at ${offer.discountPct}% off.",
                logs = appendLog(s.logs, "[DOCK TRADE] ${offer.traderName}: Price on $itemName is final at ${formatCr(offer.finalPrice)} (${offer.discountPct}% off).", 0xFFFAAD3F)
            )
        }
        val attemptsLeft = offer.barterAttemptsLeft - 1
        val polite = !chatText.isNullOrEmpty() &&
            (chatText.contains("please") || chatText.contains("deal") || chatText.contains("fair") || chatText.contains("cash"))
        val successChance = 0.72 + (if (polite) 0.10 else 0.0)
        return if (Random.nextDouble() <= successChance) {
            val newDisc = minOf(35, offer.discountPct + Random.nextInt(6, 13))
            val newTrade = minOf(15, offer.tradeInBonusPct + Random.nextInt(3, 6))
            val updated = offer.copy(
                discountPct = newDisc,
                tradeInBonusPct = newTrade,
                barterAttemptsLeft = attemptsLeft,
                barterLocked = newDisc >= 35
            )
            val nextOffers = s.dockTradeOffers.map { if (it.id == offer.id) updated else it }
            s.copy(
                dockTradeOffers = nextOffers,
                selectedTradeOfferId = offer.id,
                statusToast = "Barter success! $newDisc% OFF $itemName",
                logs = appendLog(s.logs, "[DOCK TRADE] ${offer.traderName}: Deal! $itemName drops to ${formatCr(updated.finalPrice)} ($newDisc% off, +$newTrade% trade-in).", 0xFF22C55E)
            )
        } else {
            val updated = offer.copy(barterAttemptsLeft = attemptsLeft, barterLocked = attemptsLeft <= 0)
            val nextOffers = s.dockTradeOffers.map { if (it.id == offer.id) updated else it }
            s.copy(
                dockTradeOffers = nextOffers,
                selectedTradeOfferId = offer.id,
                statusToast = "Barter rejected ($attemptsLeft tries left)",
                logs = appendLog(s.logs, "[DOCK TRADE] ${offer.traderName}: Too low! $itemName stays at ${formatCr(updated.finalPrice)} ($attemptsLeft tries left).", 0xFFFAAD3F)
            )
        }
    }

    private fun tryHandleDockedTradeChat(raw: GameState, text: String, lower: String): GameState? {
        val s = ensureDockTradeOffersInternal(raw, false)
        if (lower.startsWith("buy ") || lower.contains("i'll take") || lower.contains("ill take") || lower == "buy") {
            val match = s.dockTradeOffers.firstOrNull { o ->
                !o.sold && (lower.contains(getOfferItemName(o).lowercase()) || lower.contains(o.traderName.substringBefore(' ').lowercase()))
            } ?: resolveTradeOffer(s, null)
            if (match != null) return buyOrTradeNpcOfferInternal(s, match.id, null, null)
        }
        if (!barterChatTokens.any { lower.contains(it) }) return null
        val target = s.dockTradeOffers.firstOrNull { o ->
            !o.sold && (lower.contains(getOfferItemName(o).lowercase()) || lower.contains(o.traderName.substringBefore(' ').lowercase()))
        } ?: resolveTradeOffer(s, null)
        if (target == null) {
            return s.copy(logs = appendLog(s.logs, "[DOCK TRADE] Dock Broker: Floor is sold out. Tap REFRESH FLOOR in the Trade tab.", 0xFFA1A1AA))
        }
        return barterWithTraderInternal(s, target, lower)
    }

    fun buyOrTradeNpcOffer(offerId: String, tradeInShipId: String? = null, tradeInModuleId: String? = null) {
        updateAndPersist { s -> buyOrTradeNpcOfferInternal(s, offerId, tradeInShipId, tradeInModuleId) }
    }

    private fun buyOrTradeNpcOfferInternal(s: GameState, offerId: String, tradeInShipId: String?, tradeInModuleId: String?): GameState {
        if (s.flightMode != FlightMode.DOCKED) return s.copy(statusToast = "You must be docked to trade with NPCs.")
        val offer = s.dockTradeOffers.firstOrNull { it.id == offerId }
        if (offer == null || offer.sold) return s.copy(statusToast = "This trade offer is no longer available.")
        if (offer.isShip && offer.itemId in s.ownedShipIds) return s.copy(statusToast = "You already own this ship hull.")

        var tradeInCredit = 0L
        var tradeInDesc = ""
        if (!tradeInShipId.isNullOrEmpty()) {
            if (tradeInShipId == s.activeShipId) return s.copy(statusToast = "Cannot trade in your active ship.")
            if (tradeInShipId == "corvette_drifter" && s.ownedShipIds.size <= 1) return s.copy(statusToast = "Cannot trade in your last starter ship.")
            if (s.leasedShips.containsKey(tradeInShipId)) return s.copy(statusToast = "Cannot trade in a leased ship.")
            val tiShip = GameCatalog.shipById[tradeInShipId] ?: return s.copy(statusToast = "Trade-in ship not found.")
            if (tradeInShipId !in s.ownedShipIds) return s.copy(statusToast = "Trade-in ship not owned.")
            tradeInCredit = getTradeInValue(true, tradeInShipId, offer.tradeInBonusPct)
            tradeInDesc = tiShip.name
        } else if (!tradeInModuleId.isNullOrEmpty()) {
            val tiMod = GameCatalog.moduleById[tradeInModuleId] ?: return s.copy(statusToast = "Trade-in module not found.")
            if (tradeInModuleId !in s.ownedModuleIds) return s.copy(statusToast = "Trade-in module not in vault.")
            tradeInCredit = getTradeInValue(false, tradeInModuleId, offer.tradeInBonusPct)
            tradeInDesc = tiMod.name
        }

        val netCost = offer.finalPrice - tradeInCredit
        if (netCost > 0L && s.credits < netCost) {
            return s.copy(
                statusToast = "Need ${formatCr(netCost)}. Try bartering in chat!",
                logs = appendLog(s.logs, "[DOCK TRADE] ${offer.traderName}: You're short ${formatCr(netCost - s.credits)}. Try haggling or trading in gear!", 0xFFEF4444)
            )
        }

        val nextOwnedShips = s.ownedShipIds.toMutableSet()
        val nextInsured = s.insuredShipIds.toMutableSet()
        val nextFittings = s.shipFittings.toMutableMap()
        val nextOwnedMods = s.ownedModuleIds.toMutableList()

        if (!tradeInShipId.isNullOrEmpty()) {
            nextOwnedShips.remove(tradeInShipId)
            nextInsured.remove(tradeInShipId)
            nextFittings.remove(tradeInShipId)
        } else if (!tradeInModuleId.isNullOrEmpty()) {
            nextOwnedMods.remove(tradeInModuleId)
        }

        val itemName = getOfferItemName(offer)
        if (offer.isShip) {
            val newShip = GameCatalog.shipById[offer.itemId]
            if (newShip != null) {
                nextOwnedShips.add(newShip.id)
                if (!nextFittings.containsKey(newShip.id)) nextFittings[newShip.id] = newShip.defaultModules
            }
        } else {
            nextOwnedMods.add(offer.itemId)
        }

        val nextOffers = if (offer.isShip) s.dockTradeOffers.map { if (it.id == offer.id) it.copy(sold = true) else it } else s.dockTradeOffers
        val tradeNote = if (tradeInDesc.isEmpty()) "for ${formatCr(offer.finalPrice)}"
        else "trading $tradeInDesc (${if (netCost >= 0) "paid ${formatCr(netCost)}" else "received +${formatCr(-netCost)}"})"

        return s.copy(
            credits = s.credits - netCost,
            ownedShipIds = nextOwnedShips,
            insuredShipIds = nextInsured,
            shipFittings = nextFittings,
            ownedModuleIds = nextOwnedMods,
            dockTradeOffers = nextOffers,
            statusToast = "Traded for $itemName!",
            logs = appendLog(s.logs, "[DOCK TRADE] Acquired $itemName from ${offer.traderName} $tradeNote (${offer.discountPct}% off).", 0xFF22C55E)
        )
    }

    fun getShipLeasePayout(s: GameState, shipId: String, durationMinutes: Int): Long {
        val sh = GameCatalog.shipById[shipId] ?: return 0L
        val effectiveHullVal = maxOf(150_000L, sh.price)
        // 60m base = 62.5% of hull value (Harvester Mk II 2.4M -> 10m: 500K, 30m: 1.0M, 60m: 1.5M)
        val base60m = maxOf(30_000L, (effectiveHullVal * 0.625 * s.incomeMultiplier).toLong())
        return when {
            durationMinutes <= 10 -> base60m / 3L
            durationMinutes <= 30 -> (base60m * 2L) / 3L
            else -> (base60m * (durationMinutes / 60.0)).toLong()
        }
    }

    fun getShipLeaseHourlyRate(s: GameState, shipId: String, durationMinutes: Int = 60): Long {
        val dur = durationMinutes.coerceIn(10, 120)
        val payout = getShipLeasePayout(s, shipId, dur)
        return maxOf(1_000L, (payout * (60.0 / dur)).toLong())
    }

    fun leaseShip(shipId: String, durationMinutes: Int) {
        updateAndPersist { s ->
            if (shipId == "corvette_drifter") return@updateAndPersist s.copy(statusToast = "Drifter Mk I is a free station ship and cannot be leased.")
            val sh = GameCatalog.shipById[shipId] ?: return@updateAndPersist s
            if (shipId !in s.ownedShipIds) return@updateAndPersist s.copy(statusToast = "Ship not owned.")
            if (shipId == s.activeShipId) return@updateAndPersist s.copy(statusToast = "Board another ship before leasing your active ship.")
            if (s.leasedShips.containsKey(shipId)) return@updateAndPersist s.copy(statusToast = "${sh.name} is already leased out.")

            val dur = durationMinutes.coerceIn(10, 120)
            val now = System.currentTimeMillis()
            val payout = getShipLeasePayout(s, shipId, dur)
            val rate = getShipLeaseHourlyRate(s, shipId, dur)
            val lessee = lesseeCorpNames[Random.nextInt(lesseeCorpNames.size)]
            val lease = ShipLeaseState(shipId, lessee, now, now + dur * 60_000L, rate, 0L, now)
            s.copy(
                leasedShips = s.leasedShips + (shipId to lease),
                statusToast = "Leased ${sh.name} for ${dur}m (${formatCr(payout)})",
                logs = appendLog(s.logs, "[LEASE] Leased ${sh.name} to $lessee for ${dur}m (Est. ${formatCr(payout)} total).", 0xFF38BDF8)
            )
        }
    }

    fun recallLeasedShip(shipId: String) {
        updateAndPersist { s ->
            val lease = s.leasedShips[shipId] ?: return@updateAndPersist s
            val payout = lease.accruedCr
            val name = GameCatalog.shipById[shipId]?.name ?: shipId
            s.copy(
                credits = s.credits + payout,
                leasedShips = s.leasedShips - shipId,
                wealth = s.wealth.copy(
                    lifetimeIndustryCr = s.wealth.lifetimeIndustryCr + payout,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + payout
                ),
                statusToast = "Recalled $name (+${formatCr(payout)})",
                logs = appendLog(s.logs, "[LEASE] Recalled $name from ${lease.lesseeName}. Collected ${formatCr(payout)}.", 0xFF22C55E)
            )
        }
    }

    fun collectAllLeasePayouts() {
        updateAndPersist { s ->
            val total = s.leasedShips.values.sumOf { it.accruedCr }
            if (total <= 0L) return@updateAndPersist s.copy(statusToast = "No lease payouts ready yet.")
            val resetLeases = s.leasedShips.mapValues { (_, v) -> v.copy(accruedCr = 0L) }
            s.copy(
                credits = s.credits + total,
                leasedShips = resetLeases,
                wealth = s.wealth.copy(
                    lifetimeIndustryCr = s.wealth.lifetimeIndustryCr + total,
                    sessionEarnedCr = s.wealth.sessionEarnedCr + total
                ),
                statusToast = "Collected +${formatCr(total)} from leases!",
                logs = appendLog(s.logs, "[LEASE] Collected ${formatCr(total)} in ship lease payouts.", 0xFF22C55E)
            )
        }
    }

    fun hireForemanCrew(tierId: String, targetOre: OreType? = null) {
        updateAndPersist { s ->
            val tier = ForemanCatalog.byId[tierId] ?: return@updateAndPersist s
            val cost = (tier.hireCostCr * s.replacementCostMultiplier).toLong()
            if (s.credits < cost) return@updateAndPersist s.copy(statusToast = "Need ${formatCr(cost)} to hire ${tier.title}.")
            val now = System.currentTimeMillis()
            val crew = HiredForemanCrew(
                id = "foreman_${now}_${Random.nextInt(100, 999)}",
                tierId = tier.id,
                foremanName = foremanFirstNames[Random.nextInt(foremanFirstNames.size)],
                crewTitle = tier.title,
                systemId = s.currentSystemId,
                targetOre = targetOre ?: tier.defaultOre,
                active = true,
                unitsPerMinute = tier.unitsPerMinute,
                upkeepPerMinuteCr = tier.upkeepPerMinuteCr,
                totalUnitsMined = 0L,
                lastTickMs = now
            )
            s.copy(
                credits = s.credits - cost,
                hiredForemen = s.hiredForemen + crew,
                statusToast = "Hired ${crew.foremanName}!",
                logs = appendLog(s.logs, "[FOREMAN] Hired ${crew.foremanName} (${crew.crewTitle}) for ${formatCr(cost)}! Mining ${crew.targetOre.displayName} into your hangar.", 0xFF22C55E)
            )
        }
    }

    fun toggleForemanCrew(crewId: String) {
        updateAndPersist { s ->
            val now = System.currentTimeMillis()
            val next = s.hiredForemen.map { c -> if (c.id == crewId) c.copy(active = !c.active, lastTickMs = now) else c }
            s.copy(hiredForemen = next)
        }
    }

    fun dismissForemanCrew(crewId: String) {
        updateAndPersist { s ->
            val crew = s.hiredForemen.firstOrNull { it.id == crewId } ?: return@updateAndPersist s
            s.copy(
                hiredForemen = s.hiredForemen.filterNot { it.id == crewId },
                statusToast = "Dismissed ${crew.foremanName}.",
                logs = appendLog(s.logs, "[FOREMAN] Dismissed ${crew.foremanName} (${crew.crewTitle}).", 0xFFFAAD3F)
            )
        }
    }

    private fun tickShipLeasesAndForemen(state: GameState, now: Long): GameState {
        var credits = state.credits
        var wealth = state.wealth
        var logs = state.logs
        val nextLeases = mutableMapOf<String, ShipLeaseState>()

        for ((shipId, lease) in state.leasedShips) {
            val effectiveNow = minOf(now, lease.endsAtMs)
            val deltaMs = maxOf(0L, effectiveNow - lease.lastTickMs)
            var accrued = lease.accruedCr
            var lastTick = lease.lastTickMs
            if (deltaMs >= 1000L) {
                val earned = (lease.ratePerHourCr * (deltaMs / 3_600_000.0)).toLong()
                if (earned > 0L) {
                    accrued += earned
                    lastTick = effectiveNow
                }
            }
            if (now >= lease.endsAtMs) {
                if (accrued > 0L) {
                    credits += accrued
                    wealth = wealth.copy(
                        lifetimeIndustryCr = wealth.lifetimeIndustryCr + accrued,
                        sessionEarnedCr = wealth.sessionEarnedCr + accrued
                    )
                }
                val name = GameCatalog.shipById[shipId]?.name ?: shipId
                logs = appendLog(logs, "[LEASE] Lease completed for $name (${lease.lesseeName}). Auto-credited ${formatCr(accrued)}.", 0xFF22C55E)
            } else {
                nextLeases[shipId] = lease.copy(accruedCr = accrued, lastTickMs = lastTick)
            }
        }

        val nextHangarOres = state.hangarOres.toMutableMap()
        val nextForemen = state.hiredForemen.map { crew ->
            if (!crew.active) {
                crew.copy(lastTickMs = now)
            } else {
                val deltaMs = maxOf(0L, now - crew.lastTickMs)
                if (deltaMs < 1000L) {
                    crew
                } else {
                    val elapsedMin = minOf(deltaMs / 60_000.0, 480.0)
                    val upkeepDue = (crew.upkeepPerMinuteCr * elapsedMin).toLong()
                    if (upkeepDue > 0L && credits < upkeepDue) {
                        logs = appendLog(logs, "[FOREMAN] ${crew.foremanName} paused: insufficient credits for upkeep.", 0xFFEF4444)
                        crew.copy(active = false, lastTickMs = now)
                    } else {
                        if (upkeepDue > 0L) credits -= upkeepDue
                        val minedExact = crew.unitsPerMinute * elapsedMin * state.incomeMultiplier + crew.partialUnitCarry
                        val wholeUnits = kotlin.math.floor(minedExact).toInt()
                        if (wholeUnits > 0) {
                            nextHangarOres[crew.targetOre] = (nextHangarOres[crew.targetOre] ?: 0) + wholeUnits
                        }
                        crew.copy(
                            totalUnitsMined = crew.totalUnitsMined + wholeUnits,
                            lastTickMs = now,
                            partialUnitCarry = minedExact - wholeUnits
                        )
                    }
                }
            }
        }

        return state.copy(
            credits = credits,
            wealth = wealth,
            logs = logs,
            leasedShips = nextLeases,
            hangarOres = nextHangarOres,
            hiredForemen = nextForemen
        )
    }
    fun signInGameJolt(username: String, token: String, privateKey: String) {
        val u = username.trim()
        val t = token.trim()
        val k = privateKey.trim()
        val cur = _liveState.updateAndGet { s ->
            val nextSettings = s.settings.copy(
                gameJoltUsername = u,
                gameJoltToken = t,
                gameJoltPrivateKey = k.ifBlank { s.settings.gameJoltPrivateKey }
            )
            s.copy(settings = nextSettings, gameJoltStatusText = "Signing in...")
        }
        saveManager.save(cur)
        _state.value = cur
        val keyToUse = cur.settings.gameJoltPrivateKey
        val unlocked = cur.unlockedTrophyIds.toList()
        scope.launch(Dispatchers.IO) {
            val (ok, msg) = gameJolt.signIn(u, t, keyToUse, unlocked)
            val updated = _liveState.updateAndGet { s ->
                s.copy(
                    gameJoltConnected = ok,
                    gameJoltStatusText = msg,
                    statusToast = if (ok) "Game Jolt connected: $u" else s.statusToast
                )
            }
            _state.value = updated
            if (ok) {
                syncGameJoltScores(force = true)
                fetchGameJoltScores(updated.gameJoltSelectedBoardId)
            }
        }
    }

    fun syncGameJoltScores(force: Boolean = false) {
        if (!gameJolt.isAuthenticated) return
        val cur = _liveState.value
        val payload = ScoreboardCatalog.all.mapNotNull { def ->
            val (sort, display) = ScoreboardCatalog.evaluate(def.id, cur)
            if (sort > 0L) Triple(def, sort, display) else null
        }
        if (payload.isEmpty()) return
        val boardId = cur.gameJoltSelectedBoardId
        scope.launch(Dispatchers.IO) {
            val count = gameJolt.syncAllScores(payload, force)
            if (count > 0 && force) {
                val updated = _liveState.updateAndGet { s ->
                    s.copy(statusToast = "Synced $count Game Jolt score${if (count == 1) "" else "s"}")
                }
                _state.value = updated
                fetchGameJoltScores(boardId)
            }
        }
    }

    fun fetchGameJoltScores(boardId: String) {
        val targetId = boardId.ifBlank { "net_worth" }
        val loading = _liveState.updateAndGet { s ->
            s.copy(
                gameJoltSelectedBoardId = targetId,
                gameJoltScoresLoading = true,
                gameJoltScoresStatus = "Loading scores..."
            )
        }
        _state.value = loading
        scope.launch(Dispatchers.IO) {
            val (ok, msg, entries) = gameJolt.fetchScores(targetId, 25)
            val updated = _liveState.updateAndGet { s ->
                if (s.gameJoltSelectedBoardId.equals(targetId, ignoreCase = true)) {
                    s.copy(
                        gameJoltScores = entries,
                        gameJoltScoresLoading = false,
                        gameJoltScoresStatus = if (ok) msg else "Error: $msg"
                    )
                } else s
            }
            _state.value = updated
        }
    }

    fun signOutGameJolt() {
        val updated = _liveState.updateAndGet { s ->
            s.copy(gameJoltConnected = false, gameJoltStatusText = "Not signed in")
        }
        _state.value = updated
        scope.launch(Dispatchers.IO) { gameJolt.signOut() }
    }

    private fun evaluateTrophies(s: GameState): GameState {
        var unlocked = s.unlockedTrophyIds
        var logs = s.logs
        var anyNew = false
        val now = System.currentTimeMillis()
        for (def in TrophyCatalog.all) {
            if (unlocked.contains(def.id)) continue
            if (!TrophyCatalog.isConditionMet(def.id, s)) continue
            unlocked = unlocked + def.id
            anyNew = true
            trophyToastQueue.addLast(def.title to def.difficulty)
            logs = (logs + CombatLogEntry(now, "TROPHY UNLOCKED [${def.difficulty}]: ${def.title} - ${def.description}", 0xFFF38020L)).takeLast(80)
            if (gameJolt.isAuthenticated) {
                val idCopy = def.id
                scope.launch(Dispatchers.IO) { gameJolt.syncTrophy(idCopy) }
            }
        }
        if (anyNew) hasUnsavedProgress = true
        return if (anyNew) s.copy(unlockedTrophyIds = unlocked, logs = logs) else s
    }
}

fun formatCr(amount: Long): String {
    val abs = kotlin.math.abs(amount)
    val sign = if (amount < 0) "-" else ""
    return when {
        abs >= 1_000_000_000L -> "${sign}${String.format("%.2fB CR", abs / 1_000_000_000.0)}"
        abs >= 1_000_000L -> "${sign}${String.format("%.2fM CR", abs / 1_000_000.0)}"
        abs >= 10_000L -> "${sign}${String.format("%.1fK CR", abs / 1_000.0)}"
        else -> "${sign}%,d CR".format(abs)
    }
}

fun formatSec(sec: Double): String = String.format("%+.1f", sec).replace("+0.0", "0.0")

fun formatDuration(seconds: Long): String {
    val s = seconds.coerceAtLeast(0L)
    val h = s / 3600
    val m = (s % 3600) / 60
    val sec = s % 60
    return when {
        h > 0 -> "${h}h ${m}m"
        m > 0 -> "${m}m ${sec}s"
        else -> "${sec}s"
    }
}
