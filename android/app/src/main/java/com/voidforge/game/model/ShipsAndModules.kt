package com.voidforge.game.model

enum class ShipClass(val label: String) {
    Scout("Scout"),
    MINING_FRIGATE("Mining Frigate"),
    MINING_BARGE("Harvest Barge"),
    EXHUMER("Deep Excavator"),
    FRIGATE("Combat Frigate"),
    DESTROYER("Destroyer"),
    CRUISER("Cruiser"),
    BATTLECRUISER("Battlecruiser"),
    BATTLESHIP("Battleship"),
    EXPLORER("Covert Explorer"),
    HAULER("Industrial Freighter"),
    DREADNOUGHT("Capital Dreadnought")
}

enum class ModuleSlotType { HIGH, MID, LOW }

enum class BlackMarketTier { KNOCKOFF, NORMAL, BLACKMARKET }

enum class DamageType {
    EM,
    THERMAL,
    KINETIC,
    EXPLOSIVE
}

enum class ModuleCategory {
    MINING_LASER,
    STRIP_MINER,
    ICE_HARVESTING,
    TURRET,
    MISSILE,
    SMARTBOMB,
    SHIELD_BOOSTER,
    ARMOR_REPAIRER,
    AUTO_LOOT,
    AFTERBURNER,
    MICROWARPDRIVE,
    CAP_BATTERY,
    STASH_ANALYZER,
    MINING_UPGRADE,
    WEAPON_UPGRADE,
    WARP_STABILIZER,
    BASTION_CORE,
    SECTOR_CLAIM_LINK,
    RIFT_DRIVE,
    JUMP_PORTAL_DRIVE,
    TARGET_PAINTER,
    SENSOR_DISRUPTOR,
    ECM_JAMMER,
    ECCM_ARRAY,
    SHIELD_SIPHON
}

data class ModuleDef(
    val id: String,
    val name: String,
    val shortName: String,
    val slot: ModuleSlotType,
    val category: ModuleCategory,
    val price: Long,
    val cycleSeconds: Float,
    val capCost: Float,
    val rangeKm: Float,
    val powerValue: Float, // m3/cycle for miners, dmg/cycle for weapons, HP/cycle for reps, % for passive
    val requiresBarge: Boolean = false,
    val description: String,
    val requiresDreadnought: Boolean = false,
    val damageType: DamageType = DamageType.THERMAL,
    val armorPenetration: Float = 0.15f,
    val trackingSpeed: Float = 1.0f
)

data class ShipDef(
    val id: String,
    val name: String,
    val shipClass: ShipClass,
    val price: Long,
    val maxShield: Float,
    val maxArmor: Float,
    val maxHull: Float,
    val maxCap: Float,
    val capRechargeSec: Float,
    val maxSpeedMs: Float,
    val warpSpeedAu: Float,
    val oreHoldM3: Double,
    val maxTargets: Int,
    val highSlots: Int,
    val midSlots: Int,
    val lowSlots: Int,
    val droneBandwidth: Int,
    val miningBonusPct: Float = 0f,
    val combatBonusPct: Float = 0f,
    val scanBonusPct: Float = 0f,
    val hullShapeId: Int,
    val defaultModules: List<String>,
    val mineralBuildCost: Map<MineralType, Int> = emptyMap(),
    val description: String,
    val alignTimeSec: Float = 3.0f,
    val baseWarpStability: Int = 0,
    val requiredPilotingSkill: SkillType = SkillType.FRIGATE_PILOTING
) {
    val recommendedMinSecurity: Double
        get() = when (shipClass) {
            ShipClass.Scout, ShipClass.FRIGATE, ShipClass.MINING_FRIGATE -> 0.7
            ShipClass.DESTROYER, ShipClass.EXPLORER, ShipClass.MINING_BARGE, ShipClass.HAULER -> 0.1
            ShipClass.CRUISER, ShipClass.BATTLECRUISER, ShipClass.EXHUMER -> -0.4
            ShipClass.BATTLESHIP, ShipClass.DREADNOUGHT -> -1.0
        }

    val recommendedZoneLabel: String
        get() = when (shipClass) {
            ShipClass.Scout, ShipClass.FRIGATE, ShipClass.MINING_FRIGATE -> "Core-Sec (+0.7 to +1.0)"
            ShipClass.DESTROYER, ShipClass.EXPLORER, ShipClass.MINING_BARGE, ShipClass.HAULER -> "Border-Sec (+0.1 to +1.0)"
            ShipClass.CRUISER, ShipClass.BATTLECRUISER, ShipClass.EXHUMER -> "Early Void-Sec (-0.4 to +1.0)"
            ShipClass.BATTLESHIP, ShipClass.DREADNOUGHT -> "Deep Void-Sec (-1.0 to +1.0)"
        }

    val equivalentMiningHoldM3: Double
        get() = when (shipClass) {
            ShipClass.Scout -> 1_200.0
            ShipClass.FRIGATE, ShipClass.MINING_FRIGATE, ShipClass.EXPLORER -> 2_400.0
            ShipClass.DESTROYER -> 5_500.0
            ShipClass.CRUISER, ShipClass.MINING_BARGE -> 24_000.0
            ShipClass.BATTLECRUISER, ShipClass.EXHUMER -> 52_000.0
            ShipClass.BATTLESHIP, ShipClass.HAULER -> 120_000.0
            ShipClass.DREADNOUGHT -> 220_000.0
        }

    val baseSignatureRadius: Float
        get() = when (shipClass) {
            ShipClass.Scout -> 32f
            ShipClass.FRIGATE, ShipClass.MINING_FRIGATE, ShipClass.EXPLORER -> 44f
            ShipClass.DESTROYER -> 72f
            ShipClass.CRUISER, ShipClass.MINING_BARGE -> 135f
            ShipClass.BATTLECRUISER, ShipClass.EXHUMER -> 220f
            ShipClass.BATTLESHIP, ShipClass.HAULER -> 380f
            ShipClass.DREADNOUGHT -> 1400f
        }
}

