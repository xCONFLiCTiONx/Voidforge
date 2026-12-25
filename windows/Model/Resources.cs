using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum MineralType
{
    Ferrite,
    Pyroclite,
    Corundum,
    Cryolite,
    Nebulite,
    Aetherium,
    Astralite,
    Xenonite
}

public sealed record MineralInfo(MineralType Type, string DisplayName, long BasePrice, uint ColorHex);

public enum OreType
{
    Veldite,
    Scoriam,
    Pyroxene,
    Plagioite,
    Kernifer,
    Jaspirite,
    Haematite,
    Hedbergine,
    Spodumite,
    Bistorite,
    Arkonite,
    Mercoxium,
    IceGlacier,
    IceClearicing,
    IceBlueGlaze,
    IceDarkGlaze
}

public sealed record OreInfo(
    OreType Type,
    string DisplayName,
    int Tier,
    double VolumeM3,
    long BasePrice,
    double MinSec,
    double MaxSec,
    float R,
    float G,
    float B,
    uint ColorHex,
    IReadOnlyDictionary<MineralType, int> RefineYieldPer100
);

public enum MoonOreType
{
    Bitumenite,
    Quartzite,
    Sylvinite,
    Zeolite,
    Vanadite,
    Monazite
}

public sealed record MoonOreInfo(
    MoonOreType Type,
    string DisplayName,
    long BasePrice,
    double VolumeM3,
    double MinSec,
    double MaxSec,
    uint ColorHex
);

public enum LootItemType
{
    SalvageAlloy,
    OpticalCircuit,
    AncientCore,
    FactionDatacore,
    CovertChip,
    XenoCore
}

public sealed record LootItemInfo(
    LootItemType Type,
    string DisplayName,
    long BasePrice,
    string Description,
    uint ColorHex
);

public enum SkillType
{
    NeuralMultitasking,
    Mining,
    OreCompression,
    Reprocessing,
    FrigatePiloting,
    ShieldOps,
    ArmorOps,
    Capacitor,
    Gunnery,
    DroneOps,
    Exploration,
    IndustrialPiloting,
    StripMining,
    Manufacturing,
    CruiserPiloting,
    MoonHarvesting,
    BattleshipPiloting,
    Sovereignty,
    CapitalPiloting
}

public sealed record SkillInfo(
    SkillType Type,
    string DisplayName,
    string Category,
    string Description,
    long BaseTrainSeconds,
    string BonusPerLevel
);

public sealed record ManufacturingRecipe(
    string Id,
    string Name,
    int Tier,
    string Description,
    IReadOnlyDictionary<MineralType, int> MineralCosts,
    IReadOnlyDictionary<MoonOreType, int> MoonOreCosts,
    long BaseDurationSeconds,
    long BaseSellPrice,
    uint AccentHex,
    string? OutputModuleId = null
)
{
    public long RawMaterialValue()
    {
        long minVal = MineralCosts.Sum(kv => ResourceCatalog.Mineral(kv.Key).BasePrice * kv.Value);
        long moonVal = MoonOreCosts.Sum(kv => ResourceCatalog.MoonOre(kv.Key).BasePrice * kv.Value);
        return minVal + moonVal;
    }
}

public static class ResourceCatalog
{
    public static readonly IReadOnlyList<MineralInfo> Minerals = new List<MineralInfo>
    {
        new(MineralType.Ferrite,   "Ferrite",   4L, 0xFFD4D4D8),
        new(MineralType.Pyroclite,  "Pyroclite",  12L, 0xFFF59E0B),
        new(MineralType.Corundum,  "Corundum",  42L, 0xFF38BDF8),
        new(MineralType.Cryolite,  "Cryolite",  115L, 0xFF22C55E),
        new(MineralType.Nebulite,  "Nebulite",  380L, 0xFFA855F7),
        new(MineralType.Aetherium, "Aetherium", 1_150L, 0xFF14B8A6),
        new(MineralType.Astralite, "Astralite", 2_600L, 0xFFF43F5E),
        new(MineralType.Xenonite,  "Xenonite",  9_800L, 0xFFF38020),
    };

    public static readonly IReadOnlyDictionary<MineralType, MineralInfo> MineralByType =
        Minerals.ToDictionary(m => m.Type);

    public static MineralInfo Mineral(MineralType t) => MineralByType[t];

