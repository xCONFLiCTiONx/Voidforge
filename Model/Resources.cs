using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum MineralType
{
    Tritanium,
    Pyerite,
    Mexallon,
    Isogen,
    Nocxium,
    Zydrine,
    Megacyte,
    Morphite
}

public sealed record MineralInfo(MineralType Type, string DisplayName, long BasePrice, uint ColorHex);

public enum OreType
{
    Feldspar,
    Scordite,
    Pyroxeres,
    Plagioclase,
    Kernite,
    Jaspet,
    Hemorphite,
    Hedbergite,
    Spodumain,
    Bistot,
    Arkonor,
    Mercoxit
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
    Bitumens,
    Coesite,
    Sylvite,
    Zeolites,
    Vanadinite,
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
    CovertChip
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
    Mining,
    StripMining,
    Reprocessing,
    OreCompression,
    MoonHarvesting,
    Gunnery,
    DroneOps,
    ShieldOps,
    ArmorOps,
    Capacitor,
    Exploration,
    Sovereignty,
    Manufacturing,
    NeuralMultitasking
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
    uint AccentHex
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
        new(MineralType.Tritanium, "Tritanium", 4L, 0xFFD4D4D8),
        new(MineralType.Pyerite,   "Pyerite",   12L, 0xFFF59E0B),
        new(MineralType.Mexallon,  "Mexallon",  42L, 0xFF38BDF8),
        new(MineralType.Isogen,    "Isogen",    115L, 0xFF22C55E),
        new(MineralType.Nocxium,   "Nocxium",   380L, 0xFFA855F7),
        new(MineralType.Zydrine,   "Zydrine",   1_150L, 0xFF14B8A6),
        new(MineralType.Megacyte,  "Megacyte",  2_600L, 0xFFF43F5E),
        new(MineralType.Morphite,  "Morphite",  9_800L, 0xFFF38020),
    };

    public static readonly IReadOnlyDictionary<MineralType, MineralInfo> MineralByType =
        Minerals.ToDictionary(m => m.Type);

    public static MineralInfo Mineral(MineralType t) => MineralByType[t];

    public static readonly IReadOnlyList<OreInfo> Ores = new List<OreInfo>
    {
        new(OreType.Feldspar, "Feldspar", 1, 0.1, 14L, 0.5, 1.0, 0.85f, 0.62f, 0.32f, 0xFFD99E52,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 415 }),
        new(OreType.Scordite, "Scordite", 1, 0.15, 24L, 0.4, 1.0, 0.72f, 0.48f, 0.30f, 0xFFB87A4D,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 346, [MineralType.Pyerite] = 173 }),
        new(OreType.Pyroxeres, "Pyroxeres", 2, 0.3, 52L, 0.3, 0.9, 0.82f, 0.28f, 0.24f, 0xFFD1473D,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 351, [MineralType.Pyerite] = 25, [MineralType.Mexallon] = 50, [MineralType.Nocxium] = 5 }),
        new(OreType.Plagioclase, "Plagioclase", 2, 0.35, 64L, 0.3, 0.8, 0.92f, 0.78f, 0.28f, 0xFFEBC747,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 107, [MineralType.Pyerite] = 213, [MineralType.Mexallon] = 107 }),
        new(OreType.Kernite, "Kernite", 3, 1.2, 230L, 0.0, 0.5, 0.24f, 0.78f, 0.48f, 0xFF3DC77A,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 134, [MineralType.Mexallon] = 267, [MineralType.Isogen] = 134 }),
        new(OreType.Jaspet, "Jaspet", 3, 2.0, 460L, -0.2, 0.4, 0.22f, 0.76f, 0.88f, 0xFF38C2E0,
            new Dictionary<MineralType, int> { [MineralType.Mexallon] = 350, [MineralType.Nocxium] = 75, [MineralType.Zydrine] = 8 }),
        new(OreType.Hemorphite, "Hemorphite", 4, 3.0, 790L, -0.4, 0.3, 0.86f, 0.30f, 0.68f, 0xFFDB4DAD,
            new Dictionary<MineralType, int> { [MineralType.Isogen] = 240, [MineralType.Nocxium] = 120, [MineralType.Zydrine] = 15 }),
        new(OreType.Hedbergite, "Hedbergite", 4, 3.0, 920L, -0.5, 0.2, 0.48f, 0.44f, 0.92f, 0xFF7A70EB,
            new Dictionary<MineralType, int> { [MineralType.Pyerite] = 350, [MineralType.Isogen] = 200, [MineralType.Nocxium] = 140, [MineralType.Zydrine] = 22 }),
        new(OreType.Spodumain, "Spodumain", 5, 16.0, 3_600L, -1.0, 0.0, 0.68f, 0.36f, 0.94f, 0xFFAD5CF0,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 48_000, [MineralType.Pyerite] = 10_000, [MineralType.Mexallon] = 1_800, [MineralType.Isogen] = 420 }),
        new(OreType.Bistot, "Bistot", 5, 16.0, 5_400L, -1.0, -0.1, 0.16f, 0.84f, 0.72f, 0xFF29D6B8,
            new Dictionary<MineralType, int> { [MineralType.Pyerite] = 12_000, [MineralType.Zydrine] = 450, [MineralType.Megacyte] = 110 }),
        new(OreType.Arkonor, "Arkonor", 6, 16.0, 7_800L, -1.0, -0.3, 0.94f, 0.22f, 0.36f, 0xFFF0385C,
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 22_000, [MineralType.Mexallon] = 2_500, [MineralType.Megacyte] = 320 }),
        new(OreType.Mercoxit, "Mercoxit", 7, 40.0, 26_000L, -1.0, -0.6, 0.98f, 0.48f, 0.12f, 0xFFFA7A1F,
            new Dictionary<MineralType, int> { [MineralType.Morphite] = 280 }),
    };

    public static readonly IReadOnlyDictionary<OreType, OreInfo> OreByType =
        Ores.ToDictionary(o => o.Type);

    public static OreInfo Ore(OreType t) => OreByType[t];

    public static readonly IReadOnlyList<MoonOreInfo> MoonOres = new List<MoonOreInfo>
    {
        new(MoonOreType.Bitumens,   "Bitumens",   420L,    1.0, 0.1,  0.4,  0xFFA1A1AA),
        new(MoonOreType.Coesite,    "Coesite",    760L,    1.0, 0.0,  0.3,  0xFF60A5FA),
        new(MoonOreType.Sylvite,    "Sylvite",    1_450L,  1.2, -0.3, 0.0,  0xFF34D399),
        new(MoonOreType.Zeolites,   "Zeolites",   2_800L,  1.4, -0.6, -0.2, 0xFFC084FC),
        new(MoonOreType.Vanadinite, "Vanadinite", 5_600L,  1.8, -0.8, -0.4, 0xFFFB7185),
        new(MoonOreType.Monazite,   "Monazite",   12_500L, 2.0, -1.0, -0.7, 0xFFFAAD3F),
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
    };

    public static readonly IReadOnlyDictionary<LootItemType, LootItemInfo> LootByType =
        LootItems.ToDictionary(l => l.Type);

    public static LootItemInfo Loot(LootItemType t) => LootByType[t];

    public static readonly IReadOnlyList<SkillInfo> Skills = new List<SkillInfo>
    {
        new(SkillType.Mining,             "Mining",                "Industry",    "Increases mining laser yield by +10% per level.", 45L, "+10% Mining Yield"),
        new(SkillType.StripMining,        "Strip Mining",          "Industry",    "Increases barge/exhumer strip miner yield by +12% per level.", 120L, "+12% Strip Yield"),
        new(SkillType.Reprocessing,       "Reprocessing",          "Industry",    "Improves station ore refining efficiency by +4% per level.", 60L, "+4% Refine Efficiency"),
        new(SkillType.OreCompression,     "Ore Hold Ops",          "Industry",    "Expands ship ore hold capacity by +8% per level.", 75L, "+8% Ore Hold"),
        new(SkillType.MoonHarvesting,     "Moon Harvesting",       "Industry",    "Allows +1 active Moon Extractor & +12% moon yield per level.", 150L, "+1 Extractor, +12% Yield"),
        new(SkillType.Gunnery,            "Weapon Systems",        "Combat",      "Increases turret & missile damage by +8% per level.", 60L, "+8% Weapon DPS"),
        new(SkillType.DroneOps,           "Drone Command",         "Combat",      "Increases combat & mining drone efficiency by +10% per level.", 90L, "+10% Drone Output"),
        new(SkillType.ShieldOps,          "Shield Operations",     "Defense",     "Increases max shield HP & booster output by +8% per level.", 60L, "+8% Shield & Boost"),
        new(SkillType.ArmorOps,           "Armor Repair",          "Defense",     "Increases max armor HP & repairer output by +8% per level.", 60L, "+8% Armor & Rep"),
        new(SkillType.Capacitor,          "Capacitor Mgmt",        "Engineering", "Increases capacitor capacity & recharge by +8% per level.", 60L, "+8% Cap & Recharge"),
        new(SkillType.Exploration,        "Astrometrics",          "Exploration", "Improves system scan speed & stash loot value by +12% per level.", 75L, "+12% Scan & Loot"),
        new(SkillType.Sovereignty,        "Sovereignty Command",   "Conquest",    "Boosts Low-Sec & Null-Sec conquest speed & tax income by +15% per level.", 180L, "+15% Sov Speed & Tax"),
        new(SkillType.Manufacturing,      "Industrial Production", "Industry",    "Boosts crafted item sell value (+10%/lvl), speeds build time (-10%/lvl), and unlocks +1 crafting slot per level.", 90L, "+10% Profit, -10% Time, +1 Slot"),
        new(SkillType.NeuralMultitasking, "Neural Multitasking",   "Engineering", "Train multiple skills simultaneously: unlocks 1 concurrent skill slot per level (max 5 total).", 110L, "+1 Skill Slot (Max 5)"),
    };

    public static readonly IReadOnlyDictionary<SkillType, SkillInfo> SkillByType =
        Skills.ToDictionary(s => s.Type);

    public static SkillInfo Skill(SkillType t) => SkillByType[t];

    public static readonly IReadOnlyList<ManufacturingRecipe> Recipes = new List<ManufacturingRecipe>
    {
        new("thruster_conduit", "Ion Thruster Conduit", 1,
            "Precision plasma manifold forged from refined High-Sec minerals. Fast turnaround, ~2.1x raw value.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 600, [MineralType.Pyerite] = 120 },
            new Dictionary<MoonOreType, int>(), 120L, 8_200L, 0xFFD4D4D8),
        new("drone_core", "Autonomous Drone Core", 1,
            "Compact AI flight-control core used in combat and mining drones. Great early offline earner.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 1_500, [MineralType.Pyerite] = 450, [MineralType.Mexallon] = 90 },
            new Dictionary<MoonOreType, int>(), 240L, 33_000L, 0xFF38BDF8),
        new("nanite_plate", "Reinforced Nanite Plating", 2,
            "Self-sealing hull armor composite sought by Low-Sec fleet outfitters.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 2_400, [MineralType.Pyerite] = 800, [MineralType.Mexallon] = 260, [MineralType.Isogen] = 45 },
            new Dictionary<MoonOreType, int>(), 480L, 78_000L, 0xFF22C55E),
        new("moon_polymer", "Composite Moon Polymer", 2,
            "Refined Bitumens & Mexallon reaction alloy that doubles moon-harvest profits offline.",
            new Dictionary<MineralType, int> { [MineralType.Mexallon] = 120, [MineralType.Isogen] = 60 },
            new Dictionary<MoonOreType, int> { [MoonOreType.Bitumens] = 40 }, 600L, 64_000L, 0xFF60A5FA),
        new("cap_flux_coil", "Capacitor Flux Coil", 3,
            "High-density induction coil for Cruiser and Barge powergrids.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 3_200, [MineralType.Pyerite] = 1_100, [MineralType.Mexallon] = 450, [MineralType.Isogen] = 180, [MineralType.Nocxium] = 35 },
            new Dictionary<MoonOreType, int>(), 840L, 175_000L, 0xFFA855F7),
        new("warp_matrix", "Warp Stabilizer Matrix", 3,
            "Counter-interdiction field core built from Low-Sec ores. High margin for overnight runs.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 5_500, [MineralType.Pyerite] = 2_000, [MineralType.Mexallon] = 950, [MineralType.Isogen] = 420, [MineralType.Nocxium] = 140, [MineralType.Zydrine] = 18 },
            new Dictionary<MoonOreType, int>(), 1_320L, 465_000L, 0xFF14B8A6),
        new("hyper_reactor", "Hyper-Core Reactor", 4,
            "Capital-grade fusion assembly forged from Null-Sec Megacyte and Zydrine.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 8_000, [MineralType.Pyerite] = 3_200, [MineralType.Mexallon] = 1_800, [MineralType.Isogen] = 900, [MineralType.Nocxium] = 420, [MineralType.Zydrine] = 95, [MineralType.Megacyte] = 25 },
            new Dictionary<MoonOreType, int>(), 2_100L, 1_320_000L, 0xFFF43F5E),
        new("quantum_nexus", "Quantum Sovereignty Core", 5,
            "Pinnacle Deep-Null Morphite superstructure core. Massive offline industrial payout.",
            new Dictionary<MineralType, int> { [MineralType.Tritanium] = 12_000, [MineralType.Pyerite] = 5_000, [MineralType.Mexallon] = 3_000, [MineralType.Isogen] = 1_600, [MineralType.Nocxium] = 800, [MineralType.Zydrine] = 240, [MineralType.Megacyte] = 95, [MineralType.Morphite] = 18 },
            new Dictionary<MoonOreType, int>(), 3_000L, 3_250_000L, 0xFFF38020),
    };

    public static readonly IReadOnlyDictionary<string, ManufacturingRecipe> RecipeById =
        Recipes.ToDictionary(r => r.Id);
}
