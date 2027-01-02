package com.voidforge.game.engine

import android.content.Context
import com.voidforge.game.model.*
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.UUID

interface SaveStorage {
    fun save(state: GameState)
    fun load(): GameState?
}

class SaveManager(private val context: Context) : SaveStorage {
    private val saveFile: File get() = File(context.filesDir, "voidforge_save_v1.json")

    override fun save(state: GameState) {
        try {
            val root = serializeToJson(state)
            val tmp = File(context.filesDir, "voidforge_save_v1.tmp")
            tmp.writeText(root.toString())
            tmp.renameTo(saveFile)
        } catch (_: Exception) {
            // Ignore transient write errors
        }
    }

    override fun load(): GameState? {
        if (!saveFile.exists()) return null
        return try {
            val root = JSONObject(saveFile.readText())
            deserializeFromJson(root)?.let { loaded ->
                if (loaded.settings.deviceId.isBlank()) {
                    val generatedId = "dev_" + UUID.randomUUID().toString().replace("-", "").take(10)
                    loaded.copy(settings = loaded.settings.copy(deviceId = generatedId))
                } else {
                    loaded
                }
            }
        } catch (_: Exception) {
            null
        }
    }

    companion object {
        fun serializeToJson(state: GameState, includeSettings: Boolean = true): JSONObject {
            return JSONObject().apply {
                put("gameplayMode", state.gameplayMode.name)
                put("credits", state.credits)
                put("currentSystemId", state.currentSystemId)
                put("homeCitadelSystemId", state.homeCitadelSystemId)
                put("currentSiteId", state.currentSiteId)
                put("currentSiteName", state.currentSiteName)
                put("flightMode", state.flightMode.name)
                put("shipX", state.shipX.toDouble())
                put("shipY", state.shipY.toDouble())
                put("shipZ", state.shipZ.toDouble())
                put("shipYaw", state.shipYaw.toDouble())
                put("dronesDeployed", state.dronesDeployed)
                put("afkMiningActive", state.afkMiningActive)
                put("friendlyFireWarningAccepted", state.friendlyFireWarningAccepted)
                put("lastActiveAtMs", if (state.lastActiveAtMs > 0L) state.lastActiveAtMs else System.currentTimeMillis())
                put("activeShipId", state.activeShipId)
                put("ownedShipIds", JSONArray(state.ownedShipIds.toList()))
                put("insuredShipIds", JSONArray(state.insuredShipIds.toList()))
                put("autoInsureShips", state.autoInsureShips)
                put("ownedModuleIds", JSONArray(state.ownedModuleIds))
                put("hasWonGame", state.hasWonGame)
                put("saveUpdatedAtMs", state.saveUpdatedAtMs)
                put("syncRevision", state.syncRevision)

                put("shipFittings", JSONObject().apply {
                    state.shipFittings.forEach { (shipId, mods) ->
                        put(shipId, JSONArray(mods))
                    }
                })

                put("oreHold", mapToJson(state.oreHold.mapKeys { it.key.name }))
                put("moonHold", mapToJson(state.moonHold.mapKeys { it.key.name }))
                put("lootHold", mapToJson(state.lootHold.mapKeys { it.key.name }))
                put("hangarOres", mapToJson(state.hangarOres.mapKeys { it.key.name }))
                put("hangarMinerals", mapToJson(state.hangarMinerals.mapKeys { it.key.name }))
                put("hangarMoonOres", mapToJson(state.hangarMoonOres.mapKeys { it.key.name }))
                put("hangarLoot", mapToJson(state.hangarLoot.mapKeys { it.key.name }))

                put("skillLevels", mapToJson(state.skillLevels.mapKeys { it.key.name }))
                put("activeTrainings", JSONArray().apply {
                    state.activeTrainings.forEach { tr ->
                        put(JSONObject().apply {
                            put("skill", tr.skill.name)
                            put("targetLevel", tr.targetLevel)
                            put("endsAtMs", tr.endsAtMs)
                        })
                    }
                })
                state.activeTrainings.firstOrNull()?.let { tr ->
                    put("activeTraining", JSONObject().apply {
                        put("skill", tr.skill.name)
                        put("targetLevel", tr.targetLevel)
                        put("endsAtMs", tr.endsAtMs)
                    })
                }

                put("manufacturingJobs", JSONArray().apply {
                    state.manufacturingJobs.forEach { job ->
                        put(JSONObject().apply {
                            put("id", job.id)
                            put("recipeId", job.recipeId)
                            put("quantity", job.quantity)
                            put("startedAtMs", job.startedAtMs)
                            put("endsAtMs", job.endsAtMs)
                            put("completed", job.completed)
                        })
                    }
                })

                put("scannedMoonIds", JSONArray(state.scannedMoonIds.toList()))
                put("discoveredSiteIds", JSONArray(state.discoveredSiteIds.toList()))
                put("moonExtractors", JSONArray().apply {
                    state.moonExtractors.values.forEach { ex ->
                        put(JSONObject().apply {
                            put("moonId", ex.moonId)
                            put("systemId", ex.systemId)
                            put("moonName", ex.moonName)
                            put("oreType", ex.oreType.name)
                            put("richness", ex.richness.toDouble())
                            put("level", ex.level)
                            put("storedUnits", ex.storedUnits)
                            put("maxStorageUnits", ex.maxStorageUnits)
                            put("lastTickMs", ex.lastTickMs)
                        })
                    }
                })

                put("conqueredSystems", JSONArray().apply {
                    state.conqueredSystems.values.forEach { cs ->
                        put(JSONObject().apply {
                            put("systemId", cs.systemId)
                            put("hasOutpost", cs.hasOutpost)
                            put("oreUpgradeLevel", cs.oreUpgradeLevel)
                            put("anomalyUpgradeLevel", cs.anomalyUpgradeLevel)
                            put("defenseLevel", cs.defenseLevel)
                            put("lastTaxMs", cs.lastTaxMs)
                        })
                    }
                })

                put("wealth", JSONObject().apply {
                    put("lifetimeMiningCr", state.wealth.lifetimeMiningCr)
                    put("lifetimeRattingCr", state.wealth.lifetimeRattingCr)
                    put("lifetimeMoonCr", state.wealth.lifetimeMoonCr)
                    put("lifetimeStashCr", state.wealth.lifetimeStashCr)
                    put("lifetimeConquestCr", state.wealth.lifetimeConquestCr)
                    put("lifetimeIndustryCr", state.wealth.lifetimeIndustryCr)
                    put("totalOreMinedM3", state.wealth.totalOreMinedM3)
                    put("totalRatsDestroyed", state.wealth.totalRatsDestroyed)
                    put("totalStashesCracked", state.wealth.totalStashesCracked)
                    put("totalLootDrops", state.wealth.totalLootDrops)
                })

                if (includeSettings) {
                    put("settings", JSONObject().apply {
                        put("hudScale", state.settings.hudScale.toDouble())
                        put("targetFps", state.settings.targetFps)
                        put("batterySaver", state.settings.batterySaver)
                        put("autoMineNext", state.settings.autoMineNext)
                        put("orbitRangeKm", state.settings.orbitRangeKm.toDouble())
                        put("ambientMusicEnabled", state.settings.ambientMusicEnabled)
                        put("ambientMusicVolume", state.settings.ambientMusicVolume.toDouble())
                        put("sfxEnabled", state.settings.sfxEnabled)
                        put("chatSoundEnabled", state.settings.chatSoundEnabled)
                        put("sfxVolume", state.settings.sfxVolume.toDouble())
                        put("syncServerUrl", state.settings.syncServerUrl)
                        put("syncProfileId", state.settings.syncProfileId)
                        put("syncKey", state.settings.syncKey)
                        put("autoSyncEnabled", state.settings.autoSyncEnabled)
                        put("deviceId", state.settings.deviceId)
                        put("gameJoltUsername", state.settings.gameJoltUsername)
                        put("gameJoltToken", state.settings.gameJoltToken)
                        put("gameJoltPrivateKey", state.settings.gameJoltPrivateKey)
                        put("postProcessQuality", state.settings.postProcessQuality)
                        put("bloomEnabled", state.settings.bloomEnabled)
                        put("bloomIntensity", state.settings.bloomIntensity.toDouble())
                        put("chromaticAberrationEnabled", state.settings.chromaticAberrationEnabled)
                        put("chromaticAberrationIntensity", state.settings.chromaticAberrationIntensity.toDouble())
                        put("vignetteEnabled", state.settings.vignetteEnabled)
                        put("vignetteIntensity", state.settings.vignetteIntensity.toDouble())
                        put("filmGrainEnabled", state.settings.filmGrainEnabled)
                        put("filmGrainIntensity", state.settings.filmGrainIntensity.toDouble())
                        put("colorGradingEnabled", state.settings.colorGradingEnabled)
                        put("colorGradingPreset", state.settings.colorGradingPreset)
                        put("colorGradingIntensity", state.settings.colorGradingIntensity.toDouble())
                        put("ssaoEnabled", state.settings.ssaoEnabled)
                        put("ssaoIntensity", state.settings.ssaoIntensity.toDouble())
                        put("motionBlurEnabled", state.settings.motionBlurEnabled)
                        put("motionBlurIntensity", state.settings.motionBlurIntensity.toDouble())
                        put("lensFlareEnabled", state.settings.lensFlareEnabled)
                        put("lensFlareIntensity", state.settings.lensFlareIntensity.toDouble())
                        put("depthOfFieldEnabled", state.settings.depthOfFieldEnabled)
                        put("depthOfFieldIntensity", state.settings.depthOfFieldIntensity.toDouble())
                        put("godRaysEnabled", state.settings.godRaysEnabled)
                        put("godRaysIntensity", state.settings.godRaysIntensity.toDouble())
                    })
                }
                put("playerPortraitId", state.playerPortraitId)
                put("wingmanHired", state.wingmanHired)
                put("wingmanGender", state.wingmanGender)
                put("wingmanName", state.wingmanName)
                put("wingmanPortraitId", state.wingmanPortraitId)
                put("wingmanLoyaltyRank", state.wingmanLoyaltyRank)
                put("wingmanRunsCompleted", state.wingmanRunsCompleted)
                put("wingmanRunStartCredits", state.wingmanRunStartCredits)
                put("wingmanTotalPaidCr", state.wingmanTotalPaidCr)
                put("hasSeenPoliceStandingJumpWarning", state.hasSeenPoliceStandingJumpWarning)
                put("completedContractsCount", state.completedContractsCount)
                put("contractStreak", state.contractStreak)
                put("agentStanding", state.agentStanding.toDouble())
                put("lastLoginBonusDate", state.lastLoginBonusDate)
                put("loginStreakDays", state.loginStreakDays)
                put("regionStandings", JSONObject().apply {
                    state.regionStandings.forEach { (k, v) -> put(k, v) }
                })
                put("contracts", JSONArray().apply {
                    state.contracts.forEach { c ->
                        put(JSONObject().apply {
                            put("id", c.id)
                            put("title", c.title)
                            put("description", c.description)
                            put("type", c.type.name)
                            put("tier", c.tier)
                            put("targetAmount", c.targetAmount)
                            put("currentAmount", c.currentAmount)
                            put("rewardCr", c.rewardCr)
                            if (c.bonusMineral != null) put("bonusMineral", c.bonusMineral.name)
                            put("bonusMineralQty", c.bonusMineralQty)
                            put("skillBoostSeconds", c.skillBoostSeconds)
                            put("standingGain", c.standingGain.toDouble())
                            put("accepted", c.accepted)
                        })
                    }
                })
                put("leasedShips", JSONArray().apply {
                    state.leasedShips.values.forEach { ls ->
                        put(JSONObject().apply {
                            put("shipId", ls.shipId)
                            put("lesseeName", ls.lesseeName)
                            put("startedAtMs", ls.startedAtMs)
                            put("endsAtMs", ls.endsAtMs)
                            put("ratePerHourCr", ls.ratePerHourCr)
                            put("accruedCr", ls.accruedCr)
                            put("lastTickMs", ls.lastTickMs)
                        })
                    }
                })
                put("hiredForemen", JSONArray().apply {
                    state.hiredForemen.forEach { fm ->
                        put(JSONObject().apply {
                            put("id", fm.id)
                            put("tierId", fm.tierId)
                            put("foremanName", fm.foremanName)
                            put("crewTitle", fm.crewTitle)
                            put("systemId", fm.systemId)
                            put("targetOre", fm.targetOre.name)
                            put("active", fm.active)
                            put("unitsPerMinute", fm.unitsPerMinute)
                            put("upkeepPerMinuteCr", fm.upkeepPerMinuteCr)
                            put("totalUnitsMined", fm.totalUnitsMined)
                            put("lastTickMs", fm.lastTickMs)
                            put("partialUnitCarry", fm.partialUnitCarry)
                        })
                    }
                })
                put("claimedVeteranRewardIds", JSONArray(state.claimedVeteranRewardIds.toList()))
                put("unlockedTrophyIds", JSONArray(state.unlockedTrophyIds.toList()))
            }
        }

        fun deserializeFromJson(root: JSONObject): GameState? {
            return try {
                val ownedShips = mutableSetOf<String>()
                root.optJSONArray("ownedShipIds")?.let { arr ->
                    for (i in 0 until arr.length()) ownedShips.add(arr.getString(i))
                }
                if (ownedShips.isEmpty()) ownedShips.add("corvette_drifter")

                val ownedMods = mutableListOf<String>()
                root.optJSONArray("ownedModuleIds")?.let { arr ->
                    for (i in 0 until arr.length()) ownedMods.add(arr.getString(i))
                }

                val fittings = mutableMapOf<String, List<String>>()
                root.optJSONObject("shipFittings")?.let { obj ->
                    obj.keys().forEach { shipId ->
                        val arr = obj.getJSONArray(shipId)
                        val list = mutableListOf<String>()
                        for (i in 0 until arr.length()) list.add(arr.getString(i))
                        fittings[shipId] = list
                    }
                }

                val skills = SkillType.entries.associateWith { 1 }.toMutableMap()
                root.optJSONObject("skillLevels")?.let { obj ->
                    obj.keys().forEach { k ->
                        val sk = parseSkillType(k)
                        if (sk != null) {
                            skills[sk] = obj.optInt(k, 1).coerceIn(1, 5)
                        }
                    }
                }

                val trainings = mutableListOf<SkillTrainingState>()
                val trainingsArr = root.optJSONArray("activeTrainings")
                if (trainingsArr != null) {
                    for (i in 0 until trainingsArr.length()) {
                        val obj = trainingsArr.optJSONObject(i) ?: continue
                        val sk = parseSkillType(obj.optString("skill", "")) ?: continue
                        runCatching {
                            SkillTrainingState(
                                skill = sk,
                                targetLevel = obj.getInt("targetLevel"),
                                endsAtMs = obj.getLong("endsAtMs")
                            )
                        }.getOrNull()?.let { trainings.add(it) }
                    }
                } else {
                    root.optJSONObject("activeTraining")?.let { obj ->
                        val sk = parseSkillType(obj.optString("skill", ""))
                        if (sk != null) {
                            runCatching {
                                SkillTrainingState(
                                    skill = sk,
                                    targetLevel = obj.getInt("targetLevel"),
                                    endsAtMs = obj.getLong("endsAtMs")
                                )
                            }.getOrNull()?.let { trainings.add(it) }
                        }
                    }
                }

                val mfgJobs = mutableListOf<ManufacturingJob>()
                root.optJSONArray("manufacturingJobs")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.optJSONObject(i) ?: continue
                        val recipeId = o.optString("recipeId", "")
                        if (!ManufacturingCatalog.recipeById.containsKey(recipeId)) continue
                        mfgJobs.add(
                            ManufacturingJob(
                                id = o.optString("id", "job_$i"),
                                recipeId = recipeId,
                                quantity = o.optInt("quantity", 1).coerceAtLeast(1),
                                startedAtMs = o.optLong("startedAtMs", System.currentTimeMillis()),
                                endsAtMs = o.optLong("endsAtMs", System.currentTimeMillis()),
                                completed = o.optBoolean("completed", false)
                            )
                        )
                    }
                }

                val scannedMoons = mutableSetOf<String>()
                root.optJSONArray("scannedMoonIds")?.let { arr ->
                    for (i in 0 until arr.length()) scannedMoons.add(arr.getString(i))
                }
                val discoveredSites = mutableSetOf<String>()
                root.optJSONArray("discoveredSiteIds")?.let { arr ->
                    for (i in 0 until arr.length()) discoveredSites.add(arr.getString(i))
                }

                val extractors = mutableMapOf<String, MoonExtractorState>()
                root.optJSONArray("moonExtractors")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.getJSONObject(i)
                        val ore = parseMoonOreType(o.optString("oreType", "")) ?: continue
                        val ex = MoonExtractorState(
                            moonId = o.getString("moonId"),
                            systemId = o.getString("systemId"),
                            moonName = o.getString("moonName"),
                            oreType = ore,
                            richness = o.optDouble("richness", 1.0).toFloat(),
                            level = o.optInt("level", 1),
                            storedUnits = o.optInt("storedUnits", 0),
                            maxStorageUnits = o.optInt("maxStorageUnits", 250),
                            lastTickMs = o.optLong("lastTickMs", System.currentTimeMillis())
                        )
                        extractors[ex.moonId] = ex
                    }
                }

                val conquered = mutableMapOf<String, ConqueredSystemState>()
                root.optJSONArray("conqueredSystems")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.getJSONObject(i)
                        val cs = ConqueredSystemState(
                            systemId = o.getString("systemId"),
                            hasOutpost = o.optBoolean("hasOutpost", false),
                            oreUpgradeLevel = o.optInt("oreUpgradeLevel", 0),
                            anomalyUpgradeLevel = o.optInt("anomalyUpgradeLevel", 0),
                            defenseLevel = o.optInt("defenseLevel", 0),
                            lastTaxMs = o.optLong("lastTaxMs", System.currentTimeMillis())
                        )
                        conquered[cs.systemId] = cs
                    }
                }

                val wObj = root.optJSONObject("wealth")
                val wealth = if (wObj != null) {
                    WealthStats(
                        lifetimeMiningCr = wObj.optLong("lifetimeMiningCr", 0L),
                        lifetimeRattingCr = wObj.optLong("lifetimeRattingCr", 0L),
                        lifetimeMoonCr = wObj.optLong("lifetimeMoonCr", 0L),
                        lifetimeStashCr = wObj.optLong("lifetimeStashCr", 0L),
                        lifetimeConquestCr = wObj.optLong("lifetimeConquestCr", 0L),
                        lifetimeIndustryCr = wObj.optLong("lifetimeIndustryCr", 0L),
                        sessionEarnedCr = 0L,
                        sessionStartMs = System.currentTimeMillis(),
                        totalOreMinedM3 = wObj.optDouble("totalOreMinedM3", 0.0),
                        totalRatsDestroyed = wObj.optInt("totalRatsDestroyed", 0),
                        totalStashesCracked = wObj.optInt("totalStashesCracked", 0),
                        totalLootDrops = wObj.optInt("totalLootDrops", 0)
                    )
                } else WealthStats()

                val sObj = root.optJSONObject("settings")
                val settings = if (sObj != null) {
                    GameSettings(
                        hudScale = sObj.optDouble("hudScale", 1.05).toFloat().coerceIn(0.75f, 1.75f),
                        targetFps = sObj.optInt("targetFps", 60).coerceIn(24, 60),
                        batterySaver = sObj.optBoolean("batterySaver", true),
                        autoMineNext = sObj.optBoolean("autoMineNext", true),
                        orbitRangeKm = sObj.optDouble("orbitRangeKm", 10.0).toFloat(),
                        ambientMusicEnabled = sObj.optBoolean("ambientMusicEnabled", true),
                        ambientMusicVolume = sObj.optDouble("ambientMusicVolume", 0.12).toFloat().coerceIn(0f, 1f),
                        sfxEnabled = sObj.optBoolean("sfxEnabled", true),
                        chatSoundEnabled = sObj.optBoolean("chatSoundEnabled", true),
                        sfxVolume = sObj.optDouble("sfxVolume", 0.18).toFloat().coerceIn(0f, 1f),
                        syncServerUrl = sObj.optString("syncServerUrl", ""),
                        syncProfileId = sObj.optString("syncProfileId", "default").ifBlank { "default" },
                        syncKey = sObj.optString("syncKey", ""),
                        autoSyncEnabled = sObj.optBoolean("autoSyncEnabled", true),
                        deviceId = sObj.optString("deviceId", ""),
                        gameJoltUsername = sObj.optString("gameJoltUsername", ""),
                        gameJoltToken = sObj.optString("gameJoltToken", ""),
                        gameJoltPrivateKey = sObj.optString("gameJoltPrivateKey", ""),
                        postProcessQuality = sObj.optInt("postProcessQuality", 2).coerceIn(0, 4),
                        bloomEnabled = sObj.optBoolean("bloomEnabled", true),
                        bloomIntensity = sObj.optDouble("bloomIntensity", 0.72).toFloat().coerceIn(0f, 1.8f),
                        chromaticAberrationEnabled = sObj.optBoolean("chromaticAberrationEnabled", true),
                        chromaticAberrationIntensity = sObj.optDouble("chromaticAberrationIntensity", 0.28).toFloat().coerceIn(0f, 1f),
                        vignetteEnabled = sObj.optBoolean("vignetteEnabled", true),
                        vignetteIntensity = sObj.optDouble("vignetteIntensity", 0.38).toFloat().coerceIn(0f, 1f),
                        filmGrainEnabled = sObj.optBoolean("filmGrainEnabled", true),
                        filmGrainIntensity = sObj.optDouble("filmGrainIntensity", 0.18).toFloat().coerceIn(0f, 1f),
                        colorGradingEnabled = sObj.optBoolean("colorGradingEnabled", true),
                        colorGradingPreset = sObj.optInt("colorGradingPreset", 0).coerceIn(0, 4),
                        colorGradingIntensity = sObj.optDouble("colorGradingIntensity", 0.65).toFloat().coerceIn(0f, 1f),
                        ssaoEnabled = sObj.optBoolean("ssaoEnabled", true),
                        ssaoIntensity = sObj.optDouble("ssaoIntensity", 0.55).toFloat().coerceIn(0f, 1f),
                        motionBlurEnabled = sObj.optBoolean("motionBlurEnabled", true),
                        motionBlurIntensity = sObj.optDouble("motionBlurIntensity", 0.40).toFloat().coerceIn(0f, 1f),
                        lensFlareEnabled = sObj.optBoolean("lensFlareEnabled", true),
                        lensFlareIntensity = sObj.optDouble("lensFlareIntensity", 0.55).toFloat().coerceIn(0f, 1f),
                        depthOfFieldEnabled = sObj.optBoolean("depthOfFieldEnabled", true),
                        depthOfFieldIntensity = sObj.optDouble("depthOfFieldIntensity", 0.28).toFloat().coerceIn(0f, 1f),
                        godRaysEnabled = sObj.optBoolean("godRaysEnabled", true),
                        godRaysIntensity = sObj.optDouble("godRaysIntensity", 0.55).toFloat().coerceIn(0f, 1f)
                    )
                } else GameSettings()

                val activeShipId = root.optString("activeShipId", "corvette_drifter")
                    .takeIf { GameCatalog.shipById.containsKey(it) } ?: "corvette_drifter"
                val sysId = root.optString("currentSystemId", "helios_prime")
                    .takeIf { GalaxyMap.systemById.containsKey(it) } ?: "helios_prime"
                val homeId = root.optString("homeCitadelSystemId", "helios_prime")
                    .takeIf { GalaxyMap.systemById.containsKey(it) } ?: "helios_prime"

                val savedSiteId = root.optString("currentSiteId", "")
                val rawSiteName = root.optString("currentSiteName", "")
                val savedSiteName = sanitizeSiteName(rawSiteName).ifBlank {
                    GalaxyMap.systemById[sysId]?.stationName ?: ""
                }
                val savedFlightMode = parseEnumNormalized(
                    root.optString("flightMode", FlightMode.IDLE.name),
                    FlightMode.entries
                ) ?: FlightMode.IDLE

                val savedMode = parseEnumNormalized(
                    root.optString("gameplayMode", GameplayMode.NORMAL.name),
                    GameplayMode.entries
                ) ?: GameplayMode.NORMAL

                val regionStandings = mutableMapOf<String, Int>()
                root.optJSONObject("regionStandings")?.let { obj ->
                    obj.keys().forEach { k -> regionStandings[k] = obj.optInt(k, 0) }
                }

                val leasedShips = mutableMapOf<String, ShipLeaseState>()
                root.optJSONArray("leasedShips")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.optJSONObject(i) ?: continue
                        val shipId = o.optString("shipId", "")
                        if (shipId.isBlank()) continue
                        leasedShips[shipId] = ShipLeaseState(
                            shipId = shipId,
                            lesseeName = o.optString("lesseeName", ""),
                            startedAtMs = o.optLong("startedAtMs", 0L),
                            endsAtMs = o.optLong("endsAtMs", 0L),
                            ratePerHourCr = o.optLong("ratePerHourCr", 0L),
                            accruedCr = o.optLong("accruedCr", 0L),
                            lastTickMs = o.optLong("lastTickMs", System.currentTimeMillis())
                        )
                    }
                }

                val hiredForemen = mutableListOf<HiredForemanCrew>()
                root.optJSONArray("hiredForemen")?.let { arr ->
                    for (i in 0 until arr.length()) {
                        val o = arr.optJSONObject(i) ?: continue
                        val id = o.optString("id", "")
                        val tierId = o.optString("tierId", "")
                        if (id.isBlank() || tierId.isBlank()) continue
                        hiredForemen.add(
                            HiredForemanCrew(
                                id = id,
                                tierId = tierId,
                                foremanName = o.optString("foremanName", ""),
                                crewTitle = o.optString("crewTitle", ""),
                                systemId = o.optString("systemId", "helios_prime"),
                                targetOre = parseOreType(o.optString("targetOre", "")) ?: OreType.VELDITE,
                                active = o.optBoolean("active", true),
                                unitsPerMinute = o.optInt("unitsPerMinute", 180).coerceAtLeast(1),
                                upkeepPerMinuteCr = o.optLong("upkeepPerMinuteCr", 15_000L).coerceAtLeast(0L),
                                totalUnitsMined = o.optLong("totalUnitsMined", 0L).coerceAtLeast(0L),
                                lastTickMs = o.optLong("lastTickMs", System.currentTimeMillis()),
                                partialUnitCarry = o.optDouble("partialUnitCarry", 0.0)
                            )
                        )
                    }
                }

                GameState(
                    gameplayMode = savedMode,
                    credits = root.optLong("credits", 5_000L),
                    currentSystemId = sysId,
                    homeCitadelSystemId = homeId,
                    currentSiteId = savedSiteId.ifBlank { "station_$sysId" },
                    currentSiteName = savedSiteName,
                    flightMode = savedFlightMode,
                    shipX = root.optDouble("shipX", 0.0).toFloat(),
                    shipY = root.optDouble("shipY", 0.0).toFloat(),
                    shipZ = root.optDouble("shipZ", 4.5).toFloat(),
                    shipYaw = root.optDouble("shipYaw", 0.0).toFloat(),
                    dronesDeployed = root.optBoolean("dronesDeployed", true),
                    afkMiningActive = root.optBoolean("afkMiningActive", false),
                    friendlyFireWarningAccepted = root.optBoolean("friendlyFireWarningAccepted", false),
                    lastActiveAtMs = root.optLong("lastActiveAtMs", root.optLong("saveUpdatedAtMs", 0L)),
                    activeShipId = activeShipId,
                    ownedShipIds = ownedShips,
                    insuredShipIds = readStringSet(root.optJSONArray("insuredShipIds")),
                    autoInsureShips = root.optBoolean("autoInsureShips", true),
                    ownedModuleIds = ownedMods,
                    shipFittings = fittings,
                    oreHold = jsonToEnumMap(root.optJSONObject("oreHold")) { parseOreType(it) },
                    moonHold = jsonToEnumMap(root.optJSONObject("moonHold")) { parseMoonOreType(it) },
                    lootHold = jsonToEnumMap(root.optJSONObject("lootHold")) { parseEnumNormalized(it, LootItemType.entries) },
                    hangarOres = jsonToEnumMap(root.optJSONObject("hangarOres")) { parseOreType(it) },
                    hangarMinerals = jsonToEnumMap(root.optJSONObject("hangarMinerals")) { parseMineralType(it) },
                    hangarMoonOres = jsonToEnumMap(root.optJSONObject("hangarMoonOres")) { parseMoonOreType(it) },
                    hangarLoot = jsonToEnumMap(root.optJSONObject("hangarLoot")) { parseEnumNormalized(it, LootItemType.entries) },
                    skillLevels = skills,
                    activeTrainings = trainings,
                    manufacturingJobs = mfgJobs,
                    scannedMoonIds = scannedMoons,
                    discoveredSiteIds = discoveredSites,
                    moonExtractors = extractors,
                    conqueredSystems = conquered,
                    regionStandings = regionStandings,
                    hasSeenPoliceStandingJumpWarning = root.optBoolean("hasSeenPoliceStandingJumpWarning", false),
                    wealth = wealth,
                    settings = settings,
                    hasWonGame = root.optBoolean("hasWonGame", false),
                    playerPortraitId = root.optInt("playerPortraitId", 0).coerceIn(0, 7),
                    wingmanHired = root.optBoolean("wingmanHired", false),
                    wingmanGender = root.optString("wingmanGender", "Female").ifBlank { "Female" },
                    wingmanName = root.optString("wingmanName", "Sera Vance").ifBlank { "Sera Vance" },
                    wingmanPortraitId = root.optInt("wingmanPortraitId", 4).coerceIn(0, 7),
                    wingmanLoyaltyRank = root.optInt("wingmanLoyaltyRank", 1).coerceIn(1, 10),
                    wingmanRunsCompleted = root.optInt("wingmanRunsCompleted", 0),
                    wingmanRunStartCredits = root.optLong("wingmanRunStartCredits", 0L),
                    wingmanTotalPaidCr = root.optLong("wingmanTotalPaidCr", 0L),
                    completedContractsCount = root.optInt("completedContractsCount", 0),
                    contractStreak = root.optInt("contractStreak", 0),
                    contracts = run {
                        val arr = root.optJSONArray("contracts")
                        if (arr != null) {
                            buildList {
                                for (i in 0 until arr.length()) {
                                    val obj = arr.optJSONObject(i) ?: continue
                                    val id = obj.optString("id", "")
                                    if (id.isBlank()) continue
                                    val cType = runCatching {
                                        ContractType.valueOf(obj.optString("type", "MINING_QUOTA").uppercase())
                                    }.getOrDefault(ContractType.MINING_QUOTA)
                                    val bmName = obj.optString("bonusMineral", "")
                                    val bonusMin = if (bmName.isNotBlank()) {
                                        runCatching { MineralType.valueOf(bmName.uppercase()) }.getOrNull()
                                    } else null
                                    add(
                                        AgentContract(
                                            id = id,
                                            title = obj.optString("title", ""),
                                            description = obj.optString("description", ""),
                                            type = cType,
                                            tier = obj.optInt("tier", 1).coerceIn(1, 3),
                                            targetAmount = obj.optInt("targetAmount", 1).coerceAtLeast(1),
                                            currentAmount = obj.optInt("currentAmount", 0).coerceAtLeast(0),
                                            rewardCr = obj.optLong("rewardCr", 0L),
                                            bonusMineral = bonusMin,
                                            bonusMineralQty = obj.optInt("bonusMineralQty", 0).coerceAtLeast(0),
                                            skillBoostSeconds = obj.optInt("skillBoostSeconds", 0).coerceAtLeast(0),
                                            standingGain = obj.optDouble("standingGain", 0.25).toFloat(),
                                            accepted = obj.optBoolean("accepted", false)
                                        )
                                    )
                                }
                            }
                        } else emptyList()
                    },
                    agentStanding = root.optDouble("agentStanding", 0.0).toFloat(),
                    lastLoginBonusDate = root.optString("lastLoginBonusDate", ""),
                    loginStreakDays = root.optInt("loginStreakDays", 0),
                    leasedShips = leasedShips,
                    hiredForemen = hiredForemen,
                    claimedVeteranRewardIds = readStringSet(root.optJSONArray("claimedVeteranRewardIds")),
                    unlockedTrophyIds = readStringSet(root.optJSONArray("unlockedTrophyIds")),
                    saveUpdatedAtMs = root.optLong("saveUpdatedAtMs", 0L),
                    syncRevision = root.optInt("syncRevision", 0)
                )
            } catch (_: Exception) {
                null
            }
        }

        fun mergeStates(a: GameState, b: GameState): GameState {
            val primary = when {
                b.syncRevision != a.syncRevision -> if (b.syncRevision > a.syncRevision) b else a
                else -> if (b.saveUpdatedAtMs >= a.saveUpdatedAtMs) b else a
            }

            val mergedSkills = SkillType.entries.associateWith { st ->
                maxOf(a.skillLevels[st] ?: 1, b.skillLevels[st] ?: 1)
            }

            fun <K> mergeMapMax(m1: Map<K, Int>, m2: Map<K, Int>): Map<K, Int> {
                val keys = m1.keys + m2.keys
                return keys.associateWith { k -> maxOf(m1[k] ?: 0, m2[k] ?: 0) }.filterValues { it > 0 }
            }

            val mergedFittings = (a.shipFittings.keys + b.shipFittings.keys).associateWith { shipId ->
                b.shipFittings[shipId] ?: a.shipFittings[shipId] ?: emptyList()
            }

            val mergedMoons = (a.moonExtractors.keys + b.moonExtractors.keys).associateWith { moonId ->
                val exA = a.moonExtractors[moonId]
                val exB = b.moonExtractors[moonId]
                when {
                    exA == null -> exB!!
                    exB == null -> exA
                    else -> exA.copy(
                        level = maxOf(exA.level, exB.level),
                        storedUnits = maxOf(exA.storedUnits, exB.storedUnits),
                        lastTickMs = maxOf(exA.lastTickMs, exB.lastTickMs)
                    )
                }
            }

            val mergedConquered = (a.conqueredSystems.keys + b.conqueredSystems.keys).associateWith { sysId ->
                val csA = a.conqueredSystems[sysId]
                val csB = b.conqueredSystems[sysId]
                when {
                    csA == null -> csB!!
                    csB == null -> csA
                    else -> csA.copy(
                        hasOutpost = csA.hasOutpost || csB.hasOutpost,
                        oreUpgradeLevel = maxOf(csA.oreUpgradeLevel, csB.oreUpgradeLevel),
                        anomalyUpgradeLevel = maxOf(csA.anomalyUpgradeLevel, csB.anomalyUpgradeLevel),
                        defenseLevel = maxOf(csA.defenseLevel, csB.defenseLevel),
                        lastTaxMs = maxOf(csA.lastTaxMs, csB.lastTaxMs)
                    )
                }
            }

            val now = System.currentTimeMillis()
            val mergedTrainings = (a.activeTrainings + b.activeTrainings)
                .filter { it.endsAtMs > now }
                .distinctBy { it.skill }

            val mergedJobs = (a.manufacturingJobs + b.manufacturingJobs)
                .distinctBy { it.id }

            val mergedWealth = WealthStats(
                lifetimeMiningCr = maxOf(a.wealth.lifetimeMiningCr, b.wealth.lifetimeMiningCr),
                lifetimeRattingCr = maxOf(a.wealth.lifetimeRattingCr, b.wealth.lifetimeRattingCr),
                lifetimeMoonCr = maxOf(a.wealth.lifetimeMoonCr, b.wealth.lifetimeMoonCr),
                lifetimeStashCr = maxOf(a.wealth.lifetimeStashCr, b.wealth.lifetimeStashCr),
                lifetimeConquestCr = maxOf(a.wealth.lifetimeConquestCr, b.wealth.lifetimeConquestCr),
                lifetimeIndustryCr = maxOf(a.wealth.lifetimeIndustryCr, b.wealth.lifetimeIndustryCr),
                sessionEarnedCr = maxOf(a.wealth.sessionEarnedCr, b.wealth.sessionEarnedCr),
                sessionStartMs = minOf(a.wealth.sessionStartMs, b.wealth.sessionStartMs),
                totalOreMinedM3 = maxOf(a.wealth.totalOreMinedM3, b.wealth.totalOreMinedM3),
                totalRatsDestroyed = maxOf(a.wealth.totalRatsDestroyed, b.wealth.totalRatsDestroyed),
                totalStashesCracked = maxOf(a.wealth.totalStashesCracked, b.wealth.totalStashesCracked),
                totalLootDrops = maxOf(a.wealth.totalLootDrops, b.wealth.totalLootDrops)
            )

            return primary.copy(
                credits = maxOf(a.credits, b.credits),
                ownedShipIds = a.ownedShipIds + b.ownedShipIds,
                ownedModuleIds = (a.ownedModuleIds + b.ownedModuleIds).distinct(),
                shipFittings = mergedFittings,
                oreHold = mergeMapMax(a.oreHold, b.oreHold),
                moonHold = mergeMapMax(a.moonHold, b.moonHold),
                lootHold = mergeMapMax(a.lootHold, b.lootHold),
                hangarOres = mergeMapMax(a.hangarOres, b.hangarOres),
                hangarMinerals = mergeMapMax(a.hangarMinerals, b.hangarMinerals),
                hangarMoonOres = mergeMapMax(a.hangarMoonOres, b.hangarMoonOres),
                hangarLoot = mergeMapMax(a.hangarLoot, b.hangarLoot),
                skillLevels = mergedSkills,
                activeTrainings = mergedTrainings,
                manufacturingJobs = mergedJobs,
                scannedMoonIds = a.scannedMoonIds + b.scannedMoonIds,
                discoveredSiteIds = a.discoveredSiteIds + b.discoveredSiteIds,
                moonExtractors = mergedMoons,
                conqueredSystems = mergedConquered,
                wealth = mergedWealth,
                hasWonGame = a.hasWonGame || b.hasWonGame,
                playerPortraitId = if (primary.playerPortraitId != 0) primary.playerPortraitId else if (a.playerPortraitId != 0) a.playerPortraitId else b.playerPortraitId,
                claimedVeteranRewardIds = a.claimedVeteranRewardIds + b.claimedVeteranRewardIds,
                unlockedTrophyIds = a.unlockedTrophyIds + b.unlockedTrophyIds,
                saveUpdatedAtMs = maxOf(a.saveUpdatedAtMs, b.saveUpdatedAtMs, now),
                syncRevision = maxOf(a.syncRevision, b.syncRevision),
                lastActiveAtMs = maxOf(a.lastActiveAtMs, b.lastActiveAtMs, now)
            )
        }

        private val starterShipIds = setOf("barge_frostbite", "corvette_drifter")

        fun computeProgressScore(state: GameState): Long {
            val shipBonus = state.ownedShipIds.count { it !in starterShipIds } * 25_000L
            val skillBonus = state.skillLevels.values.sumOf { ((it - 1).coerceAtLeast(0)) * 5_000L }
            val extBonus = state.moonExtractors.size * 12_500L
            val sovBonus = state.conqueredSystems.size * 200_000L
            val lifetime = state.wealth.lifetimeMiningCr +
                state.wealth.lifetimeRattingCr +
                state.wealth.lifetimeMoonCr +
                state.wealth.lifetimeStashCr +
                state.wealth.lifetimeConquestCr +
                state.wealth.lifetimeIndustryCr
            val mfgBonus = state.manufacturingJobs.size * 20_000L
            val cargoCount = state.oreHold.values.sum() +
                state.moonHold.values.sum() +
                state.lootHold.values.sum() +
                state.hangarOres.values.sum() +
                state.hangarMinerals.values.sum() +
                state.hangarMoonOres.values.sum() +
                state.hangarLoot.values.sum()
            return (state.credits + shipBonus + skillBonus + extBonus + sovBonus + mfgBonus + lifetime + cargoCount * 10L)
                .coerceAtLeast(0L)
        }

        fun hasMeaningfulProgress(state: GameState): Boolean {
            val lifetime = state.wealth.lifetimeMiningCr +
                state.wealth.lifetimeRattingCr +
                state.wealth.lifetimeMoonCr +
                state.wealth.lifetimeStashCr +
                state.wealth.lifetimeConquestCr +
                state.wealth.lifetimeIndustryCr
            return computeProgressScore(state) > 5_000_000L ||
                state.ownedShipIds.any { it !in starterShipIds } ||
                lifetime > 0L ||
                state.activeTrainings.isNotEmpty() ||
                state.manufacturingJobs.isNotEmpty() ||
                state.moonExtractors.isNotEmpty() ||
                state.conqueredSystems.isNotEmpty() ||
                state.oreHold.isNotEmpty() ||
                state.hangarOres.isNotEmpty() ||
                state.hangarMinerals.isNotEmpty() ||
                state.currentSystemId != "helios_prime"
        }

        private fun mapToJson(map: Map<String, Int>): JSONObject = JSONObject().apply {
            map.forEach { (k, v) -> if (v > 0) put(k, v) }
        }

        private fun <T> jsonToEnumMap(obj: JSONObject?, parser: (String) -> T?): Map<T, Int> {
            if (obj == null) return emptyMap()
            val out = mutableMapOf<T, Int>()
            obj.keys().forEach { k ->
                runCatching { parser(k) }.getOrNull()?.let { key ->
                    val v = obj.optInt(k, 0)
                    if (v > 0) out[key] = maxOf(out[key] ?: 0, v)
                }
            }
            return out
        }

        private fun normToken(raw: String): String =
            raw.trim().uppercase().replace("_", "").replace("-", "").replace(" ", "")

        private fun <T : Enum<T>> parseEnumNormalized(raw: String, entries: List<T>): T? {
            val n = normToken(raw)
            if (n.isEmpty()) return null
            return entries.firstOrNull { normToken(it.name) == n }
        }

        private fun parseOreType(raw: String): OreType? = when (normToken(raw)) {
            "VELDITE", "VELDSPAR" -> OreType.VELDITE
            "SCORIAM", "SCORDITE" -> OreType.SCORIAM
            "PYROXENE", "PYROXERES" -> OreType.PYROXENE
            "PLAGIOITE", "PLAGIOCLASE" -> OreType.PLAGIOITE
            "KERNIFER", "KERNITE" -> OreType.KERNIFER
            "JASPIRITE", "JASPET" -> OreType.JASPIRITE
            "HAEMATITE", "HEMORPHITE" -> OreType.HAEMATITE
            "HEDBERGINE", "HEDBERGITE" -> OreType.HEDBERGINE
            "SPODUMITE", "SPODUMAIN" -> OreType.SPODUMITE
            "BISTORITE", "BISTOT" -> OreType.BISTORITE
            "ARKONITE", "ARKONOR" -> OreType.ARKONITE
            "MERCOXIUM", "MERCOXIT" -> OreType.MERCOXIUM
            else -> parseEnumNormalized(raw, OreType.entries)
        }

        private fun parseMoonOreType(raw: String): MoonOreType? = when (normToken(raw)) {
            "BITUMENITE", "BITUMENS" -> MoonOreType.BITUMENITE
            "QUARTZITE", "COESITE" -> MoonOreType.QUARTZITE
            "SYLVINITE", "SYLVITE" -> MoonOreType.SYLVINITE
            "ZEOLITE", "ZEOLITES" -> MoonOreType.ZEOLITE
            "VANADITE", "VANADINITE" -> MoonOreType.VANADITE
            "MONAZITE" -> MoonOreType.MONAZITE
            else -> parseEnumNormalized(raw, MoonOreType.entries)
        }

        private fun parseMineralType(raw: String): MineralType? = when (normToken(raw)) {
            "FERRITE", "TRITANIUM" -> MineralType.FERRITE
            "PYROCLITE", "PYERITE" -> MineralType.PYROCLITE
            "CORUNDUM", "MEXALLON" -> MineralType.CORUNDUM
            "CRYOLITE", "ISOGEN" -> MineralType.CRYOLITE
            "NEBULITE", "NOCXIUM" -> MineralType.NEBULITE
            "AETHERIUM", "ZYDRINE" -> MineralType.AETHERIUM
            "ASTRALITE", "MEGACYTE" -> MineralType.ASTRALITE
            "XENONITE", "MORPHITE" -> MineralType.XENONITE
            else -> parseEnumNormalized(raw, MineralType.entries)
        }

        private fun parseSkillType(raw: String): SkillType? = parseEnumNormalized(raw, SkillType.entries)

        private fun sanitizeSiteName(name: String): String {
            if (name.isBlank()) return ""
            return name
                .replace("Keepstar", "Starforge")
                .replace("Fortizar", "Bulwark")
                .replace("Astrahus", "Sanctuary")
                .replace("Citadel", "Bastion")
        }

        private fun readStringSet(arr: JSONArray?): Set<String> {
            if (arr == null) return emptySet()
            val set = mutableSetOf<String>()
            for (i in 0 until arr.length()) {
                val s = arr.optString(i, "")
                if (s.isNotBlank()) set.add(s)
            }
            return set
        }
    }
}