    public static readonly IReadOnlyList<OreInfo> Ores = new List<OreInfo>
    {
        new(OreType.Veldite, "Ferrostone", 1, 0.1, 14L, 0.5, 1.0, 0.85f, 0.62f, 0.32f, 0xFFD99E52,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 415 }),
        new(OreType.Scoriam, "Cinderore", 1, 0.15, 24L, 0.4, 1.0, 0.72f, 0.48f, 0.30f, 0xFFB87A4D,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 346, [MineralType.Pyroclite] = 173 }),
        new(OreType.Pyroxene, "Pyroclast", 2, 0.3, 52L, 0.3, 0.9, 0.82f, 0.28f, 0.24f, 0xFFD1473D,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 351, [MineralType.Pyroclite] = 45, [MineralType.Corundum] = 60 }),
        new(OreType.Plagioite, "Aurite", 2, 0.35, 64L, 0.3, 0.8, 0.92f, 0.78f, 0.28f, 0xFFEBC747,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 107, [MineralType.Pyroclite] = 213, [MineralType.Corundum] = 107 }),
        new(OreType.Kernifer, "Veridite", 3, 1.2, 230L, 0.0, 0.4, 0.24f, 0.78f, 0.48f, 0xFF3DC77A,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 134, [MineralType.Corundum] = 267, [MineralType.Cryolite] = 134 }),
        new(OreType.Jaspirite, "Azurlite", 3, 2.0, 460L, -0.2, 0.4, 0.22f, 0.76f, 0.88f, 0xFF38C2E0,
            new Dictionary<MineralType, int> { [MineralType.Corundum] = 350, [MineralType.Cryolite] = 95, [MineralType.Nebulite] = 75 }),
        new(OreType.Haematite, "Crimsonite", 4, 3.0, 790L, -0.4, 0.3, 0.86f, 0.30f, 0.68f, 0xFFDB4DAD,
            new Dictionary<MineralType, int> { [MineralType.Cryolite] = 240, [MineralType.Nebulite] = 135 }),
        new(OreType.Hedbergine, "Indigolite", 4, 3.0, 920L, -0.5, 0.2, 0.48f, 0.44f, 0.92f, 0xFF7A70EB,
            new Dictionary<MineralType, int> { [MineralType.Pyroclite] = 350, [MineralType.Cryolite] = 210, [MineralType.Nebulite] = 165 }),
        new(OreType.Spodumite, "Voidstone", 5, 16.0, 3_600L, -1.0, 0.0, 0.68f, 0.36f, 0.94f, 0xFFAD5CF0,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 48_000, [MineralType.Pyroclite] = 10_000, [MineralType.Corundum] = 1_800, [MineralType.Cryolite] = 420 }),
        new(OreType.Bistorite, "Thalassite", 5, 16.0, 5_400L, -1.0, -0.1, 0.16f, 0.84f, 0.72f, 0xFF29D6B8,
            new Dictionary<MineralType, int> { [MineralType.Pyroclite] = 12_000, [MineralType.Aetherium] = 450, [MineralType.Astralite] = 110 }),
        new(OreType.Arkonite, "Solarite", 6, 16.0, 7_800L, -1.0, -0.3, 0.94f, 0.22f, 0.36f, 0xFFF0385C,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 22_000, [MineralType.Corundum] = 2_500, [MineralType.Astralite] = 320 }),
        new(OreType.Mercoxium, "Abyssalite", 7, 40.0, 26_000L, -1.0, -0.6, 0.98f, 0.48f, 0.12f, 0xFFFA7A1F,
            new Dictionary<MineralType, int> { [MineralType.Xenonite] = 280 }),
        new(OreType.IceGlacier, "Glacial Ice Chunk", 1, 10.0, 1_400L, 0.0, 1.0, 0.30f, 0.85f, 1.00f, 0xFF4DE0FF,
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 420, [MineralType.Pyroclite] = 140, [MineralType.Corundum] = 55 }),
        new(OreType.IceClearicing, "Clearicing Monolith", 2, 10.0, 4_800L, -0.3, 0.8, 0.20f, 0.95f, 0.95f, 0xFF33F2F2,
            new Dictionary<MineralType, int> { [MineralType.Cryolite] = 180, [MineralType.Corundum] = 120 }),
        new(OreType.IceBlueGlaze, "Blue Glaze Monolith", 3, 10.0, 8_500L, -0.6, 0.4, 0.15f, 0.65f, 1.00f, 0xFF26A6FF,
            new Dictionary<MineralType, int> { [MineralType.Cryolite] = 320, [MineralType.Nebulite] = 45 }),
        new(OreType.IceDarkGlaze, "Dark Glaze Monolith", 4, 10.0, 16_500L, -1.0, 0.0, 0.10f, 0.98f, 0.70f, 0xFF1AFFA6,
            new Dictionary<MineralType, int> { [MineralType.Cryolite] = 650, [MineralType.Aetherium] = 25 }),
    };

    public static readonly IReadOnlyDictionary<OreType, OreInfo> OreByType =
        Ores.ToDictionary(o => o.Type);

    public static OreInfo Ore(OreType t) => OreByType[t];

    public static readonly IReadOnlyList<MoonOreInfo> MoonOres = new List<MoonOreInfo>
    {
        new(MoonOreType.Bitumenite, "Lunar Shale",      650L,    1.0, 0.1,  0.4,  0xFFA1A1AA),
        new(MoonOreType.Quartzite,  "Selenite Crystal", 1_250L,  1.0, 0.0,  0.3,  0xFF60A5FA),
        new(MoonOreType.Sylvinite,  "Helium-3 Ice",     3_200L,  1.2, -0.3, 0.0,  0xFF34D399),
        new(MoonOreType.Zeolite,    "Regolith Core",    7_500L,  1.4, -0.6, -0.2, 0xFFC084FC),
        new(MoonOreType.Vanadite,   "Tidal Alloy",      16_500L, 1.8, -0.8, -0.4, 0xFFFB7185),
        new(MoonOreType.Monazite,   "Eclipse Crystal",  42_000L, 2.0, -1.0, -0.7, 0xFFFAAD3F),
    };

    public static readonly IReadOnlyDictionary<MoonOreType, MoonOreInfo> MoonOreByType =
        MoonOres.ToDictionary(m => m.Type);

    public static MoonOreInfo MoonOre(MoonOreType t) => MoonOreByType[t];

    public static readonly IReadOnlyList<LootItemInfo> LootItems = new List<LootItemInfo>
    {
        new(LootItemType.SalvageAlloy,    "Salvaged Alloy",     2_400L,   "Recovered hull plating from pirate wrecks.", 0xFFA1A1AA),
        new(LootItemType.OpticalCircuit,  "Optical Circuit",    8_500L,   "Precision targeting optics found in data caches.", 0xFF38BDF8),
        new(LootItemType.AncientCore,     "Ancient Relic Core", 32_000L,  "Pre-collapse crystalline core from relic vaults.", 0xFFC084FC),
        new(LootItemType.FactionDatacore, "Faction Datacore",   78_000L,  "Encrypted military schematics used in advanced manufacturing.", 0xFFF38020),
        new(LootItemType.CovertChip,      "Covert Nexus Chip",  195_000L, "Ultra-rare deep-null cryptographic chip.", 0xFFFAAD3F),
        new(LootItemType.XenoCore,        "Xenorift Bio-Core",  540_000L, "Volatile crystalline nucleus harvested inside Alien Space.", 0xFF34D399),
    };

    public static readonly IReadOnlyDictionary<LootItemType, LootItemInfo> LootByType =
        LootItems.ToDictionary(l => l.Type);

    public static LootItemInfo Loot(LootItemType t) => LootByType[t];

    public static readonly IReadOnlyList<SkillInfo> Skills = new List<SkillInfo>
    {
        // Ordered progressively from earliest starter skills at the top to late-game capital skills at the bottom
        new(SkillType.Mining,             "Ore Extraction",        "Industry",    "Increases ore cutter yield by +10% per level.", 45L, "+10% Cutter Yield"),
        new(SkillType.OreCompression,     "Ore Hold Ops",          "Industry",    "Expands ship ore hold capacity by +8% per level.", 75L, "+8% Ore Hold"),
        new(SkillType.Reprocessing,       "Refining Efficiency",   "Industry",    "Improves station ore refining efficiency by +4% per level.", 60L, "+4% Refine Efficiency"),
        new(SkillType.FrigatePiloting,    "Frigate Command",     "Piloting",    "Required to pilot combat, mining, and exploration frigates.", 600L, "Unlocks Frigate-class hulls"),
        new(SkillType.Gunnery,            "Weapon Systems",        "Combat",      "Increases turret & missile damage by +8% per level.", 60L, "+8% Weapon DPS"),
        new(SkillType.ShieldOps,          "Shield Operations",     "Defense",     "Increases max shield HP & booster output by +8% per level.", 60L, "+8% Shield & Boost"),
        new(SkillType.ArmorOps,           "Armor Repair",          "Defense",     "Increases max armor HP & repairer output by +8% per level.", 60L, "+8% Armor & Rep"),
        new(SkillType.Capacitor,          "Capacitor Mgmt",        "Engineering", "Increases capacitor capacity & recharge by +8% per level.", 60L, "+8% Cap & Recharge"),
        new(SkillType.Exploration,        "System Scanning",       "Exploration", "Improves system scan speed & stash loot value by +12% per level.", 75L, "+12% Scan & Loot"),
        new(SkillType.NeuralMultitasking, "Neural Multitasking",   "Engineering", "Train multiple skills simultaneously: unlocks 1 concurrent skill slot per level (max 5 total).", 110L, "+1 Skill Slot (Max 5)"),
        new(SkillType.DroneOps,           "Drone Command",         "Combat",      "Increases combat & mining drone efficiency by +10% per level.", 90L, "+10% Drone Output"),
        new(SkillType.IndustrialPiloting, "Industrial Command",  "Piloting",    "Required to pilot mining barges, cryo-barges, and freighters.", 1200L, "Unlocks Industrial & Cryo hulls"),
        new(SkillType.StripMining,        "Heavy Bore Ops",        "Industry",    "Increases barge/excavator plasma bore yield by +12% per level.", 120L, "+12% Bore Yield"),
        new(SkillType.Manufacturing,      "Industrial Production", "Industry",    "Boosts crafted item sell value (+10%/lvl), speeds build time (-10%/lvl), and unlocks +1 crafting slot per level.", 90L, "+10% Profit, -10% Time, +1 Slot"),
        new(SkillType.MoonHarvesting,     "Moon Harvesting",       "Industry",    "Allows +1 active Moon Extractor (Lv.5: Unlimited) & +12% moon yield per level.", 150L, "+1 Extractor (Lv.5: All), +12% Yield"),
        new(SkillType.CruiserPiloting,    "Cruiser Command",     "Piloting",    "Required to pilot cruisers and battlecruisers.", 1800L, "Unlocks Cruiser-class hulls"),
        new(SkillType.BattleshipPiloting, "Battleship Command",  "Piloting",    "Required to pilot flagship battleships.", 4500L, "Unlocks Battleship-class hulls"),
        new(SkillType.Sovereignty,        "Sector Command",        "Conquest",    "Boosts Border-Sec & Void-Sec conquest speed & tax income by +15% per level.", 180L, "+15% Sector Speed & Tax"),
        new(SkillType.CapitalPiloting,    "Capital Command",     "Piloting",    "Required to command 100m Siege Dreadnoughts.", 12000L, "Unlocks Siege Dreadnoughts"),
    };

    public static long SkillTrainingDurationSec(SkillType skill, int currentLevel)
    {
        var info = Skill(skill);
        long lvl = Math.Max(1, currentLevel);
        return info.BaseTrainSeconds * lvl * lvl * 3L;
    }

    public static long SkillTrainingCost(SkillType skill, int targetLevel)
    {
        long baseCost = skill switch
        {
            SkillType.Mining or SkillType.OreCompression or SkillType.Reprocessing or
            SkillType.FrigatePiloting or SkillType.Gunnery or SkillType.ShieldOps or
            SkillType.ArmorOps or SkillType.Capacitor or SkillType.Exploration => 25_000L,
            SkillType.NeuralMultitasking or SkillType.DroneOps or SkillType.IndustrialPiloting or
            SkillType.StripMining or SkillType.Manufacturing or SkillType.MoonHarvesting => 120_000L,
            SkillType.CruiserPiloting or SkillType.BattleshipPiloting or SkillType.Sovereignty => 450_000L,
            SkillType.CapitalPiloting => 2_000_000L,
            _ => 50_000L
        };
        long mult = targetLevel switch
        {
            <= 1 => 1L,
            2 => 2L,
            3 => 5L,
            4 => 12L,
            _ => 28L
        };
        return baseCost * mult;
    }

    public static readonly IReadOnlyDictionary<SkillType, SkillInfo> SkillByType =
        Skills.ToDictionary(s => s.Type);

    public static SkillInfo Skill(SkillType t) => SkillByType[t];

    public static readonly IReadOnlyList<ManufacturingRecipe> Recipes = new List<ManufacturingRecipe>
    {
        new("thruster_conduit", "1MN Afterburner Blueprint", 1,
            "Builds a usable 1MN Afterburner module (+75% sub-warp speed) into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 600, [MineralType.Pyroclite] = 120 },
            new Dictionary<MoonOreType, int>(), 120L, 25_000L, 0xFFFA9F33, "ab_mk1"),
        new("drone_core", "Area Tractor Collector Blueprint", 1,
            "Builds a usable Area Tractor Collector (Auto-Loot) module into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 1_500, [MineralType.Pyroclite] = 450, [MineralType.Corundum] = 90 },
            new Dictionary<MoonOreType, int>(), 240L, 45_000L, 0xFF38BDF8, "auto_loot_mk1"),
        new("nanite_plate", "Ore Yield Amplifier I Blueprint", 2,
            "Builds a usable Ore Yield Amplifier I (+15% mining yield) into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 2_400, [MineralType.Pyroclite] = 800, [MineralType.Corundum] = 260, [MineralType.Cryolite] = 45 },
            new Dictionary<MoonOreType, int>(), 480L, 110_000L, 0xFF22C55E, "mlu_mk1"),
        new("moon_polymer", "Deep Core Cutter II Blueprint", 2,
            "Builds a usable Deep Core Cutter II mining laser into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Corundum] = 120, [MineralType.Cryolite] = 60 },
            new Dictionary<MoonOreType, int> { [MoonOreType.Bitumenite] = 40 }, 600L, 185_000L, 0xFF60A5FA, "miner_mk2"),
        new("cap_flux_coil", "5MN Surge Drive Blueprint", 3,
            "Builds a usable 5MN Surge Drive (+220% speed burst) into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 3_200, [MineralType.Pyroclite] = 1_100, [MineralType.Corundum] = 450, [MineralType.Cryolite] = 180, [MineralType.Nebulite] = 35 },
            new Dictionary<MoonOreType, int>(), 840L, 180_000L, 0xFFA855F7, "mwd_mk1"),
        new("warp_matrix", "Drive Stabilizer I Blueprint", 3,
            "Builds a usable Drive Stabilizer I (+2 Warp Stability) into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 5_500, [MineralType.Pyroclite] = 2_000, [MineralType.Corundum] = 950, [MineralType.Cryolite] = 420, [MineralType.Nebulite] = 140, [MineralType.Aetherium] = 18 },
            new Dictionary<MoonOreType, int>(), 1_320L, 140_000L, 0xFF14B8A6, "wcs_mk1"),
        new("hyper_reactor", "Large Shield Booster II Blueprint", 4,
            "Builds a usable Large Shield Booster II (+360 Shield HP/cycle) into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 8_000, [MineralType.Pyroclite] = 3_200, [MineralType.Corundum] = 1_800, [MineralType.Cryolite] = 900, [MineralType.Nebulite] = 420, [MineralType.Aetherium] = 95, [MineralType.Astralite] = 25 },
            new Dictionary<MoonOreType, int>(), 2_100L, 950_000L, 0xFFF43F5E, "shield_mk2"),
        new("quantum_nexus", "Plasma Bore I Blueprint", 5,
            "Builds a usable Plasma Bore I industrial strip miner into your Module Vault.",
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 12_000, [MineralType.Pyroclite] = 5_000, [MineralType.Corundum] = 3_000, [MineralType.Cryolite] = 1_600, [MineralType.Nebulite] = 800, [MineralType.Aetherium] = 240, [MineralType.Astralite] = 95, [MineralType.Xenonite] = 18 },
            new Dictionary<MoonOreType, int>(), 3_000L, 1_450_000L, 0xFFF38020, "strip_mk1"),
    };

    public static readonly IReadOnlyDictionary<string, ManufacturingRecipe> RecipeById =
        Recipes.ToDictionary(r => r.Id);
}
