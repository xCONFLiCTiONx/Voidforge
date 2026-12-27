package com.voidforge.game.model

enum class SecurityBand(val label: String, val colorHex: Long) {
    HIGH_SEC("CORE-SEC", 0xFF22C55E),
    LOW_SEC("BORDER-SEC", 0xFFFAAD3F),
    NULL_SEC("VOID-SEC", 0xFFEF4444)
}

data class MoonDef(
    val id: String,
    val name: String,
    val oreType: MoonOreType,
    val richness: Float // 0.8f to 1.8f multiplier
)

data class StarSystemDef(
    val id: String,
    val name: String,
    val region: String,
    val security: Double, // 1.0 down to -1.0
    val mapX: Float,      // 0..1 normalized star map coordinates
    val mapY: Float,
    val connections: List<String>,
    val hasStation: Boolean,
    val stationName: String?,
    val beltCount: Int,
    val moons: List<MoonDef>,
    val nebulaR: Float,
    val nebulaG: Float,
    val nebulaB: Float,
    val marketPriceMultiplier: Double, // Core-Sec hub = 1.0, Border-Sec = 1.08, Void-Sec = 1.18
    val citadelTier: Int = 1,          // 1 = Sanctuary Outpost, 2 = Bulwark Bastion, 3 = Starforge Hub
    val sunAngleRad: Float = 0.7f
) {
    val securityBand: SecurityBand
        get() = when {
            security >= 0.5 -> SecurityBand.HIGH_SEC
            security >= 0.1 -> SecurityBand.LOW_SEC
            else -> SecurityBand.NULL_SEC
        }

    val isConquerable: Boolean get() = security <= 0.4

    fun availableOres(): List<OreType> = OreType.entries.filter {
        security >= it.minSec - 0.01 && security <= it.maxSec + 0.01
    }.ifEmpty { listOf(OreType.VELDITE) }
}

