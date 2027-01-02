package com.voidforge.game.model

enum class EntityType {
    ASTEROID,
    PIRATE_RAT,
    WRECK,
    STASH,
    MOON_NODE,
    SOV_BEACON,
    STATION,
    STARGATE,
    SENTRY_TURRET,
    WARP_BUBBLE,
    RIFT_EXIT,
    LANDMARK,
    NPC_MINER,
    NPC_ALLY,
    NPC_TRAFFIC
}

enum class EnemyRole {
    INTERCEPTOR,
    SKIRMISHER,
    SNIPER,
    BRAWLER,
    EWAR,
    LOGISTICS,
    COMMANDER,
    DREADNOUGHT
}

enum class GameplayMode {
    EASY,      // AFK-Friendly: 1.5x income, 0.5x costs, zero ship loss, emergency citadel retreat
    NORMAL,    // Standard Risk: 1.0x income, 1.0x costs, standard world hazards & ship loss
    HARD,      // Constrained Economy: 0.6x income, 1.5x costs, demanding recovery
    SURVIVOR   // Severe Economic Simulation: 0.35x income, 2.0x costs, long-term asset strategy
}

enum class FlightMode {
    DOCKED,
    IDLE,
    APPROACH,
    ORBIT,
    KEEP_AT_RANGE,
    ALIGNING,
    WARPING,
    JUMPING,
    MANUAL_FORWARD,
    MOVE_TO_POINT
}

enum class WarpSiteType {
    STATION,
    ASTEROID_BELT,
    ICE_FIELD,
    COMBAT_ANOMALY,
    MOON,
    STASH_SITE,
    SOV_CONQUEST,
    STARGATE
}

data class WarpSite(
    val id: String,
    val name: String,
    val type: WarpSiteType,
    val subtitle: String,
    val distanceAu: Float,
    val targetSystemId: String? = null,
    val moonId: String? = null,
    val difficultyTier: Int = 1,
    val discovered: Boolean = true
)

data class SpaceEntity(
    val id: String,
    val name: String,
    val type: EntityType,
    val x: Float,
    val y: Float,
    val z: Float,
    val radius: Float,
    val oreType: OreType? = null,
    val remainingUnits: Int = 0,
    val maxUnits: Int = 0,
    val shield: Float = 0f,
    val maxShield: Float = 0f,
    val armor: Float = 0f,
    val maxArmor: Float = 0f,
    val hull: Float = 0f,
    val maxHull: Float = 0f,
    val dps: Float = 0f,
    val attackRangeKm: Float = 16f,
    val bountyCr: Long = 0L,
    val speedMs: Float = 0f,
    val lootItems: Map<LootItemType, Int> = emptyMap(),
    val lootOres: Map<OreType, Int> = emptyMap(),
    val lootCredits: Long = 0L,
    val crackProgress: Float = 0f, // 0..1 for stashes & sov beacon
    val moonId: String? = null,
    val targetSystemId: String? = null,
    val shipShapeId: Int = 3,
    val seed: Float = 0f,
    val scramStrength: Int = 0,
    val bubbleRadius: Float = 0f,
    val isDreadnought: Boolean = false,
    val isAlien: Boolean = false,
    val isGanker: Boolean = false,
    val isWingman: Boolean = false,
    val isPolice: Boolean = false,
    val policeRole: String = "",
    val gankerRole: String = "",
    val npcTargetEntityId: String? = null,
    val playerDamageDealt: Float = 0f,
    val npcDamageDealt: Float = 0f,
    val bubbleCooldown: Float = 0f,
    // Tactical NPC AI runtime state
    val role: EnemyRole = EnemyRole.BRAWLER,
    val weaponDamageType: DamageType = DamageType.THERMAL,
    val armorPenetration: Float = 0.15f,
    val signatureRadius: Float = 85f,
    val aiState: Int = 0, // 0=Intercept, 1=Flank, 2=AttackRun, 3=Evade, 4=Kite
    val aiTimer: Float = 0f,
    val aiStrafeDir: Float = 1f,
    val aiFireCooldown: Float = 1.2f,
    val aiBurstRemaining: Int = 0,
    val aiVertOffset: Float = 0f,
    val headingYaw: Float = 0f,
    val bankRoll: Float = 0f,
    val trafficGoalX: Float = 0f,
    val trafficGoalY: Float = 0f,
    val trafficGoalZ: Float = 0f,
    val isTitanFreighter: Boolean = false,
    val isTethered: Boolean = false,
    val warpVisualProgress: Float = 0f,
    val riftPhase: Float = 0f,
    val warpStartX: Float = 0f,
    val warpStartY: Float = 0f,
    val warpStartZ: Float = 0f,
    val warpDuration: Float = 2.2f,
    val aiLastHpRatio: Float = 1f,
    val lastVx: Float = 0f,
    val lastVz: Float = 0f,
    val targetPaintedTimer: Float = 0f,
    val targetPaintStrength: Float = 0f,
    val sensorDisruptedTimer: Float = 0f,
    val sensorDisruptStrength: Float = 0f,
    val ecmJammedTimer: Float = 0f,
    val isFinalBossStructure: Boolean = false,
    val ecmImmunityTimer: Float = 0f,
    val ewarCooldown: Float = 3.0f,
    val repairCooldown: Float = 2.0f
) {
    val roleTag: String
        get() = if (gankerRole.isNotEmpty()) gankerRole else when (role) {
            EnemyRole.INTERCEPTOR -> "INT"
            EnemyRole.SKIRMISHER -> "SKR"
            EnemyRole.SNIPER -> "SNP"
            EnemyRole.BRAWLER -> "BRW"
            EnemyRole.EWAR -> "EWAR"
            EnemyRole.LOGISTICS -> "LOGI"
            EnemyRole.COMMANDER -> "CMD"
            EnemyRole.DREADNOUGHT -> "DREAD"
        }

    fun getShieldResist(type: DamageType): Float = when {
        role == EnemyRole.DREADNOUGHT -> 0.25f
        (role == EnemyRole.SKIRMISHER || role == EnemyRole.SNIPER) && type == DamageType.EM -> 0.10f
        (role == EnemyRole.SKIRMISHER || role == EnemyRole.SNIPER) && type == DamageType.EXPLOSIVE -> 0.35f
        (role == EnemyRole.BRAWLER || role == EnemyRole.COMMANDER) && type == DamageType.EM -> 0.05f
        type == DamageType.EM -> 0.05f
        type == DamageType.THERMAL -> 0.15f
        type == DamageType.KINETIC -> 0.20f
        type == DamageType.EXPLOSIVE -> 0.28f
        else -> 0.15f
    }

    fun getArmorResist(type: DamageType): Float = when {
        role == EnemyRole.DREADNOUGHT -> 0.35f
        (role == EnemyRole.BRAWLER || role == EnemyRole.LOGISTICS || role == EnemyRole.COMMANDER) && type == DamageType.EM -> 0.38f
        (role == EnemyRole.BRAWLER || role == EnemyRole.LOGISTICS || role == EnemyRole.COMMANDER) && type == DamageType.THERMAL -> 0.25f
        (role == EnemyRole.BRAWLER || role == EnemyRole.LOGISTICS || role == EnemyRole.COMMANDER) && type == DamageType.KINETIC -> 0.18f
        (role == EnemyRole.BRAWLER || role == EnemyRole.LOGISTICS || role == EnemyRole.COMMANDER) && type == DamageType.EXPLOSIVE -> 0.12f
        type == DamageType.EM -> 0.30f
        type == DamageType.THERMAL -> 0.20f
        type == DamageType.KINETIC -> 0.15f
        type == DamageType.EXPLOSIVE -> 0.10f
        else -> 0.18f
    }
}