object GameCatalog {
    val modules: List<ModuleDef> = listOf(
        // Mining High Slots
        ModuleDef(
            "miner_mk1", "Ore Cutter I", "CUT1", ModuleSlotType.HIGH, ModuleCategory.MINING_LASER,
            price = 8_500L, cycleSeconds = 14f, capCost = 14f, rangeKm = 12f, powerValue = 16f,
            description = "Basic civilian ore cutter. Extracts 16 m³ per 14s cycle."
        ),
        ModuleDef(
            "miner_mk2", "Deep Core Cutter II", "CUT2", ModuleSlotType.HIGH, ModuleCategory.MINING_LASER,
            price = 185_000L, cycleSeconds = 14f, capCost = 22f, rangeKm = 16f, powerValue = 36f,
            description = "High-efficiency ore cutter. Extracts 36 m³ per 14s cycle."
        ),
        ModuleDef(
            "strip_mk1", "Plasma Bore I", "BOR1", ModuleSlotType.HIGH, ModuleCategory.STRIP_MINER,
            price = 1_450_000L, cycleSeconds = 22f, capCost = 48f, rangeKm = 20f, powerValue = 145f,
            requiresBarge = true,
            description = "Industrial plasma bore for Barges & Excavators. 145 m³ per 22s cycle."
        ),
        ModuleDef(
            "nova_smartbomb", "Nova Smartbomb", "NOVA", ModuleSlotType.HIGH, ModuleCategory.SMARTBOMB,
            8_500_000L, 30f, 120f, 28f, 1_850f, false,
            "High-class AoE Nova Smartbomb (Cruiser+). Blasts ALL ships within 28 km for heavy Explosive damage. 30s cooldown.",
            false, DamageType.EXPLOSIVE, 0.35f, 1.0f
        ),
        ModuleDef(
            "strip_mk2", "Sovereign Plasma Bore II", "BOR2", ModuleSlotType.HIGH, ModuleCategory.STRIP_MINER,
            price = 14_500_000L, cycleSeconds = 20f, capCost = 62f, rangeKm = 26f, powerValue = 310f,
            requiresBarge = true,
            description = "Top-tier crystal-modulated plasma bore. 310 m³ per 20s cycle."
        ),
        ModuleDef(
            "ice_harvester_mk1", "Cryo Harvesting Beam I", "CRYO1", ModuleSlotType.HIGH, ModuleCategory.ICE_HARVESTING,
            price = 240_000L, cycleSeconds = 14f, capCost = 18f, rangeKm = 14f, powerValue = 65f,
            description = "Specialized subzero cryo harvesting beam designed to extract floating Ice Monolith Chunks."
        ),

        // Combat High Slots
        ModuleDef(
            "laser_mk1", "Light Pulse Laser I", "PLS1", ModuleSlotType.HIGH, ModuleCategory.TURRET,
            price = 12_000L, cycleSeconds = 3.2f, capCost = 10f, rangeKm = 18f, powerValue = 28f,
            description = "Rapid-fire EM pulse laser turret. High tracking vs frigates; strong vs shields.",
            damageType = DamageType.EM, armorPenetration = 0.12f, trackingSpeed = 1.35f
        ),
        ModuleDef(
            "rail_mk2", "Medium Railgun II", "RAL2", ModuleSlotType.HIGH, ModuleCategory.TURRET,
            price = 420_000L, cycleSeconds = 4.2f, capCost = 24f, rangeKm = 32f, powerValue = 98f,
            description = "Long-range Kinetic railgun with 35% Armor Penetration and high volley damage.",
            damageType = DamageType.KINETIC, armorPenetration = 0.35f, trackingSpeed = 0.78f
        ),
        ModuleDef(
            "missile_mk2", "Heavy Assault Launcher", "MSL2", ModuleSlotType.HIGH, ModuleCategory.MISSILE,
            price = 1_850_000L, cycleSeconds = 5.0f, capCost = 16f, rangeKm = 36f, powerValue = 185f,
            description = "Guided Explosive missiles with 25% Armor Penetration. Scales with target signature radius.",
            damageType = DamageType.EXPLOSIVE, armorPenetration = 0.25f, trackingSpeed = 0.90f
        ),
        ModuleDef(
            "tachyon_mk3", "Siege Tachyon Beam", "TCH3", ModuleSlotType.HIGH, ModuleCategory.TURRET,
            price = 18_000_000L, cycleSeconds = 6.0f, capCost = 65f, rangeKm = 48f, powerValue = 460f,
            description = "Capital-grade EM beam cannon with 28% Armor Penetration for Void-Sec ratting & conquest.",
            damageType = DamageType.EM, armorPenetration = 0.28f, trackingSpeed = 0.55f
        ),
        ModuleDef(
            "capital_siege_mk1", "Capital Siege Lance I", "CSL1", ModuleSlotType.HIGH, ModuleCategory.TURRET,
            price = 48_000_000L, cycleSeconds = 4.5f, capCost = 180f, rangeKm = 55f, powerValue = 2_850f,
            requiresDreadnought = true,
            description = "Capital Thermal spinal lance with 55% Armor Penetration required to breach Dreadnought plating. Dreadnought only.",
            damageType = DamageType.THERMAL, armorPenetration = 0.55f, trackingSpeed = 0.35f
        ),

        // Mid Slots
        ModuleDef(
            "shield_mk1", "Small Shield Booster", "SHB1", ModuleSlotType.MID, ModuleCategory.SHIELD_BOOSTER,
            price = 18_000L, cycleSeconds = 4.5f, capCost = 22f, rangeKm = 0f, powerValue = 75f,
            description = "Restores 75 Shield HP per cycle."
        ),
        ModuleDef(
            "shield_mk2", "Large Shield Booster II", "SHB2", ModuleSlotType.MID, ModuleCategory.SHIELD_BOOSTER,
            price = 950_000L, cycleSeconds = 5.0f, capCost = 58f, rangeKm = 0f, powerValue = 360f,
            description = "Heavy shield booster restoring 360 Shield HP per cycle."
        ),
        ModuleDef(
            "auto_loot_mk1", "Area Tractor Collector", "LOOT", ModuleSlotType.MID, ModuleCategory.AUTO_LOOT,
            price = 45_000L, cycleSeconds = 4.0f, capCost = 6f, rangeKm = 100f, powerValue = 1f,
            description = "Automated wide-area tractor beam. Scans the grid every cycle and automatically loots all pirate wrecks in range."
        ),
        ModuleDef(
            "ab_mk1", "1MN Afterburner", "AB1", ModuleSlotType.MID, ModuleCategory.AFTERBURNER,
            price = 25_000L, cycleSeconds = 6.0f, capCost = 14f, rangeKm = 0f, powerValue = 0.75f,
            description = "Boosts ship sub-warp thrust by +75% while active."
        ),
        ModuleDef(
            "mwd_mk1", "5MN Surge Drive", "SRG", ModuleSlotType.MID, ModuleCategory.MICROWARPDRIVE,
            price = 180_000L, cycleSeconds = 8.0f, capCost = 42f, rangeKm = 0f, powerValue = 2.2f,
            description = "Massive +220% speed burst to escape Interdiction Bubbles and gatecamps."
        ),
        ModuleDef(
            "cap_mk1", "Capacitor Battery I", "CAP1", ModuleSlotType.MID, ModuleCategory.CAP_BATTERY,
            price = 65_000L, cycleSeconds = 8.0f, capCost = 0f, rangeKm = 0f, powerValue = 60f,
            description = "Injects +60 Capacitor energy per cycle."
        ),
        ModuleDef(
            "analyzer_mk1", "Relic & Data Analyzer", "ANLZ", ModuleSlotType.MID, ModuleCategory.STASH_ANALYZER,
            price = 95_000L, cycleSeconds = 5.0f, capCost = 18f, rangeKm = 18f, powerValue = 1.5f,
            description = "Boosts stash decryption speed and rare drop chance."
        ),
        ModuleDef(
            "claim_link_mk1", "Sector Claim Link", "CLM", ModuleSlotType.MID, ModuleCategory.SECTOR_CLAIM_LINK,
            price = 2_500_000L, cycleSeconds = 10.0f, capCost = 35f, rangeKm = 25f, powerValue = 2.0f,
            description = "Doubles Border-Sec & Void-Sec sector capture speed on cleared beacons."
        ),
        ModuleDef(
            "painter_mk1", "Target Painter I", "PNT1", ModuleSlotType.MID, ModuleCategory.TARGET_PAINTER,
            price = 165_000L, cycleSeconds = 6.0f, capCost = 18f, rangeKm = 38f, powerValue = 0.45f,
            description = "EWAR: Blooms hostile signature radius by +45%, boosting turret tracking and missile damage."
        ),
        ModuleDef(
            "disruptor_mk1", "Sensor Disruptor I", "DSR1", ModuleSlotType.MID, ModuleCategory.SENSOR_DISRUPTOR,
            price = 210_000L, cycleSeconds = 6.5f, capCost = 22f, rangeKm = 34f, powerValue = 0.30f,
            description = "EWAR: Disrupts hostile targeting computers, reducing enemy weapon range and accuracy by 30%."
        ),
        ModuleDef(
            "ecm_mk1", "ECM Jammer I", "ECM1", ModuleSlotType.MID, ModuleCategory.ECM_JAMMER,
            price = 340_000L, cycleSeconds = 8.0f, capCost = 32f, rangeKm = 32f, powerValue = 5.0f,
            description = "Blackmarket EWAR: Completely disables target ship for 5.0s — halts movement, silences weapons, and blocks warping."
        ),
        ModuleDef(
            "shield_siphon_mk1", "Blackmarket Shield Siphon", "SIPH", ModuleSlotType.MID, ModuleCategory.SHIELD_SIPHON,
            price = 2_400_000L, cycleSeconds = 1.0f, capCost = 18f, rangeKm = 34f, powerValue = 160f,
            description = "Illicit Blackmarket Siphon: Channels a continuous stream of electricity that drains all of the target's shields over time and transfers them directly to yours."
        ),
        ModuleDef(
            "eccm_mk1", "ECCM Countermeasure Array", "ECCM", ModuleSlotType.MID, ModuleCategory.ECCM_ARRAY,
            price = 290_000L, cycleSeconds = 8.0f, capCost = 24f, rangeKm = 0f, powerValue = 0.65f,
            description = "Countermeasure: Purges active EWAR debuffs on cycle and grants +65% resistance to enemy ECM, painting, and disruption."
        ),
        ModuleDef(
            "rift_drive_mk1", "Xenorift Dimensional Drive", "RIFT", ModuleSlotType.MID, ModuleCategory.RIFT_DRIVE,
            price = 18_000_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 1f,
            description = "Opens a portal into Alien Space for massive Xenocrystal and XenoCore rewards. Going AFK guarantees ship loss."
        ),
        ModuleDef(
            "jump_portal_mk1", "Singularity Jump Portal", "PORTAL", ModuleSlotType.MID, ModuleCategory.JUMP_PORTAL_DRIVE,
            price = 2_500_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 1f,
            description = "Freighter-only singularity drive. Activate outside a Starport to open a black hole directly to any system's Starport tether."
        ),

        // Low Slots
        ModuleDef(
            "armor_mk1", "Small Armor Repairer", "ARM1", ModuleSlotType.LOW, ModuleCategory.ARMOR_REPAIRER,
            price = 22_000L, cycleSeconds = 5.0f, capCost = 20f, rangeKm = 0f, powerValue = 70f,
            description = "Repairs 70 Armor HP per cycle."
        ),
        ModuleDef(
            "mlu_mk1", "Ore Yield Amplifier I", "YLD1", ModuleSlotType.LOW, ModuleCategory.MINING_UPGRADE,
            price = 110_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 0.15f,
            description = "Passive: +15% ore cutter & plasma bore yield."
        ),
        ModuleDef(
            "mlu_mk2", "Ore Yield Amplifier II", "YLD2", ModuleSlotType.LOW, ModuleCategory.MINING_UPGRADE,
            price = 1_600_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 0.30f,
            description = "Passive: +30% ore cutter & plasma bore yield."
        ),
        ModuleDef(
            "dmg_mk1", "Ballistic & Heat Sink", "DMG1", ModuleSlotType.LOW, ModuleCategory.WEAPON_UPGRADE,
            price = 240_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 0.18f,
            description = "Passive: +18% turret & missile damage."
        ),
        ModuleDef(
            "wcs_mk1", "Drive Stabilizer I", "STB1", ModuleSlotType.LOW, ModuleCategory.WARP_STABILIZER,
            price = 140_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 2f,
            description = "Passive: +2 Warp Drive Stability to break pirate warp scramblers."
        ),
        ModuleDef(
            "wcs_mk2", "Covert Drive Stabilizer II", "STB2", ModuleSlotType.LOW, ModuleCategory.WARP_STABILIZER,
            price = 1_850_000L, cycleSeconds = 0f, capCost = 0f, rangeKm = 0f, powerValue = 3f,
            description = "Passive: +3 Warp Drive Stability against heavy Void-Sec tacklers."
        ),
        ModuleDef(
            "bastion_mk1", "Bastion Overdrive Core", "BAST", ModuleSlotType.MID, ModuleCategory.BASTION_CORE,
            price = 2_800_000L, cycleSeconds = 10f, capCost = 25f, rangeKm = 0f, powerValue = 0.65f,
            description = "Cruiser+ Siege Core: Completely stops ship (0 m/s, warp locked) and diverts engine power to +65% Weapon DPS, +85% Shield Boost & +2.5%/s shield regen."
        )
    )

