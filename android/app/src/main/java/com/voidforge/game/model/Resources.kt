package com.voidforge.game.model

enum class MineralType(
    val displayName: String,
    val basePrice: Long,
    val colorHex: Long
) {
    FERRITE("Ferrite", 4L, 0xFFD4D4D8),
    PYROCLITE("Pyroclite", 12L, 0xFFF59E0B),
    CORUNDUM("Corundum", 42L, 0xFF38BDF8),
    CRYOLITE("Cryolite", 115L, 0xFF22C55E),
    NEBULITE("Nebulite", 380L, 0xFFA855F7),
    AETHERIUM("Aetherium", 1_150L, 0xFF14B8A6),
    ASTRALITE("Astralite", 2_600L, 0xFFF43F5E),
    XENONITE("Xenonite", 9_800L, 0xFFF38020)
}

enum class OreType(
    val displayName: String,
    val tier: Int,
    val volumeM3: Double,
    val basePrice: Long,
    val minSec: Double,
    val maxSec: Double,
    val colorR: Float,
    val colorG: Float,
    val colorB: Float,
    val colorHex: Long,
    val refineYieldPer100: Map<MineralType, Int>
) {
    VELDITE(
        "Ferrostone", 1, 0.1, 14L, 0.5, 1.0,
        0.85f, 0.62f, 0.32f, 0xFFD99E52,
        mapOf(MineralType.FERRITE to 415)
    ),
    SCORIAM(
        "Cinderore", 1, 0.15, 24L, 0.4, 1.0,
        0.72f, 0.48f, 0.30f, 0xFFB87A4D,
        mapOf(MineralType.FERRITE to 346, MineralType.PYROCLITE to 173)
    ),
    PYROXENE(
        "Pyroclast", 2, 0.3, 52L, 0.3, 0.9,
        0.82f, 0.28f, 0.24f, 0xFFD1473D,
        mapOf(MineralType.FERRITE to 351, MineralType.PYROCLITE to 45, MineralType.CORUNDUM to 60)
    ),
    PLAGIOITE(
        "Aurite", 2, 0.35, 64L, 0.3, 0.8,
        0.92f, 0.78f, 0.28f, 0xFFEBC747,
        mapOf(MineralType.FERRITE to 107, MineralType.PYROCLITE to 213, MineralType.CORUNDUM to 107)
    ),
    KERNIFER(
        "Veridite", 3, 1.2, 230L, 0.0, 0.4,
        0.24f, 0.78f, 0.48f, 0xFF3DC77A,
        mapOf(MineralType.FERRITE to 134, MineralType.CORUNDUM to 267, MineralType.CRYOLITE to 134)
    ),
    JASPIRITE(
        "Azurlite", 3, 2.0, 460L, -0.2, 0.4,
        0.22f, 0.76f, 0.88f, 0xFF38C2E0,
        mapOf(MineralType.CORUNDUM to 350, MineralType.CRYOLITE to 95, MineralType.NEBULITE to 75)
    ),
    HAEMATITE(
        "Crimsonite", 4, 3.0, 790L, -0.4, 0.3,
        0.86f, 0.30f, 0.68f, 0xFFDB4DAD,
        mapOf(MineralType.CRYOLITE to 240, MineralType.NEBULITE to 135)
    ),
    HEDBERGINE(
        "Indigolite", 4, 3.0, 920L, -0.5, 0.2,
        0.48f, 0.44f, 0.92f, 0xFF7A70EB,
        mapOf(MineralType.PYROCLITE to 350, MineralType.CRYOLITE to 210, MineralType.NEBULITE to 165)
    ),
    SPODUMITE(
        "Voidstone", 5, 16.0, 3_600L, -1.0, 0.0,
        0.68f, 0.36f, 0.94f, 0xFFAD5CF0,
        mapOf(MineralType.FERRITE to 48_000, MineralType.PYROCLITE to 10_000, MineralType.CORUNDUM to 1_800, MineralType.CRYOLITE to 420)
    ),
    BISTORITE(
        "Thalassite", 5, 16.0, 5_400L, -1.0, -0.1,
        0.16f, 0.84f, 0.72f, 0xFF29D6B8,
        mapOf(MineralType.PYROCLITE to 12_000, MineralType.AETHERIUM to 450, MineralType.ASTRALITE to 110)
    ),
    ARKONITE(
        "Solarite", 6, 16.0, 7_800L, -1.0, -0.3,
        0.94f, 0.22f, 0.36f, 0xFFF0385C,
        mapOf(MineralType.FERRITE to 22_000, MineralType.CORUNDUM to 2_500, MineralType.ASTRALITE to 320)
    ),
    MERCOXIUM(
        "Abyssalite", 7, 40.0, 26_000L, -1.0, -0.6,
        0.98f, 0.48f, 0.12f, 0xFFFA7A1F,
        mapOf(MineralType.XENONITE to 280)
    ),
    ICE_GLACIER(
        "Glacial Ice Chunk", 1, 10.0, 1_400L, 0.0, 1.0,
        0.30f, 0.85f, 1.00f, 0xFF4DE0FF,
        mapOf(MineralType.FERRITE to 420, MineralType.PYROCLITE to 140, MineralType.CORUNDUM to 55)
    ),
    ICE_CLEARICING(
        "Clearicing Monolith", 2, 10.0, 4_800L, -0.3, 0.8,
        0.20f, 0.95f, 0.95f, 0xFF33F2F2,
        mapOf(MineralType.CRYOLITE to 180, MineralType.CORUNDUM to 120)
    ),
    ICE_BLUE_GLAZE(
        "Blue Glaze Monolith", 3, 10.0, 8_500L, -0.6, 0.4,
        0.15f, 0.65f, 1.00f, 0xFF26A6FF,
        mapOf(MineralType.CRYOLITE to 320, MineralType.NEBULITE to 45)
    ),
    ICE_DARK_GLAZE(
        "Dark Glaze Monolith", 4, 10.0, 16_500L, -1.0, 0.0,
        0.10f, 0.98f, 0.70f, 0xFF1AFFA6,
        mapOf(MineralType.CRYOLITE to 650, MineralType.AETHERIUM to 25)
    );

    val isIce: Boolean get() = this == ICE_GLACIER || this == ICE_CLEARICING || this == ICE_BLUE_GLAZE || this == ICE_DARK_GLAZE
}

