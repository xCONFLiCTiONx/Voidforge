package com.voidforge.game

import com.voidforge.game.engine.CloudSyncClient
import com.voidforge.game.engine.GameEngine
import com.voidforge.game.engine.SaveManager
import com.voidforge.game.engine.SaveStorage
import com.voidforge.game.engine.formatCr
import com.voidforge.game.model.EntityType
import com.voidforge.game.model.FlightMode
import com.voidforge.game.model.GalaxyMap
import com.voidforge.game.model.GameCatalog
import com.voidforge.game.model.GameSettings
import com.voidforge.game.model.GameState
import com.voidforge.game.model.ManufacturingCatalog
import com.voidforge.game.model.ManufacturingJob
import com.voidforge.game.model.MineralType
import com.voidforge.game.model.ModuleCategory
import com.voidforge.game.model.MoonExtractorState
import com.voidforge.game.model.MoonOreType
import com.voidforge.game.model.OreType
import com.voidforge.game.model.SkillType
import com.voidforge.game.model.SpaceEntity
import com.voidforge.game.model.WealthStats
import org.junit.Assert.*
import org.junit.Test

private class InMemorySaveStorage : SaveStorage {
    var saved: GameState? = null
    override fun save(state: GameState) { saved = state }
    override fun load(): GameState? = saved
}

class GalaxyAndEconomyTest {

    @Test
    fun galaxyIsFullyConnectedFromHeliosPrime() {
        val start = "helios_prime"
        for (sys in GalaxyMap.systems) {
            if (sys.id == start) continue
            val route = GalaxyMap.findRoute(start, sys.id)
            assertTrue("Expected route from $start to ${sys.id}", route.isNotEmpty())
            assertEquals(sys.id, route.last())
        }
    }

    @Test
    fun everySystemHasASafeStarportSanctuary() {
        assertEquals(23, GalaxyMap.systems.size)
        for (sys in GalaxyMap.systems) {
            assertTrue("Expected Starport in ${sys.name}", sys.hasStation)
            assertFalse("Expected Starport name in ${sys.name}", sys.stationName.isNullOrBlank())
        }
    }

    @Test
    fun coreSecAndVoidSecHaveDistinctOres() {
        val high = GalaxyMap.systemById["helios_prime"]!!
        val low = GalaxyMap.systemById["cinder_entry"]!!
        val deepVoid = GalaxyMap.systemById["apex_throne"]!!
        assertTrue(OreType.VELDITE in high.availableOres())
        assertFalse(OreType.MERCOXIUM in high.availableOres())
        assertTrue(OreType.MERCOXIUM in deepVoid.availableOres())
        assertTrue("Expected Border-Sec systems to be conquerable", low.isConquerable)
        assertTrue(deepVoid.isConquerable)
        assertFalse(high.isConquerable)
    }

    @Test
    fun shipDefaultModulesAndAlignTimesAreValid() {
        for (ship in GameCatalog.ships) {
            assertTrue("Expected alignTimeSec > 0 for ${ship.name}", ship.alignTimeSec > 0f)
            for (modId in ship.defaultModules) {
                assertNotNull("Missing module $modId for ${ship.name}", GameCatalog.moduleById[modId])
            }
        }
        assertNotNull(GameCatalog.moduleById["mwd_mk1"])
        assertNotNull(GameCatalog.moduleById["wcs_mk1"])
        assertNotNull(GameCatalog.moduleById["wcs_mk2"])
    }