    private val blackMarketOrigins = listOf(
        "Syndicate-Modded Store Spec",
        "Outer-Rim NPC Industry Mod",
        "Cartel Overclocked Prototype",
        "Rogue Foundry Modified Spec"
    )

    fun getBaseModuleId(id: String): String = when {
        id.startsWith("bm_ko_") -> id.removePrefix("bm_ko_")
        id.startsWith("bm_mod_") -> id.removePrefix("bm_mod_")
        else -> id
    }

    fun getBlackMarketTier(id: String): BlackMarketTier = when {
        id.startsWith("bm_ko_") -> BlackMarketTier.KNOCKOFF
        id.startsWith("bm_mod_") -> BlackMarketTier.BLACKMARKET
        else -> BlackMarketTier.NORMAL
    }

    fun getBlackMarketVariantId(baseId: String, tier: BlackMarketTier): String {
        val clean = getBaseModuleId(baseId)
        return when (tier) {
            BlackMarketTier.KNOCKOFF -> "bm_ko_$clean"
            BlackMarketTier.BLACKMARKET -> "bm_mod_$clean"
            BlackMarketTier.NORMAL -> clean
        }
    }

    fun getBlackMarketOrigin(baseId: String): String {
        var h = 0
        for (c in baseId) h = (h * 31 + c.code) and 0x7FFFFFFF
        return blackMarketOrigins[h % blackMarketOrigins.size]
    }