enum class MoonOreType(
    val displayName: String,
    val basePrice: Long,
    val volumeM3: Double,
    val minSec: Double,
    val maxSec: Double,
    val colorHex: Long
) {
    BITUMENITE("Lunar Shale", 650L, 1.0, 0.1, 0.4, 0xFFA1A1AA),
    QUARTZITE("Selenite Crystal", 1_250L, 1.0, 0.0, 0.3, 0xFF60A5FA),
    SYLVINITE("Helium-3 Ice", 3_200L, 1.2, -0.3, 0.0, 0xFF34D399),
    ZEOLITE("Regolith Core", 7_500L, 1.4, -0.6, -0.2, 0xFFC084FC),
    VANADITE("Tidal Alloy", 16_500L, 1.8, -0.8, -0.4, 0xFFFB7185),
    MONAZITE("Eclipse Crystal", 42_000L, 2.0, -1.0, -0.7, 0xFFFAAD3F)
}

enum class LootItemType(
    val displayName: String,
    val basePrice: Long,
    val description: String,
    val colorHex: Long
) {
    SALVAGE_ALLOY("Salvaged Alloy", 2_400L, "Recovered hull plating from pirate wrecks.", 0xFFA1A1AA),
    OPTICAL_CIRCUIT("Optical Circuit", 8_500L, "Precision targeting optics found in data caches.", 0xFF38BDF8),
    ANCIENT_CORE("Ancient Relic Core", 32_000L, "Pre-collapse crystalline core from relic vaults.", 0xFFC084FC),
    FACTION_DATACORE("Faction Datacore", 78_000L, "Encrypted military schematics used in advanced manufacturing.", 0xFFF38020),
    COVERT_CHIP("Covert Nexus Chip", 195_000L, "Ultra-rare deep-null cryptographic chip.", 0xFFFAAD3F),
    XENO_CORE("Xenorift Bio-Core", 540_000L, "Volatile crystalline nucleus harvested inside Alien Space.", 0xFF34D399)
}