data class FittedModuleState(
    val slotIndex: Int,
    val moduleId: String,
    val active: Boolean = false,
    val cycleProgress: Float = 0f, // 0..1
    val targetEntityId: String? = null
)

data class ActiveBeamVfx(
    val id: String,
    val fromX: Float, val fromY: Float, val fromZ: Float,
    val toX: Float, val toY: Float, val toZ: Float,
    val r: Float, val g: Float, val b: Float,
    val width: Float,
    val isMining: Boolean,
    val ttl: Float,
    val isElectric: Boolean = false,
    val isSwirl: Boolean = false
)

data class ExplosionVfx(
    val x: Float, val y: Float, val z: Float,
    val radius: Float,
    val r: Float, val g: Float, val b: Float,
    val age: Float,
    val maxAge: Float
)

data class FloatingTextVfx(
    val x: Float, val y: Float, val z: Float,
    val text: String,
    val r: Float = 1f, val g: Float = 1f, val b: Float = 1f,
    val age: Float = 0f,
    val maxAge: Float = 1.05f,
    val isCrit: Boolean = false,
    val isPlayerHit: Boolean = false
)

data class MissileVfx(
    val startX: Float, val startY: Float, val startZ: Float,
    val ctrlX: Float, val ctrlY: Float, val ctrlZ: Float,
    val endX: Float, val endY: Float, val endZ: Float,
    val targetEntityId: String? = null,
    val age: Float = 0f,
    val flightDuration: Float = 0.65f,
    val r: Float = 1.0f, val g: Float = 0.56f, val b: Float = 0.16f
)

data class MoonExtractorState(
    val moonId: String,
    val systemId: String,
    val moonName: String,
    val oreType: MoonOreType,
    val richness: Float,
    val level: Int = 1,
    val storedUnits: Int = 0,
    val maxStorageUnits: Int = 250,
    val lastTickMs: Long = System.currentTimeMillis()
)

data class ConqueredSystemState(
    val systemId: String,
    val hasOutpost: Boolean = false,
    val oreUpgradeLevel: Int = 0,     // 0..3
    val anomalyUpgradeLevel: Int = 0, // 0..3
    val defenseLevel: Int = 0,        // 0..3
    val lastTaxMs: Long = System.currentTimeMillis()
)

data class SkillTrainingState(
    val skill: SkillType,
    val targetLevel: Int,
    val endsAtMs: Long
)

data class ManufacturingJob(
    val id: String,
    val recipeId: String,
    val quantity: Int = 1,
    val startedAtMs: Long = System.currentTimeMillis(),
    val endsAtMs: Long = System.currentTimeMillis(),
    val completed: Boolean = false
)

data class ReturningPlayerRewardNotice(
    val sourceGameNames: List<String>,
    val totalCreditsReward: Long,
    val moduleIds: List<String>,
    val notes: List<String>
)