    val moduleById: Map<String, ModuleDef> = buildMap {
        for (m in modules) {
            put(m.id, m)
            val koId = "bm_ko_${m.id}"
            put(
                koId,
                m.copy(
                    id = koId,
                    name = "${m.name} [Knockoff]",
                    shortName = "${m.shortName}-K",
                    price = maxOf(500L, (m.price * 0.45).toLong()),
                    cycleSeconds = if (m.cycleSeconds > 0f) m.cycleSeconds * 1.12f else 0f,
                    capCost = if (m.capCost > 0f) m.capCost * 1.15f else 0f,
                    rangeKm = if (m.rangeKm > 0f) m.rangeKm * 0.90f else 0f,
                    powerValue = m.powerValue * 0.80f,
                    description = "[Cheap Knockoff] Unlicensed replica (-20% output, +15% cap, slower cycle). ${m.description}"
                )
            )
            val bmId = "bm_mod_${m.id}"
            val origin = getBlackMarketOrigin(m.id)
            put(
                bmId,
                m.copy(
                    id = bmId,
                    name = "${m.name} [Blackmarket]",
                    shortName = "${m.shortName}*",
                    price = maxOf(1_000L, (m.price * 1.35).toLong()),
                    cycleSeconds = if (m.cycleSeconds > 0f) m.cycleSeconds * 0.88f else 0f,
                    capCost = if (m.capCost > 0f) m.capCost * 0.90f else 0f,
                    rangeKm = if (m.rangeKm > 0f) m.rangeKm * 1.15f else 0f,
                    powerValue = m.powerValue * 1.30f,
                    description = "[Blackmarket • $origin] Illicitly modified (+30% output, -12% cycle, -10% cap). ${m.description}"
                )
            )
        }
    }