enum class SkillType(
    val displayName: String,
    val category: String,
    val description: String,
    val baseTrainSeconds: Long,
    val bonusPerLevel: String
) {
    NEURAL_MULTITASKING("Neural Multitasking", "Engineering", "Train multiple skills simultaneously: unlocks 1 concurrent skill slot per level (max 5 total).", 110L, "+1 Skill Slot (Max 5)"),
    MINING("Ore Extraction", "Industry", "Increases ore cutter yield by +10% per level.", 45L, "+10% Cutter Yield"),
    MOON_HARVESTING("Moon Harvesting", "Industry", "Allows +1 active Moon Extractor (Lv.5: Unlimited) & +12% moon yield per level.", 150L, "+1 Extractor (Lv.5: All), +12% Yield"),
    ORE_COMPRESSION("Ore Hold Ops", "Industry", "Expands ship ore hold capacity by +8% per level.", 75L, "+8% Ore Hold"),
    REPROCESSING("Refining Efficiency", "Industry", "Improves station ore refining efficiency by +4% per level.", 60L, "+4% Refine Efficiency"),
    FRIGATE_PILOTING("Frigate Command", "Piloting", "Required to pilot combat, mining, and exploration frigates.", 600L, "Unlocks Frigate-class hulls"),
    SHIELD_OPS("Shield Operations", "Defense", "Increases max shield HP & booster output by +8% per level.", 60L, "+8% Shield & Boost"),
    ARMOR_OPS("Armor Repair", "Defense", "Increases max armor HP & repairer output by +8% per level.", 60L, "+8% Armor & Rep"),
    CAPACITOR("Capacitor Mgmt", "Engineering", "Increases capacitor capacity & recharge by +8% per level.", 60L, "+8% Cap & Recharge"),
    GUNNERY("Weapon Systems", "Combat", "Increases turret & missile damage by +8% per level.", 60L, "+8% Weapon DPS"),
    DRONE_OPS("Drone Command", "Combat", "Increases combat & mining drone efficiency by +10% per level.", 90L, "+10% Drone Output"),
    EXPLORATION("System Scanning", "Exploration", "Improves system scan speed & stash loot value by +12% per level.", 75L, "+12% Scan & Loot"),
    INDUSTRIAL_PILOTING("Industrial Command", "Piloting", "Required to pilot mining barges, cryo-barges, and freighters.", 1200L, "Unlocks Industrial & Cryo hulls"),
    STRIP_MINING("Heavy Bore Ops", "Industry", "Increases barge/excavator plasma bore yield by +12% per level.", 120L, "+12% Bore Yield"),
    MANUFACTURING("Industrial Production", "Industry", "Boosts crafted item sell value (+10%/lvl), speeds build time (-10%/lvl), and unlocks +1 crafting slot per level.", 90L, "+10% Profit, -10% Time, +1 Slot"),
    CRUISER_PILOTING("Cruiser Command", "Piloting", "Required to pilot cruisers and battlecruisers.", 1800L, "Unlocks Cruiser-class hulls"),
    BATTLESHIP_PILOTING("Battleship Command", "Piloting", "Required to pilot flagship battleships.", 4500L, "Unlocks Battleship-class hulls"),
    SOVEREIGNTY("Sector Command", "Conquest", "Boosts Border-Sec & Void-Sec conquest speed & tax income by +15% per level.", 180L, "+15% Sector Speed & Tax"),
    CAPITAL_PILOTING("Capital Command", "Piloting", "Required to command 100m Siege Dreadnoughts.", 12000L, "Unlocks Siege Dreadnoughts");

    fun trainingDurationSec(currentLevel: Int): Long {
        val lvl = currentLevel.coerceAtLeast(1).toLong()
        return baseTrainSeconds * lvl * lvl * 3L
    }

    fun trainingCost(targetLevel: Int): Long {
        val baseCost = when (this) {
            MINING, ORE_COMPRESSION, REPROCESSING, FRIGATE_PILOTING, GUNNERY,
            SHIELD_OPS, ARMOR_OPS, CAPACITOR, EXPLORATION -> 25_000L
            NEURAL_MULTITASKING, DRONE_OPS, INDUSTRIAL_PILOTING,
            STRIP_MINING, MANUFACTURING, MOON_HARVESTING -> 120_000L
            CRUISER_PILOTING, BATTLESHIP_PILOTING, SOVEREIGNTY -> 450_000L
            CAPITAL_PILOTING -> 2_000_000L
        }
        val mult = when {
            targetLevel <= 1 -> 1L
            targetLevel == 2 -> 2L
            targetLevel == 3 -> 5L
            targetLevel == 4 -> 12L
            else -> 28L
        }
        return baseCost * mult
    }

    companion object {
        val progressiveOrder: List<SkillType> = listOf(
            MINING, ORE_COMPRESSION, REPROCESSING, FRIGATE_PILOTING, GUNNERY,
            SHIELD_OPS, ARMOR_OPS, CAPACITOR, EXPLORATION, NEURAL_MULTITASKING,
            DRONE_OPS, INDUSTRIAL_PILOTING, STRIP_MINING, MANUFACTURING,
            MOON_HARVESTING, CRUISER_PILOTING, BATTLESHIP_PILOTING,
            SOVEREIGNTY, CAPITAL_PILOTING
        )
    }
}