data class OfflineProgressSummary(
    val elapsedSeconds: Long,
    val minedOreM3: Double = 0.0,
    val minedOreSummary: String? = null,
    val ratsRepelled: Int = 0,
    val ratBountiesCr: Long = 0L,
    val retreatedToCitadel: Boolean = false,
    val retreatReason: String? = null,
    val moonOreUnits: Int = 0,
    val jobsCompleted: Int = 0,
    val skillsCompleted: List<String> = emptyList(),
    val sovTaxCr: Long = 0L
)

data class WealthStats(
    val lifetimeMiningCr: Long = 0L,
    val lifetimeRattingCr: Long = 0L,
    val lifetimeMoonCr: Long = 0L,
    val lifetimeStashCr: Long = 0L,
    val lifetimeConquestCr: Long = 0L,
    val lifetimeIndustryCr: Long = 0L,
    val sessionEarnedCr: Long = 0L,
    val sessionStartMs: Long = System.currentTimeMillis(),
    val totalOreMinedM3: Double = 0.0,
    val totalRatsDestroyed: Int = 0,
    val totalStashesCracked: Int = 0,
    val totalLootDrops: Int = 0
)

data class GameSettings(
    val hudScale: Float = 1.05f,       // 0.75f .. 1.75f
    val targetFps: Int = 60,           // 30 (Eco), 45 (Balanced), 60 (Smooth)
    val batterySaver: Boolean = true,  // Low-power mode in menus/docked
    val autoMineNext: Boolean = true,
    val orbitRangeKm: Float = 10f,
    val ambientMusicEnabled: Boolean = true,
    val ambientMusicVolume: Float = 0.12f, // Very low by default (12%)
    val sfxEnabled: Boolean = true,
    val chatSoundEnabled: Boolean = true,
    val sfxVolume: Float = 0.18f, // Distant vacuum SFX volume (18% default)
    val syncServerUrl: String = "",    // User-configured hostname or IP:port (never hardcoded)
    val syncProfileId: String = "default",
    val syncKey: String = "",
    val autoSyncEnabled: Boolean = true,
    val deviceId: String = "",
    val autoTrainSkills: Boolean = false,
    val skillReserveCredits: Long = 1_000_000L, // Credit buffer kept before auto-training pulls funds (0..9B)
    val gameJoltUsername: String = "",
    val gameJoltToken: String = "",
    val gameJoltPrivateKey: String = "",
    // AAA Post-Processing Pipeline Settings (Quality: 0=Off, 1=Low, 2=Medium, 3=High, 4=Ultra)
    val postProcessQuality: Int = 2,
    val bloomEnabled: Boolean = true,
    val bloomIntensity: Float = 0.72f,
    val chromaticAberrationEnabled: Boolean = true,
    val chromaticAberrationIntensity: Float = 0.28f,
    val vignetteEnabled: Boolean = true,
    val vignetteIntensity: Float = 0.38f,
    val filmGrainEnabled: Boolean = true,
    val filmGrainIntensity: Float = 0.18f,
    val colorGradingEnabled: Boolean = true,
    val colorGradingPreset: Int = 0, // 0=Voidforge, 1=DeepSpace, 2=SolarAmber, 3=NeonSynth, 4=Neutral
    val colorGradingIntensity: Float = 0.65f,
    val ssaoEnabled: Boolean = true,
    val ssaoIntensity: Float = 0.55f,
    val motionBlurEnabled: Boolean = true,
    val motionBlurIntensity: Float = 0.40f,
    val lensFlareEnabled: Boolean = true,
    val lensFlareIntensity: Float = 0.55f,
    val depthOfFieldEnabled: Boolean = true,
    val depthOfFieldIntensity: Float = 0.28f,
    val godRaysEnabled: Boolean = true,
    val godRaysIntensity: Float = 0.55f
) {
    fun withPostProcessPreset(quality: Int): GameSettings {
        val q = quality.coerceIn(0, 4)
        return when (q) {
            0 -> copy(
                postProcessQuality = 0,
                bloomEnabled = false,
                chromaticAberrationEnabled = false,
                vignetteEnabled = false,
                filmGrainEnabled = false,
                colorGradingEnabled = false,
                ssaoEnabled = false,
                motionBlurEnabled = false,
                lensFlareEnabled = false,
                depthOfFieldEnabled = false,
                godRaysEnabled = false
            )
            1 -> copy(
                postProcessQuality = 1,
                bloomEnabled = true, bloomIntensity = 0.55f,
                chromaticAberrationEnabled = false,
                vignetteEnabled = true, vignetteIntensity = 0.32f,
                filmGrainEnabled = false,
                colorGradingEnabled = true, colorGradingIntensity = 0.55f,
                ssaoEnabled = false,
                motionBlurEnabled = false,
                lensFlareEnabled = false,
                depthOfFieldEnabled = false,
                godRaysEnabled = false
            )
            2 -> copy(
                postProcessQuality = 2,
                bloomEnabled = true, bloomIntensity = 0.68f,
                chromaticAberrationEnabled = true, chromaticAberrationIntensity = 0.22f,
                vignetteEnabled = true, vignetteIntensity = 0.35f,
                filmGrainEnabled = true, filmGrainIntensity = 0.14f,
                colorGradingEnabled = true, colorGradingIntensity = 0.60f,
                ssaoEnabled = true, ssaoIntensity = 0.45f,
                motionBlurEnabled = false,
                lensFlareEnabled = true, lensFlareIntensity = 0.45f,
                depthOfFieldEnabled = false,
                godRaysEnabled = true, godRaysIntensity = 0.45f
            )
            3 -> copy(
                postProcessQuality = 3,
                bloomEnabled = true, bloomIntensity = 0.72f,
                chromaticAberrationEnabled = true, chromaticAberrationIntensity = 0.28f,
                vignetteEnabled = true, vignetteIntensity = 0.38f,
                filmGrainEnabled = true, filmGrainIntensity = 0.18f,
                colorGradingEnabled = true, colorGradingIntensity = 0.65f,
                ssaoEnabled = true, ssaoIntensity = 0.55f,
                motionBlurEnabled = true, motionBlurIntensity = 0.40f,
                lensFlareEnabled = true, lensFlareIntensity = 0.55f,
                depthOfFieldEnabled = true, depthOfFieldIntensity = 0.28f,
                godRaysEnabled = true, godRaysIntensity = 0.55f
            )
            else -> copy(
                postProcessQuality = 4,
                bloomEnabled = true, bloomIntensity = 0.85f,
                chromaticAberrationEnabled = true, chromaticAberrationIntensity = 0.34f,
                vignetteEnabled = true, vignetteIntensity = 0.42f,
                filmGrainEnabled = true, filmGrainIntensity = 0.20f,
                colorGradingEnabled = true, colorGradingIntensity = 0.75f,
                ssaoEnabled = true, ssaoIntensity = 0.70f,
                motionBlurEnabled = true, motionBlurIntensity = 0.52f,
                lensFlareEnabled = true, lensFlareIntensity = 0.72f,
                depthOfFieldEnabled = true, depthOfFieldIntensity = 0.36f,
                godRaysEnabled = true, godRaysIntensity = 0.72f
            )
        }
    }
}