object GalaxyMap {
    val systems: List<StarSystemDef> = listOf(
        // === REGION 1: AURELIA CORE (CORE-SEC 1.0 - 0.5) ===
        StarSystemDef(
            id = "helios_prime", name = "Helios Prime", region = "Aurelia Core",
            security = 1.0, mapX = 0.14f, mapY = 0.48f,
            connections = listOf("solaris_gate", "veridian_belt", "kestrel_dock"),
            hasStation = true, stationName = "Helios Prime Starforge",
            beltCount = 3, moons = listOf(
                MoonDef("hel_m1", "Helios I - Moon 1", MoonOreType.BITUMENITE, 0.90f),
                MoonDef("hel_m2", "Helios III - Moon 2", MoonOreType.QUARTZITE, 0.85f)
            ),
            nebulaR = 0.16f, nebulaG = 0.24f, nebulaB = 0.42f,
            marketPriceMultiplier = 1.00,
            citadelTier = 3, sunAngleRad = 0.65f
        ),
        StarSystemDef(
            id = "solaris_gate", name = "Solaris Gate", region = "Aurelia Core",
            security = 0.9, mapX = 0.23f, mapY = 0.30f,
            connections = listOf("helios_prime", "foundry_nine", "veridian_belt"),
            hasStation = true, stationName = "Solaris Bulwark Refinery",
            beltCount = 3, moons = listOf(
                MoonDef("sol_m1", "Solaris II - Moon 1", MoonOreType.BITUMENITE, 0.95f),
                MoonDef("sol_m2", "Solaris IV - Moon 1", MoonOreType.QUARTZITE, 0.90f)
            ),
            nebulaR = 0.20f, nebulaG = 0.26f, nebulaB = 0.38f,
            marketPriceMultiplier = 1.01,
            citadelTier = 2, sunAngleRad = 1.15f
        ),
        StarSystemDef(
            id = "veridian_belt", name = "Veridian Belt", region = "Aurelia Core",
            security = 0.8, mapX = 0.25f, mapY = 0.55f,
            connections = listOf("helios_prime", "solaris_gate", "kestrel_dock", "amber_cross"),
            hasStation = true, stationName = "Veridian Ore Starport",
            beltCount = 4, moons = listOf(
                MoonDef("ver_m1", "Veridian III - Moon 1", MoonOreType.BITUMENITE, 1.00f),
                MoonDef("ver_m2", "Veridian V - Moon 2", MoonOreType.QUARTZITE, 0.95f)
            ),
            nebulaR = 0.14f, nebulaG = 0.30f, nebulaB = 0.34f,
            marketPriceMultiplier = 1.02,
            citadelTier = 2, sunAngleRad = 1.75f
        ),
        StarSystemDef(
            id = "kestrel_dock", name = "Kestrel Dock", region = "Aurelia Core",
            security = 0.7, mapX = 0.20f, mapY = 0.76f,
            connections = listOf("helios_prime", "veridian_belt", "bastion_watch"),
            hasStation = true, stationName = "Kestrel Shipyard Starforge",
            beltCount = 3, moons = listOf(
                MoonDef("kes_m1", "Kestrel II - Moon 1", MoonOreType.BITUMENITE, 1.00f),
                MoonDef("kes_m2", "Kestrel IV - Moon 1", MoonOreType.QUARTZITE, 1.05f)
            ),
            nebulaR = 0.24f, nebulaG = 0.22f, nebulaB = 0.36f,
            marketPriceMultiplier = 1.03,
            citadelTier = 3, sunAngleRad = 2.30f
        ),
        StarSystemDef(
            id = "foundry_nine", name = "Foundry Nine", region = "Aurelia Core",
            security = 0.6, mapX = 0.34f, mapY = 0.22f,
            connections = listOf("solaris_gate", "amber_cross", "cinder_entry"),
            hasStation = true, stationName = "Foundry IX Bulwark",
            beltCount = 4, moons = listOf(
                MoonDef("fnd_m1", "Foundry III - Moon 1", MoonOreType.BITUMENITE, 1.10f),
                MoonDef("fnd_m2", "Foundry VI - Moon 1", MoonOreType.QUARTZITE, 1.05f)
            ),
            nebulaR = 0.30f, nebulaG = 0.20f, nebulaB = 0.26f,
            marketPriceMultiplier = 1.04,
            citadelTier = 2, sunAngleRad = 2.85f
        ),
        StarSystemDef(
            id = "amber_cross", name = "Amber Cross", region = "Aurelia Core",
            security = 0.5, mapX = 0.36f, mapY = 0.48f,
            connections = listOf("veridian_belt", "foundry_nine", "bastion_watch", "cinder_entry", "rust_hollow"),
            hasStation = true, stationName = "Amber Border Bulwark",
            beltCount = 4, moons = listOf(
                MoonDef("amb_m1", "Amber II - Moon 1", MoonOreType.QUARTZITE, 1.15f),
                MoonDef("amb_m2", "Amber V - Moon 1", MoonOreType.SYLVINITE, 0.90f)
            ),
            nebulaR = 0.34f, nebulaG = 0.22f, nebulaB = 0.18f,
            marketPriceMultiplier = 1.05,
            citadelTier = 2, sunAngleRad = 3.40f
        ),
        StarSystemDef(
            id = "bastion_watch", name = "Bastion Watch", region = "Aurelia Core",
            security = 0.4, mapX = 0.33f, mapY = 0.74f,
            connections = listOf("kestrel_dock", "amber_cross", "pyre_rift"),
            hasStation = true, stationName = "Bastion Watch Outpost",
            beltCount = 3, moons = listOf(
                MoonDef("bas_m1", "Bastion I - Moon 1", MoonOreType.QUARTZITE, 1.15f),
                MoonDef("bas_m2", "Bastion IV - Moon 2", MoonOreType.SYLVINITE, 0.95f)
            ),
            nebulaR = 0.28f, nebulaG = 0.22f, nebulaB = 0.30f,
            marketPriceMultiplier = 1.05,
            citadelTier = 2, sunAngleRad = 3.95f
        ),

        // === REGION 2: CINDER REACH (BORDER-SEC 0.3 to VOID-SEC -0.2) ===
        StarSystemDef(
            id = "cinder_entry", name = "Cinder Entry", region = "Cinder Reach",
            security = 0.3, mapX = 0.47f, mapY = 0.24f,
            connections = listOf("foundry_nine", "amber_cross", "ash_basin", "rust_hollow"),
            hasStation = true, stationName = "Cinder Freeport Outpost",
            beltCount = 4, moons = listOf(
                MoonDef("cinder_m1", "Cinder II - Moon 1", MoonOreType.BITUMENITE, 1.0f),
                MoonDef("cinder_m2", "Cinder IV - Moon 3", MoonOreType.BITUMENITE, 1.2f)
            ),
            nebulaR = 0.44f, nebulaG = 0.20f, nebulaB = 0.14f,
            marketPriceMultiplier = 1.08,
            citadelTier = 2, sunAngleRad = 4.45f
        ),
        StarSystemDef(
            id = "rust_hollow", name = "Rust Hollow", region = "Cinder Reach",
            security = 0.2, mapX = 0.49f, mapY = 0.48f,
            connections = listOf("amber_cross", "cinder_entry", "pyre_rift", "slag_spire"),
            hasStation = true, stationName = "Rust Hollow Sanctuary",
            beltCount = 4, moons = listOf(
                MoonDef("rust_m1", "Rust III - Moon 2", MoonOreType.BITUMENITE, 1.25f),
                MoonDef("rust_m2", "Rust V - Moon 1", MoonOreType.QUARTZITE, 1.05f)
            ),
            nebulaR = 0.46f, nebulaG = 0.18f, nebulaB = 0.18f,
            marketPriceMultiplier = 1.10,
            citadelTier = 1, sunAngleRad = 5.05f
        ),
        StarSystemDef(
            id = "pyre_rift", name = "Pyre Rift", region = "Cinder Reach",
            security = 0.1, mapX = 0.46f, mapY = 0.74f,
            connections = listOf("bastion_watch", "rust_hollow", "scarlet_vein"),
            hasStation = true, stationName = "Pyre Rift Freeport Outpost",
            beltCount = 5, moons = listOf(
                MoonDef("pyre_m1", "Pyre I - Moon 4", MoonOreType.QUARTZITE, 1.15f)
            ),
            nebulaR = 0.50f, nebulaG = 0.16f, nebulaB = 0.22f,
            marketPriceMultiplier = 1.10,
            citadelTier = 1, sunAngleRad = 5.60f
        ),
        StarSystemDef(
            id = "ash_basin", name = "Ash Basin", region = "Cinder Reach",
            security = 0.0, mapX = 0.58f, mapY = 0.18f,
            connections = listOf("cinder_entry", "slag_spire", "obsidian_gate"),
            hasStation = true, stationName = "Ash Basin Sanctuary",
            beltCount = 5, moons = listOf(
                MoonDef("ash_m1", "Ash II - Moon 1", MoonOreType.QUARTZITE, 1.3f),
                MoonDef("ash_m2", "Ash VI - Moon 2", MoonOreType.BITUMENITE, 1.4f)
            ),
            nebulaR = 0.42f, nebulaG = 0.15f, nebulaB = 0.24f,
            marketPriceMultiplier = 1.12,
            citadelTier = 1, sunAngleRad = 0.35f
        ),
        StarSystemDef(
            id = "slag_spire", name = "Slag Spire", region = "Cinder Reach",
            security = -0.1, mapX = 0.60f, mapY = 0.46f,
            connections = listOf("rust_hollow", "ash_basin", "scarlet_vein", "vanguard_zero"),
            hasStation = true, stationName = "Slag Spire Bulwark",
            beltCount = 5, moons = listOf(
                MoonDef("slag_m1", "Slag IV - Moon 1", MoonOreType.QUARTZITE, 1.4f)
            ),
            nebulaR = 0.48f, nebulaG = 0.14f, nebulaB = 0.20f,
            marketPriceMultiplier = 1.14,
            citadelTier = 2, sunAngleRad = 0.90f
        ),
        StarSystemDef(
            id = "scarlet_vein", name = "Scarlet Vein", region = "Cinder Reach",
            security = -0.2, mapX = 0.57f, mapY = 0.76f,
            connections = listOf("pyre_rift", "slag_spire", "iron_shroud"),
            hasStation = true, stationName = "Scarlet Vein Frontier Outpost",
            beltCount = 5, moons = listOf(
                MoonDef("scarlet_m1", "Scarlet V - Moon 3", MoonOreType.QUARTZITE, 1.35f)
            ),
            nebulaR = 0.52f, nebulaG = 0.12f, nebulaB = 0.24f,
            marketPriceMultiplier = 1.14,
            citadelTier = 1, sunAngleRad = 1.45f
        ),

        // === REGION 3: OBSIDIAN EXPANSE (VOID-SEC -0.3 to -0.6) ===
        StarSystemDef(
            id = "obsidian_gate", name = "Obsidian Gate", region = "Obsidian Expanse",
            security = -0.3, mapX = 0.70f, mapY = 0.20f,
            connections = listOf("ash_basin", "vanguard_zero", "dusk_reach"),
            hasStation = true, stationName = "Obsidian Gate Bulwark",
            beltCount = 5, moons = listOf(
                MoonDef("obs_m1", "Obsidian II - Moon 1", MoonOreType.SYLVINITE, 1.15f),
                MoonDef("obs_m2", "Obsidian V - Moon 2", MoonOreType.SYLVINITE, 1.30f)
            ),
            nebulaR = 0.28f, nebulaG = 0.14f, nebulaB = 0.42f,
            marketPriceMultiplier = 1.18,
            citadelTier = 2, sunAngleRad = 2.05f
        ),
        StarSystemDef(
            id = "vanguard_zero", name = "Vanguard Zero", region = "Obsidian Expanse",
            security = -0.4, mapX = 0.72f, mapY = 0.46f,
            connections = listOf("slag_spire", "obsidian_gate", "iron_shroud", "nyx_hollow", "dusk_reach"),
            hasStation = true, stationName = "Vanguard Void Starforge",
            beltCount = 6, moons = listOf(
                MoonDef("van_m1", "Vanguard III - Moon 1", MoonOreType.SYLVINITE, 1.35f),
                MoonDef("van_m2", "Vanguard VII - Moon 4", MoonOreType.ZEOLITE, 1.10f)
            ),
            nebulaR = 0.26f, nebulaG = 0.12f, nebulaB = 0.46f,
            marketPriceMultiplier = 1.20,
            citadelTier = 3, sunAngleRad = 2.60f
        ),
        StarSystemDef(
            id = "iron_shroud", name = "Iron Shroud", region = "Obsidian Expanse",
            security = -0.4, mapX = 0.69f, mapY = 0.75f,
            connections = listOf("scarlet_vein", "vanguard_zero", "eclipse_basin"),
            hasStation = true, stationName = "Iron Shroud Sanctuary",
            beltCount = 6, moons = listOf(
                MoonDef("iron_m1", "Shroud IV - Moon 2", MoonOreType.ZEOLITE, 1.25f)
            ),
            nebulaR = 0.22f, nebulaG = 0.14f, nebulaB = 0.44f,
            marketPriceMultiplier = 1.20,
            citadelTier = 1, sunAngleRad = 3.15f
        ),
        StarSystemDef(
            id = "dusk_reach", name = "Dusk Reach", region = "Obsidian Expanse",
            security = -0.5, mapX = 0.81f, mapY = 0.24f,
            connections = listOf("obsidian_gate", "vanguard_zero", "nyx_hollow", "kronos_deep"),
            hasStation = true, stationName = "Dusk Reach Outpost",
            beltCount = 6, moons = listOf(
                MoonDef("dusk_m1", "Dusk II - Moon 3", MoonOreType.ZEOLITE, 1.35f),
                MoonDef("dusk_m2", "Dusk VI - Moon 1", MoonOreType.VANADITE, 1.05f)
            ),
            nebulaR = 0.34f, nebulaG = 0.14f, nebulaB = 0.40f,
            marketPriceMultiplier = 1.22,
            citadelTier = 1, sunAngleRad = 3.70f
        ),
        StarSystemDef(
            id = "nyx_hollow", name = "Umbra Hollow", region = "Obsidian Expanse",
            security = -0.5, mapX = 0.82f, mapY = 0.50f,
            connections = listOf("vanguard_zero", "dusk_reach", "eclipse_basin", "void_citadel"),
            hasStation = true, stationName = "Umbra Syndicate Bastion",
            beltCount = 6, moons = listOf(
                MoonDef("nyx_m1", "Umbra V - Moon 1", MoonOreType.VANADITE, 1.20f)
            ),
            nebulaR = 0.30f, nebulaG = 0.10f, nebulaB = 0.48f,
            marketPriceMultiplier = 1.24,
            citadelTier = 2, sunAngleRad = 4.25f
        ),
        StarSystemDef(
            id = "eclipse_basin", name = "Eclipse Basin", region = "Obsidian Expanse",
            security = -0.6, mapX = 0.79f, mapY = 0.78f,
            connections = listOf("iron_shroud", "nyx_hollow", "sovereign_end"),
            hasStation = true, stationName = "Eclipse Basin Freeport",
            beltCount = 6, moons = listOf(
                MoonDef("ecl_m1", "Eclipse III - Moon 2", MoonOreType.VANADITE, 1.25f)
            ),
            nebulaR = 0.24f, nebulaG = 0.12f, nebulaB = 0.50f,
            marketPriceMultiplier = 1.24,
            citadelTier = 1, sunAngleRad = 4.80f
        ),

        // === REGION 4: ABYSSAL CROWN (DEEP VOID -0.6 to -1.0) ===
        StarSystemDef(
            id = "kronos_deep", name = "Acheron Deep", region = "Abyssal Crown",
            security = -0.7, mapX = 0.91f, mapY = 0.22f,
            connections = listOf("dusk_reach", "void_citadel", "apex_throne"),
            hasStation = true, stationName = "Acheron Deep Sanctuary",
            beltCount = 6, moons = listOf(
                MoonDef("kro_m1", "Acheron IV - Moon 1", MoonOreType.VANADITE, 1.45f),
                MoonDef("kro_m2", "Acheron VIII - Moon 3", MoonOreType.MONAZITE, 1.05f)
            ),
            nebulaR = 0.42f, nebulaG = 0.12f, nebulaB = 0.34f,
            marketPriceMultiplier = 1.28,
            citadelTier = 1, sunAngleRad = 5.35f
        ),
        StarSystemDef(
            id = "void_citadel", name = "Void Nexus", region = "Abyssal Crown",
            security = -0.8, mapX = 0.92f, mapY = 0.48f,
            connections = listOf("nyx_hollow", "kronos_deep", "sovereign_end", "apex_throne"),
            hasStation = true, stationName = "Void Nexus Starforge",
            beltCount = 7, moons = listOf(
                MoonDef("voi_m1", "Void II - Moon 2", MoonOreType.MONAZITE, 1.25f)
            ),
            nebulaR = 0.46f, nebulaG = 0.10f, nebulaB = 0.30f,
            marketPriceMultiplier = 1.30,
            citadelTier = 3, sunAngleRad = 5.90f
        ),
        StarSystemDef(
            id = "sovereign_end", name = "Sovereign's End", region = "Abyssal Crown",
            security = -0.9, mapX = 0.90f, mapY = 0.76f,
            connections = listOf("eclipse_basin", "void_citadel", "apex_throne"),
            hasStation = true, stationName = "Sovereign's End Bastion",
            beltCount = 7, moons = listOf(
                MoonDef("sov_m1", "Sovereign V - Moon 1", MoonOreType.MONAZITE, 1.45f)
            ),
            nebulaR = 0.50f, nebulaG = 0.14f, nebulaB = 0.22f,
            marketPriceMultiplier = 1.32,
            citadelTier = 1, sunAngleRad = 0.45f
        ),
        StarSystemDef(
            id = "apex_throne", name = "Apex Throne", region = "Abyssal Crown",
            security = -1.0, mapX = 0.96f, mapY = 0.36f,
            connections = listOf("kronos_deep", "void_citadel", "sovereign_end"),
            hasStation = true, stationName = "Apex Throne Abyssal Sanctuary",
            beltCount = 8, moons = listOf(
                MoonDef("apx_m1", "Apex Prime - Moon 1", MoonOreType.MONAZITE, 1.75f),
                MoonDef("apx_m2", "Apex Prime - Moon 2", MoonOreType.MONAZITE, 1.60f)
            ),
            nebulaR = 0.56f, nebulaG = 0.18f, nebulaB = 0.16f,
            marketPriceMultiplier = 1.35,
            citadelTier = 2, sunAngleRad = 1.25f
        )
    )

    val systemById: Map<String, StarSystemDef> = systems.associateBy { it.id }

    fun getJumpDistance(startId: String, targetId: String): Int {
        if (startId.isBlank() || targetId.isBlank() || startId == targetId) return 0
        val route = findRoute(startId, targetId)
        return if (route.isNotEmpty()) route.size else 1
    }

    fun findRoute(startId: String, targetId: String): List<String> {
        if (startId == targetId) return emptyList()
        val visited = mutableSetOf(startId)
        val queue = ArrayDeque<List<String>>()
        queue.add(listOf(startId))

        while (queue.isNotEmpty()) {
            val path = queue.removeFirst()
            val last = path.last()
            val sys = systemById[last] ?: continue
            for (next in sys.connections) {
                if (next == targetId) {
                    return path.drop(1) + next
                }
                if (visited.add(next)) {
                    queue.add(path + next)
                }
            }
        }
        return emptyList()
    }
}