data class ManufacturingRecipe(
    val id: String,
    val name: String,
    val tier: Int,
    val description: String,
    val mineralCosts: Map<MineralType, Int> = emptyMap(),
    val moonOreCosts: Map<MoonOreType, Int> = emptyMap(),
    val baseDurationSeconds: Long,
    val baseSellPrice: Long,
    val accentHex: Long,
    val outputModuleId: String? = null
) {
    fun rawMaterialValue(): Long {
        val minVal = mineralCosts.entries.sumOf { (m, q) -> m.basePrice * q }
        val moonVal = moonOreCosts.entries.sumOf { (m, q) -> m.basePrice * q }
        return minVal + moonVal
    }
}

object ManufacturingCatalog {
    val recipes: List<ManufacturingRecipe> = listOf(
        ManufacturingRecipe(
            id = "thruster_conduit",
            name = "1MN Afterburner Blueprint",
            tier = 1,
            description = "Builds a usable 1MN Afterburner module (+75% sub-warp speed) into your Module Vault.",
            mineralCosts = mapOf(MineralType.FERRITE to 600, MineralType.PYROCLITE to 120),
            baseDurationSeconds = 120L,
            baseSellPrice = 25_000L,
            accentHex = 0xFFFA9F33,
            outputModuleId = "ab_mk1"
        ),
        ManufacturingRecipe(
            id = "drone_core",
            name = "Area Tractor Collector Blueprint",
            tier = 1,
            description = "Builds a usable Area Tractor Collector (Auto-Loot) module into your Module Vault.",
            mineralCosts = mapOf(MineralType.FERRITE to 1_500, MineralType.PYROCLITE to 450, MineralType.CORUNDUM to 90),
            baseDurationSeconds = 240L,
            baseSellPrice = 45_000L,
            accentHex = 0xFF38BDF8,
            outputModuleId = "auto_loot_mk1"
        ),
        ManufacturingRecipe(
            id = "nanite_plate",
            name = "Ore Yield Amplifier I Blueprint",
            tier = 2,
            description = "Builds a usable Ore Yield Amplifier I (+15% mining yield) into your Module Vault.",
            mineralCosts = mapOf(MineralType.FERRITE to 2_400, MineralType.PYROCLITE to 800, MineralType.CORUNDUM to 260, MineralType.CRYOLITE to 45),
            baseDurationSeconds = 480L,
            baseSellPrice = 110_000L,
            accentHex = 0xFF22C55E,
            outputModuleId = "mlu_mk1"
        ),
        ManufacturingRecipe(
            id = "moon_polymer",
            name = "Deep Core Cutter II Blueprint",
            tier = 2,
            description = "Builds a usable Deep Core Cutter II mining laser into your Module Vault.",
            mineralCosts = mapOf(MineralType.CORUNDUM to 120, MineralType.CRYOLITE to 60),
            moonOreCosts = mapOf(MoonOreType.BITUMENITE to 40),
            baseDurationSeconds = 600L,
            baseSellPrice = 185_000L,
            accentHex = 0xFF60A5FA,
            outputModuleId = "miner_mk2"
        ),
        ManufacturingRecipe(
            id = "cap_flux_coil",
            name = "5MN Surge Drive Blueprint",
            tier = 3,
            description = "Builds a usable 5MN Surge Drive (+220% speed burst) into your Module Vault.",
            mineralCosts = mapOf(
                MineralType.FERRITE to 3_200,
                MineralType.PYROCLITE to 1_100,
                MineralType.CORUNDUM to 450,
                MineralType.CRYOLITE to 180,
                MineralType.NEBULITE to 35
            ),
            baseDurationSeconds = 840L,
            baseSellPrice = 180_000L,
            accentHex = 0xFFA855F7,
            outputModuleId = "mwd_mk1"
        ),
        ManufacturingRecipe(
            id = "warp_matrix",
            name = "Drive Stabilizer I Blueprint",
            tier = 3,
            description = "Builds a usable Drive Stabilizer I (+2 Warp Stability) into your Module Vault.",
            mineralCosts = mapOf(
                MineralType.FERRITE to 5_500,
                MineralType.PYROCLITE to 2_000,
                MineralType.CORUNDUM to 950,
                MineralType.CRYOLITE to 420,
                MineralType.NEBULITE to 140,
                MineralType.AETHERIUM to 18
            ),
            baseDurationSeconds = 1_320L,
            baseSellPrice = 140_000L,
            accentHex = 0xFF14B8A6,
            outputModuleId = "wcs_mk1"
        ),
        ManufacturingRecipe(
            id = "hyper_reactor",
            name = "Large Shield Booster II Blueprint",
            tier = 4,
            description = "Builds a usable Large Shield Booster II (+360 Shield HP/cycle) into your Module Vault.",
            mineralCosts = mapOf(
                MineralType.FERRITE to 8_000,
                MineralType.PYROCLITE to 3_200,
                MineralType.CORUNDUM to 1_800,
                MineralType.CRYOLITE to 900,
                MineralType.NEBULITE to 420,
                MineralType.AETHERIUM to 95,
                MineralType.ASTRALITE to 25
            ),
            baseDurationSeconds = 2_100L,
            baseSellPrice = 950_000L,
            accentHex = 0xFFF43F5E,
            outputModuleId = "shield_mk2"
        ),
        ManufacturingRecipe(
            id = "quantum_nexus",
            name = "Plasma Bore I Blueprint",
            tier = 5,
            description = "Builds a usable Plasma Bore I industrial strip miner into your Module Vault.",
            mineralCosts = mapOf(
                MineralType.FERRITE to 12_000,
                MineralType.PYROCLITE to 5_000,
                MineralType.CORUNDUM to 3_000,
                MineralType.CRYOLITE to 1_600,
                MineralType.NEBULITE to 800,
                MineralType.AETHERIUM to 240,
                MineralType.ASTRALITE to 95,
                MineralType.XENONITE to 18
            ),
            baseDurationSeconds = 3_000L,
            baseSellPrice = 1_450_000L,
            accentHex = 0xFFF38020,
            outputModuleId = "strip_mk1"
        )
    )

    val recipeById: Map<String, ManufacturingRecipe> = recipes.associateBy { it.id }
}