data class CombatLogEntry(
    val timestampMs: Long,
    val message: String,
    val colorHex: Long = 0xFFF4F4F5
)

data class NpcTradeOffer(
    val id: String = "",
    val traderName: String = "",
    val traderRole: String = "",
    val isShip: Boolean = false,
    val itemId: String = "",
    val baseModuleId: String = "",
    val shipId: String = "",
    val tier: BlackMarketTier = BlackMarketTier.NORMAL,
    val originTag: String = "",
    val basePrice: Long = 0L,
    val discountPct: Int = 0,
    val tradeInBonusPct: Int = 0,
    val barterAttemptsLeft: Int = 3,
    val barterLocked: Boolean = false,
    val sold: Boolean = false
) {
    val finalPrice: Long
        get() = maxOf(1L, (basePrice * (1.0 - discountPct.coerceIn(0, 65) / 100.0)).toLong())
}

data class ShipLeaseState(
    val shipId: String = "",
    val lesseeName: String = "",
    val startedAtMs: Long = 0L,
    val endsAtMs: Long = 0L,
    val ratePerHourCr: Long = 0L,
    val accruedCr: Long = 0L,
    val lastTickMs: Long = 0L
)

data class ForemanTierDef(
    val id: String,
    val title: String,
    val description: String,
    val hireCostCr: Long,
    val upkeepPerMinuteCr: Long,
    val unitsPerMinute: Int,
    val defaultOre: OreType
)

object ForemanCatalog {
    val tiers: List<ForemanTierDef> = listOf(
        ForemanTierDef(
            "foreman_skiff", "Belt Foreman & Skiff Crew",
            "Veteran belt foreman running 4 autonomous mining skiffs. Deposits ore directly into your station hangar.",
            2_500_000L, 15_000L, 180, OreType.VELDITE
        ),
        ForemanTierDef(
            "foreman_barge", "Deep-Core Foreman & Barge Wing",
            "Heavy industrial foreman commanding a 6-barge strip-mining wing for mid-tier border ores.",
            18_000_000L, 90_000L, 650, OreType.JASPIRITE
        ),
        ForemanTierDef(
            "foreman_exhumer", "Abyssal Foreman & Exhumer Fleet",
            "Elite Void-Sec mining foreman with armed escort drones and high-yield exhumer rigs.",
            85_000_000L, 380_000L, 2_200, OreType.BISTORITE
        ),
        ForemanTierDef(
            "foreman_capital", "Sovereign Chief Foreman & Capital Rig",
            "Massive corporate extraction operation led by a Chief Foreman. Industrial-scale automated ore harvesting.",
            350_000_000L, 1_400_000L, 7_500, OreType.MERCOXIUM
        )
    )
    val byId: Map<String, ForemanTierDef> = tiers.associateBy { it.id }
}

data class HiredForemanCrew(
    val id: String = "",
    val tierId: String = "",
    val foremanName: String = "",
    val crewTitle: String = "",
    val systemId: String = "helios_prime",
    val targetOre: OreType = OreType.VELDITE,
    val active: Boolean = true,
    val unitsPerMinute: Int = 180,
    val upkeepPerMinuteCr: Long = 15_000L,
    val totalUnitsMined: Long = 0L,
    val lastTickMs: Long = System.currentTimeMillis(),
    val partialUnitCarry: Double = 0.0
)