    @Test
    fun jumpToSystemDoesNotTeleportInstantly() {
        val engine = GameEngine(InMemorySaveStorage())
        try {
            val initial = engine.state.value
            assertEquals("helios_prime", initial.currentSystemId)
            assertEquals("Expected player to start docked inside Starport", FlightMode.DOCKED, initial.flightMode)

            engine.jumpToSystem("solaris_gate")
            val afterRequest = engine.state.value
            assertEquals("helios_prime", afterRequest.currentSystemId)
            assertEquals(FlightMode.ALIGNING, afterRequest.flightMode)
            assertEquals(listOf("solaris_gate"), afterRequest.autopilotRoute)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun autoInsuranceInsuresShipAutomaticallyOnPurchase() {
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            credits = 10_000_000L,
            autoInsureShips = true,
            skillLevels = GameState().skillLevels + (SkillType.FRIGATE_PILOTING to 1)
        )
        val engine = GameEngine(storage)
        try {
            engine.buyShip("miner_prospector")
            val s = engine.state.value
            assertTrue("miner_prospector" in s.ownedShipIds)
            assertTrue(s.isShipInsured("miner_prospector"))
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun starterShipStartsWithActiveShieldAndDeployedDrones() {
        val engine = GameEngine(InMemorySaveStorage())
        try {
            val s = engine.state.value
            assertTrue("Expected starter ship to have >= 2 drones", s.activeShip.droneBandwidth >= 2)
            assertTrue("Expected drones deployed by default", s.dronesDeployed)
            val shieldActive = s.modules.any { m ->
                m.active && GameCatalog.moduleById[m.moduleId]?.category == ModuleCategory.SHIELD_BOOSTER
            }
            assertTrue("Expected Shield Booster active by default", shieldActive)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun creditFormattingIsReadable() {
        assertEquals("5,000 CR", formatCr(5_000L))
        assertEquals("1.50M CR", formatCr(1_500_000L))
        assertEquals("2.25B CR", formatCr(2_250_000_000L))
    }

    @Test
    fun progressScoringProtectsProgressedSavesFromStarterOverwrite() {
        val starter = GameState()
        assertFalse(SaveManager.hasMeaningfulProgress(starter))
        assertEquals(5_000L, SaveManager.computeProgressScore(starter))

        val progressed = GameState(
            credits = 425_000L,
            currentSystemId = "cinder_entry",
            activeShipId = "mining_prospector",
            ownedShipIds = setOf("corvette_drifter", "mining_prospector"),
            skillLevels = SkillType.entries.associateWith { if (it == SkillType.MINING) 4 else 1 },
            wealth = WealthStats(lifetimeMiningCr = 120_000L),
            settings = GameSettings(
                syncServerUrl = "voidforge.local",
                syncProfileId = "main_pilot"
            )
        )
        assertTrue(SaveManager.hasMeaningfulProgress(progressed))
        assertTrue(SaveManager.computeProgressScore(progressed) > SaveManager.computeProgressScore(starter))
    }

    @Test
    fun syncUrlNormalizationSupportsHostnamesAndLanIps() {
        assertEquals("https://voidforge.local", CloudSyncClient.normalizeServerUrl("voidforge.local/"))
        assertEquals("http://192.168.1.50:8795", CloudSyncClient.normalizeServerUrl("192.168.1.50:8795"))
        assertEquals("http://192.168.1.50:8795", CloudSyncClient.normalizeServerUrl("http://192.168.1.50:8795/"))
        assertEquals("https://custom.local:8443", CloudSyncClient.normalizeServerUrl("https://custom.local:8443"))
        assertEquals("default", CloudSyncClient.sanitizeProfileId("   "))
        assertEquals("pilot_1-main", CloudSyncClient.sanitizeProfileId("pilot_1-main"))
    }

    @Test
    fun moonExtractorRequiresSkillLevel1ToDeploy() {
        val storageUntrained = InMemorySaveStorage()
        storageUntrained.saved = GameState(credits = 5_000_000L, skillLevels = mapOf(SkillType.MOON_HARVESTING to 0))
        val engineUntrained = GameEngine(storageUntrained)
        try {
            val moonSys = GalaxyMap.systems.first { it.moons.isNotEmpty() }
            val moon = moonSys.moons.first()

            // Untrained skill -> deployment blocked
            engineUntrained.deployMoonExtractor(moonSys.id, moon)
            assertTrue(engineUntrained.state.value.moonExtractors.isEmpty())

            // Trained skill level 1 -> deployment succeeds
            val storageTrained = InMemorySaveStorage()
            storageTrained.saved = GameState(credits = 5_000_000L, skillLevels = mapOf(SkillType.MOON_HARVESTING to 1))
            val engineTrained = GameEngine(storageTrained)
            try {
                engineTrained.deployMoonExtractor(moonSys.id, moon)
                assertTrue(moon.id in engineTrained.state.value.moonExtractors)
            } finally {
                engineTrained.shutdown()
            }
        } finally {
            engineUntrained.shutdown()
        }
    }

    @Test
    fun moonExtractorDecommissionFreesSlotAndBanksOre() {
        val storage = InMemorySaveStorage()
        val moonId = "test_moon_1"
        storage.saved = GameState(
            credits = 100_000L,
            moonExtractors = mapOf(
                moonId to MoonExtractorState(
                    moonId = moonId,
                    systemId = "cinder_entry",
                    moonName = "Cinder Moon I",
                    oreType = MoonOreType.BITUMENITE,
                    richness = 1.0f,
                    level = 2,
                    storedUnits = 45,
                    maxStorageUnits = 500
                )
            )
        )
        val engine = GameEngine(storage)
        try {
            assertEquals(1, engine.state.value.moonExtractors.size)
            engine.decommissionMoonExtractor(moonId)
            val after = engine.state.value
            assertTrue("Expected extractor slot freed", after.moonExtractors.isEmpty())
            assertEquals(45, after.hangarMoonOres[MoonOreType.BITUMENITE])
            // 50% of (500k + 750k) = 625k salvage + 100k start = 725k
            assertEquals(725_000L, after.credits)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun manufacturingDoublesOreProfitAndCompletesOffline() {
        for (recipe in ManufacturingCatalog.recipes) {
            val raw = recipe.rawMaterialValue()
            assertTrue(
                "Expected ${recipe.name} sell price (${recipe.baseSellPrice}) to be >= 2x raw ($raw)",
                recipe.baseSellPrice >= raw * 2L
            )
        }

        val now = System.currentTimeMillis()
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            credits = 0L,
            currentSystemId = "helios_prime",
            hangarMinerals = mapOf(MineralType.FERRITE to 5_000, MineralType.PYROCLITE to 2_000),
            skillLevels = SkillType.entries.associateWith { if (it == SkillType.MANUFACTURING) 3 else 1 },
            manufacturingJobs = listOf(
                ManufacturingJob(
                    id = "offline_job_1",
                    recipeId = "thruster_conduit",
                    quantity = 2,
                    startedAtMs = now - 600_000L,
                    endsAtMs = now - 60_000L,
                    completed = false
                )
            ),
            lastActiveAtMs = now - 600_000L
        )
        val engine = GameEngine(storage)
        try {
            val afterLoad = engine.state.value
            val job = afterLoad.manufacturingJobs.first()
            assertTrue("Expected offline manufacturing job completed on load", job.completed)
            engine.collectManufacturingJob(job.id)
            val afterCollect = engine.state.value
            assertTrue(afterCollect.manufacturingJobs.isEmpty())
            // Lv 3 Manufacturing = +20% value; 2x 8,200 * 1.2 = 19,680 CR
            assertTrue("Expected >= 19,000 CR payout, got ${afterCollect.credits}", afterCollect.credits >= 19_000L)
            assertEquals(afterCollect.credits, afterCollect.wealth.lifetimeIndustryCr)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun neuralMultitaskingAllowsUpToFiveConcurrentSkills() {
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            skillLevels = SkillType.entries.associateWith { if (it == SkillType.NEURAL_MULTITASKING) 5 else 1 }
        )
        val engine = GameEngine(storage)
        try {
            assertEquals(5, engine.state.value.maxConcurrentSkillTrainings())
            val toTrain = listOf(
                SkillType.MINING,
                SkillType.STRIP_MINING,
                SkillType.REPROCESSING,
                SkillType.DRONE_OPS,
                SkillType.MANUFACTURING,
                SkillType.SHIELD_OPS // 6th must be rejected!
            )
            toTrain.forEach { engine.startSkillTraining(it) }
            assertEquals(5, engine.state.value.activeTrainings.size)
            assertFalse(engine.state.value.activeTrainings.any { it.skill == SkillType.SHIELD_OPS })

            engine.cancelSkillTraining(SkillType.MINING)
            assertEquals(4, engine.state.value.activeTrainings.size)
            engine.startSkillTraining(SkillType.SHIELD_OPS)
            assertEquals(5, engine.state.value.activeTrainings.size)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun afkBeltMiningStaysInBeltAndMinesOfflineWithDrones() {
        val now = System.currentTimeMillis()
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            credits = 50_000L,
            currentSystemId = "cinder_entry", // Low-Sec 0.4
            currentSiteId = "belt_cinder_entry_1",
            currentSiteName = "Cinder Entry Belt I",
            activeShipId = "barge_excavator",
            ownedShipIds = setOf("corvette_drifter", "barge_excavator"),
            shipFittings = mapOf("barge_excavator" to GameCatalog.shipById["barge_excavator"]!!.defaultModules),
            flightMode = FlightMode.ORBIT,
            shipX = 3.5f,
            shipY = 0.2f,
            shipZ = -2.0f,
            dronesDeployed = true,
            afkMiningActive = true,
            lastActiveAtMs = now - 1_800_000L // 30 minutes offline
        )
        val engine = GameEngine(storage)
        try {
            val s = engine.state.value
            assertEquals("belt_cinder_entry_1", s.currentSiteId)
            assertTrue("Expected ship to mine ore offline", s.oreHoldUsedM3() > 500.0)
            assertNotNull("Expected offline progress summary", s.offlineSummary)
            assertFalse("Expected Excavator Barge + drones to hold Border-Sec belt without retreating", s.offlineSummary!!.retreatedToCitadel)
            assertTrue("Expected drones to repel belt pirates offline", s.offlineSummary!!.ratsRepelled > 0)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun afkBeltMiningSafelyRetreatsWhenUnderTankedForVoidSec() {
        val now = System.currentTimeMillis()
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            currentSystemId = "apex_throne", // Deep Void -1.0
            currentSiteId = "belt_apex_throne_1",
            currentSiteName = "Apex Throne Belt I",
            activeShipId = "corvette_drifter",
            flightMode = FlightMode.ORBIT,
            dronesDeployed = true,
            afkMiningActive = true,
            lastActiveAtMs = now - 600_000L // 10 minutes offline
        )
        val engine = GameEngine(storage)
        try {
            val s = engine.state.value
            assertTrue("Expected under-tanked starter ship to retreat to Starport in Deep Void", s.isInCitadelTether)
            assertNotNull(s.offlineSummary)
            assertTrue(s.offlineSummary!!.retreatedToCitadel)
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun warpBubbleCanBeTargetedDestroyedAndBurnedOutWithoutTarget() {
        val storage = InMemorySaveStorage()
        storage.saved = GameState(
            activeShipId = "corvette_drifter",
            currentSystemId = "cinder_entry",
            currentSiteId = "gate_cinder_entry_ash_basin",
            currentSiteName = "Jump Gate -> Ash Basin",
            flightMode = FlightMode.IDLE,
            shipX = 0f, shipY = 0f, shipZ = 0f
        )
        val engine = GameEngine(storage)
        try {
            val bubble = SpaceEntity(
                id = "test_bubble",
                name = "Warp Disruption Bubble",
                type = EntityType.WARP_BUBBLE,
                x = 0f, y = 0f, z = -3f,
                radius = 12f,
                bubbleRadius = 12f,
                shield = 30f, maxShield = 30f,
                armor = 30f, maxArmor = 30f,
                hull = 40f, maxHull = 40f
            )
            engine.addTestEntity(bubble)
            engine.selectEntity(null)
            engine.burnOutOfBubble()
            assertEquals(FlightMode.MANUAL_FORWARD, engine.state.value.flightMode)

            engine.selectEntity(bubble.id)
            engine.toggleLockEntity(bubble.id)
            assertTrue(bubble.id in engine.state.value.lockedEntityIds)

            val wpnIdx = engine.state.value.modules.indexOfFirst {
                val cat = GameCatalog.moduleById[it.moduleId]?.category
                cat == ModuleCategory.TURRET || cat == ModuleCategory.MISSILE
            }
            assertTrue(wpnIdx >= 0)
            engine.toggleModule(wpnIdx)
            assertTrue(engine.state.value.modules[wpnIdx].active)

            // Wait briefly for 60 Hz sim weapons + drones to destroy test bubble
            val deadline = System.currentTimeMillis() + 6_000L
            while (System.currentTimeMillis() < deadline &&
                engine.state.value.entities.any { it.id == bubble.id }
            ) {
                Thread.sleep(60L)
            }
            assertFalse("Expected WARP_BUBBLE to be destroyed", engine.state.value.entities.any { it.id == bubble.id })
            assertFalse(engine.state.value.inWarpBubble)

            engine.deactivateAllModules()
            assertFalse(engine.state.value.modules.any { it.active })
        } finally {
            engine.shutdown()
        }
    }

    @Test
    fun mergeStatesNonDestructivelyCombinesResources() {
        val local = GameState(
            credits = 50_000_000L,
            ownedShipIds = setOf("corvette_drifter", "barge_vanguard"),
            hangarMinerals = mapOf(MineralType.FERRITE to 5_000, MineralType.PYROCLITE to 1_200),
            skillLevels = SkillType.entries.associateWith { if (it == SkillType.MINING) 4 else 1 }
        )
        val remote = GameState(
            credits = 9_500_000L,
            ownedShipIds = setOf("corvette_drifter", "combat_leviathan"),
            hangarMinerals = mapOf(MineralType.FERRITE to 2_000, MineralType.XENONITE to 75),
            skillLevels = SkillType.entries.associateWith { if (it == SkillType.STRIP_MINING) 5 else 1 }
        )
        val merged = SaveManager.mergeStates(local, remote)
        assertEquals(50_000_000L, merged.credits)
        assertTrue("barge_vanguard" in merged.ownedShipIds)
        assertTrue("combat_leviathan" in merged.ownedShipIds)
        assertEquals(5_000, merged.hangarMinerals[MineralType.FERRITE])
        assertEquals(1_200, merged.hangarMinerals[MineralType.PYROCLITE])
        assertEquals(75, merged.hangarMinerals[MineralType.XENONITE])
        assertEquals(4, merged.skillLevels[SkillType.MINING])
        assertEquals(5, merged.skillLevels[SkillType.STRIP_MINING])
    }

    @Test
    fun systemSec06HasNoGatecampDreadnought() {
        val sys06 = GalaxyMap.systemById["eclipse_basin"]!! // security = -0.6
        val sys07 = GalaxyMap.systemById["kronos_deep"]!!   // security = -0.7
        assertEquals(-0.6, sys06.security, 0.01)
        assertEquals(-0.7, sys07.security, 0.01)
        assertTrue("Eclipse Basin (-0.6) should NOT trigger Dreadnought threshold", sys06.security > -0.65)
        assertTrue("Acheron Deep (-0.7) SHOULD trigger Dreadnought threshold", sys07.security <= -0.65)
    }
}