    val ships: List<ShipDef> = listOf(
        ShipDef(
            id = "barge_frostbite", name = "Frostbite Cryo-Barge", shipClass = ShipClass.MINING_BARGE,
            price = 5_775_000L, maxShield = 1_450f, maxArmor = 1_200f, maxHull = 1_100f,
            maxCap = 350f, capRechargeSec = 30f, maxSpeedMs = 220f, warpSpeedAu = 3.8f,
            oreHoldM3 = 8_500.0, maxTargets = 4, highSlots = 2, midSlots = 3, lowSlots = 3,
            droneBandwidth = 3, miningBonusPct = 50f, hullShapeId = 13,
            defaultModules = listOf("ice_harvester_mk1", "ice_harvester_mk1", "shield_mk1", "auto_loot_mk1", "ab_mk1", "mlu_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 200_000, MineralType.PYROCLITE to 42_500, MineralType.CORUNDUM to 10_625, MineralType.CRYOLITE to 2_750),
            description = "Gifted subzero Cryo-Barge fitted with dual Cryo Harvesting Beams and an 8,500 m³ insulated ice hold. Fast shortcut to earn your next ship.",
            alignTimeSec = 3.8f, baseWarpStability = 0, requiredPilotingSkill = SkillType.INDUSTRIAL_PILOTING
        ),
        ShipDef(
            id = "corvette_drifter", name = "Drifter Mk I", shipClass = ShipClass.Scout,
            price = 0L, maxShield = 220f, maxArmor = 180f, maxHull = 160f,
            maxCap = 220f, capRechargeSec = 18f, maxSpeedMs = 310f, warpSpeedAu = 4.5f,
            oreHoldM3 = 180.0, maxTargets = 2, highSlots = 2, midSlots = 1, lowSlots = 1,
            droneBandwidth = 2, miningBonusPct = 0f, combatBonusPct = 0f, hullShapeId = 0,
            defaultModules = listOf("miner_mk1", "laser_mk1", "shield_mk1", "armor_mk1"),
            description = "Basic station-gifted utility scout.",
            alignTimeSec = 2.2f, baseWarpStability = 0, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "miner_prospector", name = "Sifter", shipClass = ShipClass.MINING_FRIGATE,
            price = 481_250L, maxShield = 480f, maxArmor = 360f, maxHull = 320f,
            maxCap = 240f, capRechargeSec = 32f, maxSpeedMs = 280f, warpSpeedAu = 4.2f,
            oreHoldM3 = 1_500.0, maxTargets = 3, highSlots = 2, midSlots = 3, lowSlots = 2,
            droneBandwidth = 2, miningBonusPct = 25f, hullShapeId = 1,
            defaultModules = listOf("miner_mk1", "miner_mk1", "shield_mk1", "auto_loot_mk1", "ab_mk1", "mlu_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 17_500, MineralType.PYROCLITE to 4_375, MineralType.CORUNDUM to 1_063),
            description = "Dedicated mining frigate with twin laser hardpoints and a 1,500 m³ ore bay.",
            alignTimeSec = 2.4f, baseWarpStability = 0, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "combat_viper", name = "Viper", shipClass = ShipClass.FRIGATE,
            price = 618_750L, maxShield = 640f, maxArmor = 520f, maxHull = 420f,
            maxCap = 260f, capRechargeSec = 26f, maxSpeedMs = 420f, warpSpeedAu = 5.0f,
            oreHoldM3 = 120.0, maxTargets = 4, highSlots = 3, midSlots = 2, lowSlots = 2,
            droneBandwidth = 2, combatBonusPct = 20f, hullShapeId = 3,
            defaultModules = listOf("laser_mk1", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 22_500, MineralType.PYROCLITE to 5_625, MineralType.CORUNDUM to 1_375),
            description = "Agile combat frigate built for Core-Sec and Border-Sec pirate anomalies.",
            alignTimeSec = 2.0f, baseWarpStability = 0, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "explorer_specter", name = "Specter", shipClass = ShipClass.EXPLORER,
            price = 2_268_750L, maxShield = 580f, maxArmor = 460f, maxHull = 400f,
            maxCap = 320f, capRechargeSec = 24f, maxSpeedMs = 490f, warpSpeedAu = 6.5f,
            oreHoldM3 = 450.0, maxTargets = 4, highSlots = 2, midSlots = 3, lowSlots = 2,
            droneBandwidth = 2, scanBonusPct = 60f, hullShapeId = 6,
            defaultModules = listOf("laser_mk1", "miner_mk2", "analyzer_mk1", "auto_loot_mk1", "ab_mk1", "shield_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 56_250, MineralType.PYROCLITE to 15_625, MineralType.CORUNDUM to 5_625, MineralType.CRYOLITE to 1_188),
            description = "Covert exploration frigate. Reveals 5 hidden multi-million Cr sites per system that stay on your HUD for any ship.",
            alignTimeSec = 1.8f, baseWarpStability = 2, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "miner_harvester", name = "Harvester Mk II", shipClass = ShipClass.MINING_FRIGATE,
            price = 3_300_000L, maxShield = 920f, maxArmor = 720f, maxHull = 600f,
            maxCap = 380f, capRechargeSec = 30f, maxSpeedMs = 260f, warpSpeedAu = 4.0f,
            oreHoldM3 = 4_200.0, maxTargets = 4, highSlots = 3, midSlots = 3, lowSlots = 2,
            droneBandwidth = 2, miningBonusPct = 45f, hullShapeId = 1,
            defaultModules = listOf("miner_mk2", "miner_mk2", "miner_mk2", "shield_mk1", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 81_250, MineralType.PYROCLITE to 22_500, MineralType.CORUNDUM to 7_750, MineralType.CRYOLITE to 1_875),
            description = "Upgraded tri-cutter mining frigate for extended Border-Sec belt runs.",
            alignTimeSec = 2.4f, baseWarpStability = 0, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "combat_talon", name = "Talon", shipClass = ShipClass.DESTROYER,
            price = 4_400_000L, maxShield = 1_350f, maxArmor = 1_100f, maxHull = 950f,
            maxCap = 460f, capRechargeSec = 28f, maxSpeedMs = 340f, warpSpeedAu = 4.5f,
            oreHoldM3 = 220.0, maxTargets = 5, highSlots = 4, midSlots = 2, lowSlots = 3,
            droneBandwidth = 2, combatBonusPct = 35f, hullShapeId = 3,
            defaultModules = listOf("rail_mk2", "rail_mk2", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 110_000, MineralType.PYROCLITE to 30_000, MineralType.CORUNDUM to 10_250, MineralType.CRYOLITE to 2_500),
            description = "Heavy gunship destroyer that shreds frigate and destroyer pirate fleets.",
            alignTimeSec = 2.8f, baseWarpStability = 0, requiredPilotingSkill = SkillType.FRIGATE_PILOTING
        ),
        ShipDef(
            id = "hauler_mammoth", name = "Titan Freighter", shipClass = ShipClass.HAULER,
            price = 8_937_500L, maxShield = 2_400f, maxArmor = 2_100f, maxHull = 2_600f,
            maxCap = 540f, capRechargeSec = 36f, maxSpeedMs = 0f, warpSpeedAu = 0f,
            oreHoldM3 = 10_000_000.0, maxTargets = 2, highSlots = 1, midSlots = 3, lowSlots = 3,
            droneBandwidth = 0, hullShapeId = 7,
            defaultModules = listOf("jump_portal_mk1", "shield_mk2"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 262_500, MineralType.PYROCLITE to 62_500, MineralType.CORUNDUM to 16_875, MineralType.CRYOLITE to 5_000),
            description = "Massive 36,000 m³ industrial ore & moon-chunk freighter.",
            alignTimeSec = 4.8f, baseWarpStability = 0, requiredPilotingSkill = SkillType.INDUSTRIAL_PILOTING
        ),
        ShipDef(
            id = "barge_excavator", name = "Excavator", shipClass = ShipClass.MINING_BARGE,
            price = 25_437_500L, maxShield = 4_200f, maxArmor = 3_200f, maxHull = 2_800f,
            maxCap = 900f, capRechargeSec = 32f, maxSpeedMs = 175f, warpSpeedAu = 3.2f,
            oreHoldM3 = 24_000.0, maxTargets = 4, highSlots = 2, midSlots = 3, lowSlots = 3,
            droneBandwidth = 4, miningBonusPct = 85f, hullShapeId = 2,
            defaultModules = listOf("strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 575_000, MineralType.PYROCLITE to 140_000, MineralType.CORUNDUM to 42_500, MineralType.CRYOLITE to 14_000, MineralType.NEBULITE to 3_750),
            description = "Armored Harvest Barge with dual Plasma Bores, 4 defense drones, and a 24,000 m³ hold.",
            alignTimeSec = 4.0f, baseWarpStability = 0, requiredPilotingSkill = SkillType.INDUSTRIAL_PILOTING
        ),
        ShipDef(
            id = "combat_valkyrie", name = "Corsair", shipClass = ShipClass.CRUISER,
            price = 33_000_000L, maxShield = 4_800f, maxArmor = 3_900f, maxHull = 3_400f,
            maxCap = 1_100f, capRechargeSec = 30f, maxSpeedMs = 265f, warpSpeedAu = 3.6f,
            oreHoldM3 = 450.0, maxTargets = 5, highSlots = 4, midSlots = 3, lowSlots = 4,
            droneBandwidth = 3, combatBonusPct = 55f, hullShapeId = 4,
            defaultModules = listOf("missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "ab_mk1", "cap_mk1", "dmg_mk1", "dmg_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 725_000, MineralType.PYROCLITE to 181_250, MineralType.CORUNDUM to 53_750, MineralType.CRYOLITE to 18_750, MineralType.NEBULITE to 5_000),
            description = "Versatile combat cruiser capable of clearing Border-Sec & early Void-Sec anomalies.",
            alignTimeSec = 3.6f, baseWarpStability = 0, requiredPilotingSkill = SkillType.CRUISER_PILOTING
        ),
        ShipDef(
            id = "barge_vanguard", name = "Vanguard Harvester", shipClass = ShipClass.MINING_BARGE,
            price = 93_500_000L, maxShield = 8_500f, maxArmor = 6_800f, maxHull = 5_800f,
            maxCap = 1_650f, capRechargeSec = 30f, maxSpeedMs = 160f, warpSpeedAu = 3.0f,
            oreHoldM3 = 52_000.0, maxTargets = 5, highSlots = 3, midSlots = 4, lowSlots = 3,
            droneBandwidth = 5, miningBonusPct = 135f, hullShapeId = 2,
            defaultModules = listOf("strip_mk1", "strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 1_625_000, MineralType.PYROCLITE to 437_500, MineralType.CORUNDUM to 127_500, MineralType.CRYOLITE to 47_500, MineralType.NEBULITE to 20_000, MineralType.AETHERIUM to 3_625),
            description = "Heavy Border/Void-Sec harvest barge with triple Plasma Bores, 5 combat drones, and a 52,000 m³ hold.",
            alignTimeSec = 4.2f, baseWarpStability = 0, requiredPilotingSkill = SkillType.INDUSTRIAL_PILOTING
        ),
        ShipDef(
            id = "combat_bastion", name = "Bastion", shipClass = ShipClass.BATTLECRUISER,
            price = 116_875_000L, maxShield = 11_500f, maxArmor = 9_400f, maxHull = 8_200f,
            maxCap = 2_200f, capRechargeSec = 32f, maxSpeedMs = 215f, warpSpeedAu = 3.1f,
            oreHoldM3 = 650.0, maxTargets = 6, highSlots = 5, midSlots = 4, lowSlots = 4,
            droneBandwidth = 5, combatBonusPct = 85f, hullShapeId = 4,
            defaultModules = listOf("missile_mk2", "missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "cap_mk1", "claim_link_mk1", "ab_mk1", "dmg_mk1", "dmg_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 2_000_000, MineralType.PYROCLITE to 525_000, MineralType.CORUNDUM to 160_000, MineralType.CRYOLITE to 57_500, MineralType.NEBULITE to 18_125, MineralType.AETHERIUM to 5_125),
            description = "Frontline Void-Sec battlecruiser engineered for ratting and sector conquest.",
            alignTimeSec = 4.8f, baseWarpStability = 0, requiredPilotingSkill = SkillType.CRUISER_PILOTING
        ),
        ShipDef(
            id = "exhumer_sovereign", name = "Sovereign Bore", shipClass = ShipClass.EXHUMER,
            price = 522_500_000L, maxShield = 24_000f, maxArmor = 18_500f, maxHull = 15_000f,
            maxCap = 4_000f, capRechargeSec = 28f, maxSpeedMs = 150f, warpSpeedAu = 2.8f,
            oreHoldM3 = 160_000.0, maxTargets = 6, highSlots = 4, midSlots = 4, lowSlots = 4,
            droneBandwidth = 6, miningBonusPct = 240f, hullShapeId = 2,
            defaultModules = listOf("strip_mk2", "strip_mk2", "strip_mk2", "strip_mk2", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2", "mlu_mk2"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 7_000_000, MineralType.PYROCLITE to 2_000_000, MineralType.CORUNDUM to 600_000, MineralType.CRYOLITE to 218_750, MineralType.NEBULITE to 70_000, MineralType.AETHERIUM to 20_000, MineralType.ASTRALITE to 7_125, MineralType.XENONITE to 1_025),
            description = "Pinnacle Deep-Void mining fortress: Quad Plasma Bores, 6 heavy defense drones, and a massive 160,000 m³ ore bay.",
            alignTimeSec = 5.4f, baseWarpStability = 1, requiredPilotingSkill = SkillType.INDUSTRIAL_PILOTING
        ),
        ShipDef(
            id = "combat_leviathan", name = "Colossus", shipClass = ShipClass.BATTLESHIP,
            price = 577_500_000L, maxShield = 34_000f, maxArmor = 28_000f, maxHull = 24_000f,
            maxCap = 5_400f, capRechargeSec = 32f, maxSpeedMs = 165f, warpSpeedAu = 2.6f,
            oreHoldM3 = 1_500.0, maxTargets = 6, highSlots = 6, midSlots = 4, lowSlots = 5,
            droneBandwidth = 6, combatBonusPct = 165f, hullShapeId = 5,
            defaultModules = listOf("tachyon_mk3", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "claim_link_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 7_750_000, MineralType.PYROCLITE to 2_250_000, MineralType.CORUNDUM to 656_250, MineralType.CRYOLITE to 237_500, MineralType.NEBULITE to 75_000, MineralType.AETHERIUM to 21_875, MineralType.ASTRALITE to 8_375, MineralType.XENONITE to 1_150),
            description = "Flagship battleship built for heavy Void-Sec fleets, gatecamps, and conquest. Cannot pierce Dreadnought capital armor solo.",
            alignTimeSec = 5.8f, baseWarpStability = 1, requiredPilotingSkill = SkillType.BATTLESHIP_PILOTING
        ),
        ShipDef(
            id = "dread_sovereign", name = "Aegis Sovereign", shipClass = ShipClass.DREADNOUGHT,
            price = 2_543_750_000L, maxShield = 145_000f, maxArmor = 125_000f, maxHull = 105_000f,
            maxCap = 18_000f, capRechargeSec = 38f, maxSpeedMs = 118f, warpSpeedAu = 2.2f,
            oreHoldM3 = 2_800.0, maxTargets = 7, highSlots = 7, midSlots = 5, lowSlots = 6,
            droneBandwidth = 8, combatBonusPct = 240f, hullShapeId = 8,
            defaultModules = listOf("capital_siege_mk1", "capital_siege_mk1", "capital_siege_mk1", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "cap_mk1", "claim_link_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1", "wcs_mk2"),
            mineralBuildCost = mapOf(MineralType.FERRITE to 33_750_000, MineralType.PYROCLITE to 8_750_000, MineralType.CORUNDUM to 2_750_000, MineralType.CRYOLITE to 1_000_000, MineralType.NEBULITE to 337_500, MineralType.AETHERIUM to 100_000, MineralType.ASTRALITE to 37_500, MineralType.XENONITE to 6_875),
            description = "Apex Capital Dreadnought armed with Siege Lances. Required to destroy -0.6 to -0.9 Dreadnoughts and Apex Throne's twin capital guards.",
            alignTimeSec = 7.5f, baseWarpStability = 4, requiredPilotingSkill = SkillType.CAPITAL_PILOTING
        )
    )

    val shipById: Map<String, ShipDef> = ships.associateBy { it.id }
}