enum class ActiveOverlay {
    NONE,
    STATION,
    STAR_MAP,
    SKILLS,
    MOONS,
    CONQUEST,
    WEALTH,
    CARGO,
    MINING_GUIDE,
    CONTRACTS,
    TROPHIES,
    SETTINGS,
    VICTORY
}

enum class ContractType {
    BOUNTY_HUNT,
    MINING_QUOTA,
    RELIC_RECOVERY,
    REFINING_ORDER,
    MARKET_DELIVERY,
    SYSTEM_SURVEY
}

data class AgentContract(
    val id: String = "",
    val title: String = "",
    val description: String = "",
    val type: ContractType = ContractType.MINING_QUOTA,
    val tier: Int = 1,
    val targetAmount: Int = 1,
    val currentAmount: Int = 0,
    val rewardCr: Long = 0L,
    val bonusMineral: MineralType? = null,
    val bonusMineralQty: Int = 0,
    val skillBoostSeconds: Int = 0,
    val standingGain: Float = 0.25f,
    val accepted: Boolean = false
) {
    val completed: Boolean get() = currentAmount >= targetAmount
}

data class LoginBonusOffer(
    val dayStreak: Int,
    val creditsReward: Long,
    val mineralsReward: Map<MineralType, Int> = emptyMap(),
    val lootReward: Map<LootItemType, Int> = emptyMap(),
    val grantsFreeInsurance: Boolean = false,
    val summary: String = ""
)

data class GameState(
    val gameplayMode: GameplayMode = GameplayMode.NORMAL,
    val credits: Long = 5_000_000L,
    val currentSystemId: String = "helios_prime",
    val homeCitadelSystemId: String = "helios_prime",
    val currentSiteId: String = "station_helios_prime",
    val currentSiteName: String = "Helios Prime Starforge",
    val activeShipId: String = "barge_frostbite",
    val ownedShipIds: Set<String> = setOf("barge_frostbite", "corvette_drifter"),
    val ownedModuleIds: List<String> = emptyList(),
    val shipFittings: Map<String, List<String>> = mapOf(
        "barge_frostbite" to GameCatalog.shipById["barge_frostbite"]!!.defaultModules,
        "corvette_drifter" to GameCatalog.shipById["corvette_drifter"]!!.defaultModules
    ),
    val modules: List<FittedModuleState> = emptyList(),
    val dronesDeployed: Boolean = true,

    // Ship live telemetry
    val flightMode: FlightMode = FlightMode.DOCKED,
    val shipX: Float = 0f,
    val shipY: Float = 0f,
    val shipZ: Float = 0f,
    val shipYaw: Float = 0f,
    val shipSpeedMs: Float = 0f,
    val moveTargetX: Float = 0f,
    val moveTargetZ: Float = 0f,
    val movePingAge: Float = -1f,
    val shield: Float = 220f,
    val maxShield: Float = 220f,
    val armor: Float = 180f,
    val maxArmor: Float = 180f,
    val hull: Float = 160f,
    val maxHull: Float = 160f,
    val capacitor: Float = 140f,
    val maxCapacitor: Float = 140f,

    // Warp & Autopilot
    val alignProgress: Float = 0f,
    val warpProgress: Float = 0f,
    val warpDistanceTotalAu: Float = 0f,
    val warpDistanceRemainingAu: Float = 0f,
    val warpCurrentSpeedAu: Float = 0f,
    val warpTargetSiteName: String? = null,
    val jumpProgress: Float = 0f,
    val jumpTargetSystemName: String? = null,
    val autoDockOnArrival: Boolean = false,
    val autopilotRoute: List<String> = emptyList(),
    val autopilotActive: Boolean = false,

    // Safety, Cloak & Interdiction
    val gateCloakRemainingSec: Float = 0f,
    val isInCitadelTether: Boolean = false,
    val warpScrambleStrength: Int = 0,
    // Electronic Warfare & Countermeasures (runtime only)
    val playerTargetPaintedTimer: Float = 0f,
    val playerTargetPaintStrength: Float = 0f,
    val playerSensorDisruptedTimer: Float = 0f,
    val playerSensorDisruptStrength: Float = 0f,
    val playerEcmJammedTimer: Float = 0f,
    val playerEcmImmunityTimer: Float = 0f,
    val playerEccmActiveTimer: Float = 0f,
    val inWarpBubble: Boolean = false,
    val dangerAlertText: String? = null,
    // Final Boss Arena state (Stationary Structure + 5-min wave survival + massive inescapable forcefield)
    val finalBossArenaActive: Boolean = false,
    val finalBossWaveTimer: Float = 0f,
    val finalBossSpawnCooldown: Float = 0f,
    val finalBossForcefieldRadius: Float = 140f,
    val finalBossCenterX: Float = 0f,
    val finalBossCenterY: Float = 0f,
    val finalBossCenterZ: Float = -16f,
    val finalBossWavesSpawned: Int = 0,
    val finalBossWebbed: Boolean = false,
    val finalBossDefeated: Boolean = false,

    // Targeting & Scanning
    val selectedEntityId: String? = null,
    val lockedEntityIds: List<String> = emptyList(),
    val scanWaveProgress: Float = -1f, // -1 inactive, 0..1 expanding wave

    // Space contents
    val warpSites: List<WarpSite> = emptyList(),
    val entities: List<SpaceEntity> = emptyList(),
    val beams: List<ActiveBeamVfx> = emptyList(),
    val explosions: List<ExplosionVfx> = emptyList(),
    val floatingTexts: List<FloatingTextVfx> = emptyList(),
    val missiles: List<MissileVfx> = emptyList(),
    val cameraShakeIntensity: Float = 0f,
    val npcWarpInSfxCounter: Int = 0,
    val npcWarpOutSfxCounter: Int = 0,

    // Inventory (Ore Hold on ship + Station Hangar)
    val oreHold: Map<OreType, Int> = emptyMap(),
    val moonHold: Map<MoonOreType, Int> = emptyMap(),
    val lootHold: Map<LootItemType, Int> = emptyMap(),
    val hangarOres: Map<OreType, Int> = emptyMap(),
    val hangarMinerals: Map<MineralType, Int> = emptyMap(),
    val hangarMoonOres: Map<MoonOreType, Int> = emptyMap(),
    val hangarLoot: Map<LootItemType, Int> = emptyMap(),
    val stationHangars: Map<String, StationHangarStorage> = emptyMap(),
    val activeFreighterHaul: FreighterHaulJob? = null,
    val mineralHold: Map<MineralType, Int> = emptyMap(),
    val jumpPortalMapMode: Boolean = false,

    // Progression
    val skillLevels: Map<SkillType, Int> = SkillType.entries.associateWith {
        when (it) {
            SkillType.FRIGATE_PILOTING,
            SkillType.INDUSTRIAL_PILOTING,
            SkillType.CRUISER_PILOTING,
            SkillType.BATTLESHIP_PILOTING,
            SkillType.CAPITAL_PILOTING,
            SkillType.STRIP_MINING,
            SkillType.MOON_HARVESTING,
            SkillType.SOVEREIGNTY -> 0
            else -> 1
        }
    },
    val activeTrainings: List<SkillTrainingState> = emptyList(),
    val manufacturingJobs: List<ManufacturingJob> = emptyList(),
    val scannedMoonIds: Set<String> = emptySet(),
    val discoveredSiteIds: Set<String> = emptySet(),
    val moonExtractors: Map<String, MoonExtractorState> = emptyMap(),
    val conqueredSystems: Map<String, ConqueredSystemState> = emptyMap(),
    val regionStandings: Map<String, Int> = emptyMap(),
    val hasSeenPoliceStandingJumpWarning: Boolean = false,
    val playerPortraitId: Int = 0,
    val wingmanHired: Boolean = false,
    val wingmanGender: String = "Female",
    val wingmanName: String = "Sera Vance",
    val wingmanPortraitId: Int = 4,
    val wingmanLoyaltyRank: Int = 1,
    val wingmanRunsCompleted: Int = 0,
    val wingmanRunStartCredits: Long = 0L,
    val wingmanTotalPaidCr: Long = 0L,
    @Transient val pendingPoliceWarningSystemId: String? = null,
    @Transient val pendingPoliceWarningRegion: String? = null,
    @Transient val pendingPoliceWarningStanding: Int = 0,
    val contracts: List<AgentContract> = emptyList(),
    val completedContractsCount: Int = 0,
    val contractStreak: Int = 0,
    val agentStanding: Float = 0f,

    // Offline / AFK Field Persistence
    val afkMiningActive: Boolean = false,
    val lastActiveAtMs: Long = 0L,
    val offlineSummary: OfflineProgressSummary? = null,

    // Wealth, Logs, UI, Insurance & Cloud Sync
    val insuredShipIds: Set<String> = setOf("barge_frostbite", "corvette_drifter"),
    val loginStreakDays: Int = 0,
    val lastLoginBonusDate: String = "",
    val pendingLoginBonus: LoginBonusOffer? = null,
    val claimedVeteranRewardIds: Set<String> = emptySet(),
    val pendingVeteranReward: ReturningPlayerRewardNotice? = null,
    val autoInsureShips: Boolean = true,
    val inAlienSpace: Boolean = false,
    val anomalyWaveNumber: Int = 1,
    val anomalyMaxWaves: Int = 3,
    val alienWaveNumber: Int = 0,
    val returnSystemId: String? = null,
    val returnSiteId: String? = null,
    val showAlienWarningModal: Boolean = false,
    val friendlyFireWarningAccepted: Boolean = false,
    val showFriendlyFireWarningModal: Boolean = false,
    val pendingFriendlyFireSlotIndex: Int = -1,
    val pendingFriendlyFireTargetId: String? = null,
    val pendingFriendlyFireTargetName: String? = null,
    val showLoginScreen: Boolean = false,
    val wealth: WealthStats = WealthStats(),
    val settings: GameSettings = GameSettings(),
    val logs: List<CombatLogEntry> = emptyList(),
    val dockTradeOffers: List<NpcTradeOffer> = emptyList(),
    val dockTradeSystemId: String = "",
    val dockTradeShipId: String = "",
    val dockTradeLastRefreshMs: Long = 0L,
    val selectedTradeOfferId: String? = null,
    val leasedShips: Map<String, ShipLeaseState> = emptyMap(),
    val hiredForemen: List<HiredForemanCrew> = emptyList(),
    val activeOverlay: ActiveOverlay = ActiveOverlay.NONE,
    val hasWonGame: Boolean = false,
    val statusToast: String? = null,
    val unlockedTrophyIds: Set<String> = emptySet(),
    val trophyToastTitle: String? = null,
    val trophyToastDifficulty: TrophyDifficulty = TrophyDifficulty.Bronze,
    val gameJoltStatusText: String = "Not signed in",
    val gameJoltConnected: Boolean = false,
    val gameJoltSelectedBoardId: String = "net_worth",
    val gameJoltScores: List<ScoreboardEntry> = emptyList(),
    val gameJoltScoresLoading: Boolean = false,
    val gameJoltScoresStatus: String = "",
    val saveUpdatedAtMs: Long = 0L,
    val syncRevision: Int = 0,
    val syncStatusText: String = "Not configured",
    val isSyncing: Boolean = false,
    val lastSyncedAtMs: Long = 0L
) {
    val activeShip: ShipDef get() = GameCatalog.shipById[activeShipId] ?: GameCatalog.ships.first()
    val currentSystem: StarSystemDef get() = GalaxyMap.systemById[currentSystemId] ?: GalaxyMap.systems.first()
    val activeTraining: SkillTrainingState? get() = activeTrainings.firstOrNull()

    fun getInsuranceCost(shipId: String? = null): Long {
        val id = shipId ?: activeShipId
        if (id == "corvette_drifter") return 0L
        val ship = GameCatalog.shipById[id] ?: return 0L
        return maxOf(25_000L, Math.round(ship.price * 0.18))
    }

    fun getRegionStanding(region: String = currentSystem.region): Int =
        (regionStandings[region] ?: 5).coerceIn(-5, 5)

    val wingmanCutRate: Double
        get() = if (wingmanHired) (0.085 - wingmanLoyaltyRank * 0.003).coerceAtLeast(0.05) else 0.0

    val wingmanBonusMultiplier: Double
        get() = if (wingmanHired) (1.0 + 0.10 + wingmanLoyaltyRank * 0.02) else 1.0

    fun getRegionalBountyCost(region: String = currentSystem.region): Long {
        val st = getRegionStanding(region)
        return if (st < 0) kotlin.math.abs(st) * 2_000_000L else 0L
    }

    fun isShipInsured(shipId: String? = null): Boolean {
        val id = shipId ?: activeShipId
        return id == "corvette_drifter" || id in insuredShipIds
    }

    val incomeMultiplier: Double get() = when (gameplayMode) {
        GameplayMode.EASY -> 1.5
        GameplayMode.NORMAL -> 1.0
        GameplayMode.HARD -> 0.6
        GameplayMode.SURVIVOR -> 0.35
    }

    val replacementCostMultiplier: Double get() = when (gameplayMode) {
        GameplayMode.EASY -> 0.5
        GameplayMode.NORMAL -> 1.0
        GameplayMode.HARD -> 1.5
        GameplayMode.SURVIVOR -> 2.0
    }

    val isAfkProtected: Boolean get() = gameplayMode == GameplayMode.EASY

    fun maxConcurrentSkillTrainings(): Int =
        (skillLevels[SkillType.NEURAL_MULTITASKING] ?: 1).coerceIn(1, 5)

    fun maxManufacturingSlots(): Int =
        (skillLevels[SkillType.MANUFACTURING] ?: 1).coerceIn(1, 5)

    fun manufacturingValueMultiplier(): Double {
        val lvl = skillLevels[SkillType.MANUFACTURING] ?: 1
        return 1.0 + (lvl - 1) * 0.10
    }

    fun manufacturingTimeMultiplier(): Double {
        val lvl = skillLevels[SkillType.MANUFACTURING] ?: 1
        return (1.0 - (lvl - 1) * 0.10).coerceAtLeast(0.55)
    }

    /** Effective drone + tank defense score for holding off belt pirates while AFK mining. */
    fun beltAfkDefensePower(): Float {
        if (!dronesDeployed || activeShip.droneBandwidth <= 0) return 0f
        val droneSkill = 1f + ((skillLevels[SkillType.DRONE_OPS] ?: 1) - 1) * 0.10f
        val shieldSkill = 1f + ((skillLevels[SkillType.SHIELD_OPS] ?: 1) - 1) * 0.08f
        val armorSkill = 1f + ((skillLevels[SkillType.ARMOR_OPS] ?: 1) - 1) * 0.08f
        val droneDps = (26f * activeShip.droneBandwidth * droneSkill) / 2.2f
        val repSustain = modules.sumOf { m ->
            val d = GameCatalog.moduleById[m.moduleId]
            when (d?.category) {
                ModuleCategory.SHIELD_BOOSTER -> ((d.powerValue * shieldSkill) / d.cycleSeconds.coerceAtLeast(1f)).toDouble()
                ModuleCategory.ARMOR_REPAIRER -> ((d.powerValue * armorSkill) / d.cycleSeconds.coerceAtLeast(1f)).toDouble()
                else -> 0.0
            }
        }.toFloat()
        val hullBuffer = (maxShield + maxArmor) / 260f
        return droneDps * 1.15f + repSustain * 0.35f + hullBuffer
    }

    fun beltAfkThreatRequired(security: Double = currentSystem.security): Float {
        val sovDef = conqueredSystems[currentSystemId]?.defenseLevel ?: 0
        val base = when {
            security >= 0.5 -> 20f
            security >= 0.1 -> 55f
            security >= -0.5 -> 130f
            else -> 220f
        }
        return (base * (1f - sovDef * 0.15f)).coerceAtLeast(10f)
    }

    fun hasMiningModuleFitted(): Boolean = modules.any { m ->
        val c = GameCatalog.moduleById[m.moduleId]?.category
        c == ModuleCategory.MINING_LASER || c == ModuleCategory.STRIP_MINER
    }

    fun oreHoldUsedM3(): Double {
        val oreM3 = oreHold.entries.sumOf { (ore, qty) -> ore.volumeM3 * qty }
        val moonM3 = moonHold.entries.sumOf { (moon, qty) -> moon.volumeM3 * qty }
        val lootM3 = lootHold.values.sum() * 2.0
        return oreM3 + moonM3 + lootM3
    }

    fun oreHoldCapacityM3(): Double {
        val skillLvl = skillLevels[SkillType.ORE_COMPRESSION] ?: 1
        return activeShip.oreHoldM3 * (1.0 + (skillLvl - 1) * 0.08)
    }

    fun playerWarpStability(): Int {
        val modStab = modules.sumOf { m ->
            val def = GameCatalog.moduleById[m.moduleId]
            if (def?.category == ModuleCategory.WARP_STABILIZER) def.powerValue.toInt() else 0
        }
        return activeShip.baseWarpStability + modStab
    }

    fun estimateCargoValue(): Long {
        val mult = currentSystem.marketPriceMultiplier
        val oreVal = oreHold.entries.sumOf { (o, q) -> (o.basePrice * q * mult).toLong() }
        val moonVal = moonHold.entries.sumOf { (m, q) -> (m.basePrice * q * mult).toLong() }
        val lootVal = lootHold.entries.sumOf { (l, q) -> (l.basePrice * q * mult).toLong() }
        return oreVal + moonVal + lootVal
    }

    val agentRankTitle: String
        get() = when {
            agentStanding >= 12.0f -> "Void Legend"
            agentStanding >= 7.5f -> "Syndicate Ace"
            agentStanding >= 4.5f -> "Vanguard"
            agentStanding >= 2.0f -> "Operative"
            agentStanding >= 0.75f -> "Contractor"
            else -> "Freelancer"
        }

    val contractStreakMultiplier: Double
        get() = 1.0 + minOf(10, contractStreak) * 0.10

    fun estimateHangarValue(): Long {
        val oreVal = hangarOres.entries.sumOf { (o, q) -> o.basePrice * q }
        val minVal = hangarMinerals.entries.sumOf { (m, q) -> m.basePrice * q }
        val moonVal = hangarMoonOres.entries.sumOf { (m, q) -> m.basePrice * q }
        val lootVal = hangarLoot.entries.sumOf { (l, q) -> l.basePrice * q }
        return oreVal + minVal + moonVal + lootVal
    }

    fun estimateNetWorth(): Long {
        val shipsVal = ownedShipIds.sumOf { GameCatalog.shipById[it]?.price ?: 0L }
        val extractorsVal = moonExtractors.values.sumOf { 500_000L * it.level }
        val sovVal = conqueredSystems.values.sumOf {
            5_000_000L + (if (it.hasOutpost) 12_000_000L else 0L) +
                (it.oreUpgradeLevel + it.anomalyUpgradeLevel + it.defenseLevel) * 4_000_000L
        }
        return credits + estimateCargoValue() + estimateHangarValue() + shipsVal + extractorsVal + sovVal
    }
}

data class StationHangarStorage(
    val ores: Map<OreType, Int> = emptyMap(),
    val minerals: Map<MineralType, Int> = emptyMap(),
    val moonOres: Map<MoonOreType, Int> = emptyMap(),
    val loot: Map<LootItemType, Int> = emptyMap()
) {
    fun isEmpty(): Boolean =
        ores.values.none { it > 0 } &&
        minerals.values.none { it > 0 } &&
        moonOres.values.none { it > 0 } &&
        loot.values.none { it > 0 }

    fun estimateValue(): Long =
        ores.entries.sumOf { (o, q) -> o.basePrice * q } +
        minerals.entries.sumOf { (m, q) -> m.basePrice * q } +
        moonOres.entries.sumOf { (m, q) -> m.basePrice * q } +
        loot.entries.sumOf { (l, q) -> l.basePrice * q }

    fun totalUnits(): Int =
        ores.values.sum() + minerals.values.sum() + moonOres.values.sum() + loot.values.sum()
}

enum class StationItemCategory {
    ORE, MINERAL, MOON_ORE, LOOT
}

data class StationItemKey(
    val systemId: String,
    val category: StationItemCategory,
    val enumOrdinal: Int
)

data class FreighterHaulJob(
    val fromSystemId: String,
    val fromLabel: String,
    val toSystemId: String,
    val hops: Int,
    val startedAtMs: Long,
    val endsAtMs: Long,
    val cargo: StationHangarStorage = StationHangarStorage()
)
