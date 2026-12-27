using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum ShipClass
{
    Corvette,
    MiningFrigate,
    MiningBarge,
    Exhumer,
    Frigate,
    Destroyer,
    Cruiser,
    Battlecruiser,
    Battleship,
    Explorer,
    Hauler,
    Dreadnought
}

public enum ModuleSlotType { High, Mid, Low }

public enum BlackMarketTier { Knockoff, Normal, Blackmarket }

public enum DamageType
{
    EM,
    Thermal,
    Kinetic,
    Explosive
}

public enum ModuleCategory
{
    MiningLaser,
    StripMiner,
    IceHarvesting,
    Turret,
    Missile,
    Smartbomb,
    ShieldBooster,
    ArmorRepairer,
    Afterburner,
    Microwarpdrive,
    CapBattery,
    StashAnalyzer,
    MiningUpgrade,
    WeaponUpgrade,
    WarpStabilizer,
    BastionCore,
    SectorClaimLink,
    AutoLoot,
    RiftDrive,
    JumpPortalDrive,
    TargetPainter,
    SensorDisruptor,
    EcmJammer,
    EccmArray,
    ShieldSiphon
}

public sealed record ModuleDef(
    string Id,
    string Name,
    string ShortName,
    ModuleSlotType Slot,
    ModuleCategory Category,
    long Price,
    float CycleSeconds,
    float CapCost,
    float RangeKm,
    float PowerValue,
    bool RequiresBarge,
    string Description,
    bool RequiresDreadnought = false,
    DamageType DamageType = DamageType.Thermal,
    float ArmorPenetration = 0.15f,
    float TrackingSpeed = 1.0f
);

public sealed record ShipDef(
    string Id,
    string Name,
    ShipClass ShipClass,
    long Price,
    float MaxShield,
    float MaxArmor,
    float MaxHull,
    float MaxCap,
    float CapRechargeSec,
    float MaxSpeedMs,
    float WarpSpeedAu,
    double OreHoldM3,
    int MaxTargets,
    int HighSlots,
    int MidSlots,
    int LowSlots,
    int DroneBandwidth,
    float MiningBonusPct,
    float CombatBonusPct,
    float ScanBonusPct,
    int HullShapeId,
    IReadOnlyList<string> DefaultModules,
    IReadOnlyDictionary<MineralType, int> MineralBuildCost,
    string Description,
    float AlignTimeSec = 3.0f,
    int BaseWarpStability = 0,
    SkillType? RequiredPilotingSkillOverride = null
)
{
    public SkillType RequiredPilotingSkill => RequiredPilotingSkillOverride ?? ShipClass switch
    {
        ShipClass.MiningBarge or ShipClass.Exhumer or ShipClass.Hauler => SkillType.IndustrialPiloting,
        ShipClass.Cruiser or ShipClass.Battlecruiser => SkillType.CruiserPiloting,
        ShipClass.Battleship => SkillType.BattleshipPiloting,
        ShipClass.Dreadnought => SkillType.CapitalPiloting,
        _ => SkillType.FrigatePiloting
    };
    public string ClassLabel => ShipClass switch
    {
        ShipClass.Corvette      => "Scout",
        ShipClass.MiningFrigate => "Mining Frigate",
        ShipClass.MiningBarge   => "Harvest Barge",
        ShipClass.Exhumer       => "Deep Excavator",
        ShipClass.Frigate       => "Combat Frigate",
        ShipClass.Destroyer     => "Destroyer",
        ShipClass.Cruiser       => "Cruiser",
        ShipClass.Battlecruiser => "Battlecruiser",
        ShipClass.Battleship    => "Battleship",
        ShipClass.Explorer      => "Covert Explorer",
        ShipClass.Hauler        => "Industrial Freighter",
        ShipClass.Dreadnought   => "Capital Dreadnought",
        _                       => "Vessel"
    };

    public float BaseSignatureRadius => ShipClass switch
    {
        ShipClass.Corvette => 32f,
        ShipClass.Frigate or ShipClass.MiningFrigate or ShipClass.Explorer => 44f,
        ShipClass.Destroyer => 72f,
        ShipClass.Cruiser or ShipClass.MiningBarge => 135f,
        ShipClass.Battlecruiser or ShipClass.Exhumer => 220f,
        ShipClass.Battleship or ShipClass.Hauler => 380f,
        ShipClass.Dreadnought => 1400f,
        _ => 100f
    };

    public double RecommendedMinSecurity => ShipClass switch
    {
        ShipClass.Corvette or ShipClass.Frigate or ShipClass.MiningFrigate => 0.7,
        ShipClass.Destroyer or ShipClass.Explorer or ShipClass.MiningBarge or ShipClass.Hauler => 0.1,
        ShipClass.Cruiser or ShipClass.Battlecruiser or ShipClass.Exhumer => -0.4,
        ShipClass.Battleship or ShipClass.Dreadnought => -1.0,
        _ => 0.7
    };

    public string RecommendedZoneLabel => ShipClass switch
    {
        ShipClass.Corvette or ShipClass.Frigate or ShipClass.MiningFrigate => "Core-Sec (+0.7 to +1.0)",
        ShipClass.Destroyer or ShipClass.Explorer or ShipClass.MiningBarge or ShipClass.Hauler => "Border-Sec (+0.1 to +1.0)",
        ShipClass.Cruiser or ShipClass.Battlecruiser or ShipClass.Exhumer => "Early Void-Sec (-0.4 to +1.0)",
        ShipClass.Battleship or ShipClass.Dreadnought => "Deep Void-Sec (-1.0 to +1.0)",
        _ => "Core-Sec (+0.7 to +1.0)"
    };

    public double EquivalentMiningHoldM3 => ShipClass switch
    {
        ShipClass.Corvette => 1_200.0,
        ShipClass.Frigate or ShipClass.MiningFrigate or ShipClass.Explorer => 2_400.0,
        ShipClass.Destroyer => 5_500.0,
        ShipClass.Cruiser or ShipClass.MiningBarge => 24_000.0,
        ShipClass.Battlecruiser or ShipClass.Exhumer => 52_000.0,
        ShipClass.Battleship or ShipClass.Hauler => 120_000.0,
        ShipClass.Dreadnought => 220_000.0,
        _ => 2_400.0
    };

    public long MineralBuildValue() =>
        MineralBuildCost.Sum(kv => ResourceCatalog.Mineral(kv.Key).BasePrice * kv.Value);
}

public static class GameCatalog
{
    public static readonly IReadOnlyList<ModuleDef> Modules = new List<ModuleDef>
    {
        // Mining High Slots
        new("miner_mk1", "Ore Cutter I", "CUT1", ModuleSlotType.High, ModuleCategory.MiningLaser,
            8_500L, 14f, 14f, 12f, 16f, false,
            "Basic civilian ore cutter. Extracts 16 m3 per 14s cycle."),
        new("miner_mk2", "Deep Core Cutter II", "CUT2", ModuleSlotType.High, ModuleCategory.MiningLaser,
            185_000L, 14f, 22f, 16f, 36f, false,
            "High-efficiency ore cutter. Extracts 36 m3 per 14s cycle."),
        new("strip_mk1", "Plasma Bore I", "BOR1", ModuleSlotType.High, ModuleCategory.StripMiner,
            1_450_000L, 22f, 48f, 20f, 145f, true,
            "Industrial plasma bore for Barges & Excavators. 145 m3 per 22s cycle."),
        new("strip_mk2", "Sovereign Plasma Bore II", "BOR2", ModuleSlotType.High, ModuleCategory.StripMiner,
            14_500_000L, 20f, 62f, 26f, 310f, true,
            "Top-tier crystal-modulated plasma bore. 310 m3 per 20s cycle."),
        new("nova_smartbomb", "Nova Smartbomb", "NOVA", ModuleSlotType.High, ModuleCategory.Smartbomb,
            8_500_000L, 30f, 120f, 28f, 1_850f, false,
            "High-class AoE Nova Smartbomb (Cruiser+). Blasts ALL ships within 28 km for heavy Explosive damage. 30s cooldown.",
            false, DamageType.Explosive, 0.35f, 1.0f),

        // Ice Harvesting High Slots
        new("ice_harvester_mk1", "Cryo Harvesting Beam I", "CRYO1", ModuleSlotType.High, ModuleCategory.IceHarvesting,
            240_000L, 14f, 18f, 14f, 65f, false,
            "Specialized subzero cryo harvesting beam designed to extract floating Ice Monolith Chunks."),
        new("ice_strip_miner_mk1", "Glacial Strip Harvester I", "GSH1", ModuleSlotType.High, ModuleCategory.IceHarvesting,
            1_850_000L, 20f, 55f, 22f, 240f, true,
            "Heavy industrial glacial strip harvester for Cryo-Barges. 240 m3 ice per cycle."),

        // Combat High Slots
        new("laser_mk1", "Light Pulse Laser I", "PLS1", ModuleSlotType.High, ModuleCategory.Turret,
            12_000L, 3.2f, 10f, 18f, 28f, false,
            "Rapid-fire EM pulse laser turret. High tracking vs frigates; strong vs shields.",
            false, DamageType.EM, 0.12f, 1.35f),
        new("rail_mk2", "Medium Railgun II", "RAL2", ModuleSlotType.High, ModuleCategory.Turret,
            420_000L, 4.2f, 24f, 32f, 98f, false,
            "Long-range Kinetic railgun with 35% Armor Penetration and high volley damage.",
            false, DamageType.Kinetic, 0.35f, 0.78f),
        new("missile_mk2", "Heavy Assault Launcher", "MSL2", ModuleSlotType.High, ModuleCategory.Missile,
            1_850_000L, 5.0f, 16f, 36f, 185f, false,
            "Guided Explosive missiles with 25% Armor Penetration. Scales with target signature radius.",
            false, DamageType.Explosive, 0.25f, 0.90f),
        new("tachyon_mk3", "Siege Tachyon Beam", "TCH3", ModuleSlotType.High, ModuleCategory.Turret,
            18_000_000L, 6.0f, 65f, 48f, 460f, false,
            "Capital-grade EM beam cannon with 28% Armor Penetration for Void-Sec ratting & conquest.",
            false, DamageType.EM, 0.28f, 0.55f),

        // Mid Slots
        new("shield_mk1", "Small Shield Booster", "SHB1", ModuleSlotType.Mid, ModuleCategory.ShieldBooster,
            18_000L, 4.5f, 22f, 0f, 75f, false,
            "Restores 75 Shield HP per cycle."),
        new("shield_mk2", "Large Shield Booster II", "SHB2", ModuleSlotType.Mid, ModuleCategory.ShieldBooster,
            950_000L, 5.0f, 58f, 0f, 360f, false,
            "Heavy shield booster restoring 360 Shield HP per cycle."),
        new("auto_loot_mk1", "Area Tractor Collector", "LOOT", ModuleSlotType.Mid, ModuleCategory.AutoLoot,
            45_000L, 4.0f, 6f, 100f, 1f, false,
            "Automated wide-area tractor beam. Scans the grid every cycle and automatically loots all pirate wrecks in range."),
        new("ab_mk1", "1MN Afterburner", "AB1", ModuleSlotType.Mid, ModuleCategory.Afterburner,
            25_000L, 6.0f, 14f, 0f, 0.75f, false,
            "Boosts ship sub-warp thrust by +75% while active."),
        new("mwd_mk1", "5MN Surge Drive", "SRG", ModuleSlotType.Mid, ModuleCategory.Microwarpdrive,
            180_000L, 8.0f, 42f, 0f, 2.2f, false,
            "Massive +220% speed burst to escape Interdiction Bubbles and gatecamps."),
        new("cap_mk1", "Capacitor Battery I", "CAP1", ModuleSlotType.Mid, ModuleCategory.CapBattery,
            65_000L, 8.0f, 0f, 0f, 60f, false,
            "Injects +60 Capacitor energy per cycle."),
        new("analyzer_mk1", "Relic & Data Analyzer", "ANLZ", ModuleSlotType.Mid, ModuleCategory.StashAnalyzer,
            95_000L, 5.0f, 18f, 18f, 1.5f, false,
            "Boosts stash decryption speed and rare drop chance."),
        new("claim_link_mk1", "Sector Claim Link", "CLM", ModuleSlotType.Mid, ModuleCategory.SectorClaimLink,
            2_500_000L, 10.0f, 35f, 25f, 2.0f, false,
            "Doubles Border-Sec & Void-Sec sector capture speed on cleared beacons."),
        new("painter_mk1", "Target Painter I", "PNT1", ModuleSlotType.Mid, ModuleCategory.TargetPainter,
            165_000L, 6.0f, 18f, 38f, 0.45f, false,
            "EWAR: Blooms hostile signature radius by +45%, boosting turret tracking and missile damage."),
        new("disruptor_mk1", "Sensor Disruptor I", "DSR1", ModuleSlotType.Mid, ModuleCategory.SensorDisruptor,
            210_000L, 6.5f, 22f, 34f, 0.30f, false,
            "EWAR: Disrupts hostile targeting computers, reducing enemy weapon range and accuracy by 30%."),
        new("ecm_mk1", "ECM Jammer I", "ECM1", ModuleSlotType.Mid, ModuleCategory.EcmJammer,
            340_000L, 8.0f, 32f, 32f, 5.0f, false,
            "Blackmarket EWAR: Completely disables target ship for 5.0s — halts movement, silences weapons, and blocks warping."),
        new("shield_siphon_mk1", "Blackmarket Shield Siphon", "SIPH", ModuleSlotType.Mid, ModuleCategory.ShieldSiphon,
            2_400_000L, 1.0f, 18f, 34f, 160f, false,
            "Illicit Blackmarket Siphon: Channels a continuous stream of electricity that drains all of the target's shields over time and transfers them directly to yours."),
        new("eccm_mk1", "ECCM Countermeasure Array", "ECCM", ModuleSlotType.Mid, ModuleCategory.EccmArray,
            290_000L, 8.0f, 24f, 0f, 0.65f, false,
            "Countermeasure: Purges active EWAR debuffs on cycle and grants +65% resistance to enemy ECM, painting, and disruption."),

        // Low Slots
        new("armor_mk1", "Small Armor Repairer", "ARM1", ModuleSlotType.Low, ModuleCategory.ArmorRepairer,
            22_000L, 5.0f, 20f, 0f, 70f, false,
            "Repairs 70 Armor HP per cycle."),
        new("mlu_mk1", "Ore Yield Amplifier I", "YLD1", ModuleSlotType.Low, ModuleCategory.MiningUpgrade,
            110_000L, 0f, 0f, 0f, 0.15f, false,
            "Passive: +15% ore cutter & plasma bore yield."),
        new("mlu_mk2", "Ore Yield Amplifier II", "YLD2", ModuleSlotType.Low, ModuleCategory.MiningUpgrade,
            1_600_000L, 0f, 0f, 0f, 0.30f, false,
            "Passive: +30% ore cutter & plasma bore yield."),
        new("dmg_mk1", "Ballistic & Heat Sink", "DMG1", ModuleSlotType.Low, ModuleCategory.WeaponUpgrade,
            240_000L, 0f, 0f, 0f, 0.18f, false,
            "Passive: +18% turret & missile damage."),
        new("wcs_mk1", "Drive Stabilizer I", "STB1", ModuleSlotType.Low, ModuleCategory.WarpStabilizer,
            140_000L, 0f, 0f, 0f, 2f, false,
            "Passive: +2 Warp Drive Stability to break pirate warp scramblers."),
        new("wcs_mk2", "Covert Drive Stabilizer II", "STB2", ModuleSlotType.Low, ModuleCategory.WarpStabilizer,
            1_850_000L, 0f, 0f, 0f, 3f, false,
            "Passive: +3 Warp Drive Stability against heavy Void-Sec tacklers."),
        new("capital_siege_mk1", "Capital Siege Lance I", "CSL1", ModuleSlotType.High, ModuleCategory.Turret,
            48_000_000L, 4.5f, 180f, 55f, 2_850f, false,
            "Capital Thermal spinal lance with 55% Armor Penetration required to breach Dreadnought plating. Dreadnought only.",
            true, DamageType.Thermal, 0.55f, 0.35f),
        new("rift_drive_mk1", "Xenorift Dimensional Drive", "RIFT", ModuleSlotType.Mid, ModuleCategory.RiftDrive,
            18_000_000L, 0f, 0f, 0f, 1f, false,
            "Opens a portal into Alien Space for massive Xenocrystal and XenoCore rewards. Going AFK guarantees ship loss."),
        new("jump_portal_mk1", "Singularity Jump Portal", "PORTAL", ModuleSlotType.Mid, ModuleCategory.JumpPortalDrive,
            2_500_000L, 0f, 0f, 0f, 1f, false,
            "Freighter-only singularity drive. Activate outside a Starport to open a black hole directly to any system's Starport tether."),
        new("bastion_mk1", "Bastion Overdrive Core", "BAST", ModuleSlotType.Mid, ModuleCategory.BastionCore,
            2_800_000L, 10f, 25f, 0f, 0.65f, false,
            "Cruiser+ Siege Core: Completely stops ship (0 m/s, warp locked) and diverts engine power to +65% Weapon DPS, +85% Shield Boost & +2.5%/s shield regen."),
    };

    private static readonly string[] BlackMarketOrigins =
    {
        "Syndicate-Modded Store Spec",
        "Outer-Rim NPC Industry Mod",
        "Cartel Overclocked Prototype",
        "Rogue Foundry Modified Spec"
    };

    public static string GetBaseModuleId(string id)
    {
        if (string.IsNullOrEmpty(id)) return id;
        if (id.StartsWith("bm_ko_")) return id["bm_ko_".Length..];
        if (id.StartsWith("bm_mod_")) return id["bm_mod_".Length..];
        return id;
    }

    public static BlackMarketTier GetBlackMarketTier(string id)
    {
        if (string.IsNullOrEmpty(id)) return BlackMarketTier.Normal;
        if (id.StartsWith("bm_ko_")) return BlackMarketTier.Knockoff;
        if (id.StartsWith("bm_mod_")) return BlackMarketTier.Blackmarket;
        return BlackMarketTier.Normal;
    }

    public static string GetBlackMarketVariantId(string baseId, BlackMarketTier tier)
    {
        string clean = GetBaseModuleId(baseId);
        return tier switch
        {
            BlackMarketTier.Knockoff => "bm_ko_" + clean,
            BlackMarketTier.Blackmarket => "bm_mod_" + clean,
            _ => clean
        };
    }

    public static string GetBlackMarketOrigin(string baseId)
    {
        int h = 0;
        foreach (char c in baseId) h = (h * 31 + c) & 0x7FFFFFFF;
        return BlackMarketOrigins[h % BlackMarketOrigins.Length];
    }

    private static IReadOnlyDictionary<string, ModuleDef> BuildModuleCatalog()
    {
        var dict = new Dictionary<string, ModuleDef>();
        foreach (var m in Modules)
        {
            dict[m.Id] = m;

            // Tier 1: Cheap Knockoff (-20% output, +15% cap, +12% cycle, -10% range)
            string koId = "bm_ko_" + m.Id;
            dict[koId] = m with
            {
                Id = koId,
                Name = $"{m.Name} [Knockoff]",
                ShortName = $"{m.ShortName}-K",
                Price = Math.Max(500L, (long)(m.Price * 0.45)),
                CycleSeconds = m.CycleSeconds > 0f ? m.CycleSeconds * 1.12f : 0f,
                CapCost = m.CapCost > 0f ? m.CapCost * 1.15f : 0f,
                RangeKm = m.RangeKm > 0f ? m.RangeKm * 0.90f : 0f,
                PowerValue = m.PowerValue * 0.80f,
                Description = $"[Cheap Knockoff] Unlicensed replica (-20% output, +15% cap, slower cycle). {m.Description}"
            };

            // Tier 3: Blackmarket Modded (+30% output, -10% cap, -12% cycle, +15% range)
            string bmId = "bm_mod_" + m.Id;
            string origin = GetBlackMarketOrigin(m.Id);
            dict[bmId] = m with
            {
                Id = bmId,
                Name = $"{m.Name} [Blackmarket]",
                ShortName = $"{m.ShortName}*",
                Price = Math.Max(1_000L, (long)(m.Price * 1.35)),
                CycleSeconds = m.CycleSeconds > 0f ? m.CycleSeconds * 0.88f : 0f,
                CapCost = m.CapCost > 0f ? m.CapCost * 0.90f : 0f,
                RangeKm = m.RangeKm > 0f ? m.RangeKm * 1.15f : 0f,
                PowerValue = m.PowerValue * 1.30f,
                Description = $"[Blackmarket • {origin}] Illicitly modified (+30% output, -12% cycle, -10% cap). {m.Description}"
            };
        }
        return dict;
    }

    public static readonly IReadOnlyDictionary<string, ModuleDef> ModuleById = BuildModuleCatalog();

    public static readonly IReadOnlyList<ShipDef> Ships = new List<ShipDef>
    {
        new("barge_frostbite", "Frostbite Cryo-Barge", ShipClass.MiningBarge, 5_775_000L,
            1_450f, 1_200f, 1_100f, 350f, 30f, 220f, 3.8f, 8_500.0, 2, 3, 3, 3, 4, 0f, 50f, 0f, 13,
            new[] { "ice_harvester_mk1", "ice_harvester_mk1", "shield_mk1", "auto_loot_mk1", "ab_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 200_000, [MineralType.Pyroclite] = 42_500, [MineralType.Corundum] = 10_625, [MineralType.Cryolite] = 2_750 },
            "Gifted subzero Cryo-Barge fitted with dual Cryo Harvesting Beams and an 8,500 m3 insulated ice hold. Fast shortcut to earn your next ship.", 3.8f, 0, SkillType.IndustrialPiloting),

        new("corvette_drifter", "Drifter Mk I", ShipClass.Corvette, 0L,
            220f, 180f, 160f, 220f, 18f, 310f, 4.5f, 180.0, 2, 2, 1, 1, 2, 0f, 0f, 0f, 0,
            new[] { "miner_mk1", "laser_mk1", "shield_mk1", "armor_mk1" },
            new Dictionary<MineralType, int>(),
            "Basic station-gifted utility scout.", 2.2f, 0),

        new("miner_prospector", "Sifter", ShipClass.MiningFrigate, 481_250L,
            480f, 360f, 320f, 240f, 32f, 280f, 4.2f, 1_500.0, 3, 2, 3, 2, 2, 25f, 0f, 0f, 1,
            new[] { "miner_mk1", "miner_mk1", "shield_mk1", "auto_loot_mk1", "ab_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 17_500, [MineralType.Pyroclite] = 4_375, [MineralType.Corundum] = 1_063 },
            "Dedicated mining frigate with twin laser hardpoints and a 1,500 m3 ore bay.", 2.4f, 0),

        new("combat_viper", "Viper", ShipClass.Frigate, 618_750L,
            640f, 520f, 420f, 260f, 26f, 420f, 5.0f, 120.0, 4, 3, 2, 2, 2, 0f, 20f, 0f, 3,
            new[] { "laser_mk1", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 22_500, [MineralType.Pyroclite] = 5_625, [MineralType.Corundum] = 1_375 },
            "Agile combat frigate built for Core-Sec and Border-Sec pirate anomalies.", 2.0f, 0),

        new("explorer_specter", "Specter", ShipClass.Explorer, 2_268_750L,
            580f, 460f, 400f, 320f, 24f, 490f, 6.5f, 450.0, 4, 2, 3, 2, 2, 0f, 0f, 60f, 6,
            new[] { "laser_mk1", "miner_mk2", "analyzer_mk1", "auto_loot_mk1", "ab_mk1", "shield_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 56_250, [MineralType.Pyroclite] = 15_625, [MineralType.Corundum] = 5_625, [MineralType.Cryolite] = 1_188 },
            "Covert exploration frigate. Reveals 5 hidden multi-million Cr sites per system that stay on your HUD for any ship.", 1.8f, 2),

        new("miner_harvester", "Harvester Mk II", ShipClass.MiningFrigate, 3_300_000L,
            920f, 720f, 600f, 380f, 30f, 260f, 4.0f, 4_200.0, 4, 3, 3, 2, 2, 45f, 0f, 0f, 1,
            new[] { "miner_mk2", "miner_mk2", "miner_mk2", "shield_mk1", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 81_250, [MineralType.Pyroclite] = 22_500, [MineralType.Corundum] = 7_750, [MineralType.Cryolite] = 1_875 },
            "Upgraded tri-cutter mining frigate for extended Border-Sec belt runs.", 2.4f, 0),

        new("combat_talon", "Talon", ShipClass.Destroyer, 4_400_000L,
            1_350f, 1_100f, 950f, 460f, 28f, 340f, 4.5f, 220.0, 5, 4, 2, 3, 2, 0f, 35f, 0f, 3,
            new[] { "rail_mk2", "rail_mk2", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 110_000, [MineralType.Pyroclite] = 30_000, [MineralType.Corundum] = 10_250, [MineralType.Cryolite] = 2_500 },
            "Heavy gunship destroyer that shreds frigate and destroyer pirate fleets.", 2.8f, 0),

        new("hauler_mammoth", "Titan Freighter", ShipClass.Hauler, 8_937_500L,
            2_400f, 2_100f, 2_600f, 540f, 36f, 0f, 0f, 10_000_000.0, 2, 1, 3, 3, 0, 0f, 0f, 0f, 7,
            new[] { "jump_portal_mk1", "shield_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 262_500, [MineralType.Pyroclite] = 62_500, [MineralType.Corundum] = 16_875, [MineralType.Cryolite] = 5_000 },
            "Massive 36,000 m3 industrial ore & moon-chunk freighter.", 4.8f, 0),

        new("barge_excavator", "Excavator", ShipClass.MiningBarge, 25_437_500L,
            4_200f, 3_200f, 2_800f, 900f, 32f, 175f, 3.2f, 24_000.0, 4, 2, 3, 3, 4, 85f, 0f, 0f, 2,
            new[] { "strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 575_000, [MineralType.Pyroclite] = 140_000, [MineralType.Corundum] = 42_500, [MineralType.Cryolite] = 14_000, [MineralType.Nebulite] = 3_750 },
            "Armored Harvest Barge with dual Plasma Bores, 4 defense drones, and a 24,000 m3 hold.", 4.0f, 0, SkillType.IndustrialPiloting),

        new("combat_valkyrie", "Corsair", ShipClass.Cruiser, 33_000_000L,
            4_800f, 3_900f, 3_400f, 1_100f, 30f, 265f, 3.6f, 450.0, 5, 4, 3, 4, 3, 0f, 55f, 0f, 4,
            new[] { "missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "ab_mk1", "cap_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 725_000, [MineralType.Pyroclite] = 181_250, [MineralType.Corundum] = 53_750, [MineralType.Cryolite] = 18_750, [MineralType.Nebulite] = 5_000 },
            "Versatile combat cruiser capable of clearing Border-Sec & early Void-Sec anomalies.", 3.6f, 0),

        new("barge_vanguard", "Vanguard Harvester", ShipClass.MiningBarge, 93_500_000L,
            8_500f, 6_800f, 5_800f, 1_650f, 30f, 160f, 3.0f, 52_000.0, 5, 3, 4, 3, 5, 135f, 0f, 0f, 2,
            new[] { "strip_mk1", "strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 1_625_000, [MineralType.Pyroclite] = 437_500, [MineralType.Corundum] = 127_500, [MineralType.Cryolite] = 47_500, [MineralType.Nebulite] = 20_000, [MineralType.Aetherium] = 3_625 },
            "Heavy Border/Void-Sec harvest barge with triple Plasma Bores, 5 combat drones, and a 52,000 m3 hold.", 4.2f, 0),

        new("combat_bastion", "Bastion", ShipClass.Battlecruiser, 116_875_000L,
            11_500f, 9_400f, 8_200f, 2_200f, 32f, 215f, 3.1f, 650.0, 6, 5, 4, 4, 5, 0f, 85f, 0f, 4,
            new[] { "missile_mk2", "missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "cap_mk1", "claim_link_mk1", "ab_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 2_000_000, [MineralType.Pyroclite] = 525_000, [MineralType.Corundum] = 160_000, [MineralType.Cryolite] = 57_500, [MineralType.Nebulite] = 18_125, [MineralType.Aetherium] = 5_125 },
            "Frontline Void-Sec battlecruiser engineered for ratting and sector conquest.", 4.8f, 0),

        new("exhumer_sovereign", "Sovereign Bore", ShipClass.Exhumer, 522_500_000L,
            24_000f, 18_500f, 15_000f, 4_000f, 28f, 150f, 2.8f, 160_000.0, 6, 4, 4, 4, 6, 240f, 0f, 0f, 2,
            new[] { "strip_mk2", "strip_mk2", "strip_mk2", "strip_mk2", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2", "mlu_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 7_000_000, [MineralType.Pyroclite] = 2_000_000, [MineralType.Corundum] = 600_000, [MineralType.Cryolite] = 218_750, [MineralType.Nebulite] = 70_000, [MineralType.Aetherium] = 20_000, [MineralType.Astralite] = 7_125, [MineralType.Xenonite] = 1_025 },
            "Pinnacle Deep-Void mining fortress: Quad Plasma Bores, 6 heavy defense drones, and a massive 160,000 m3 ore bay.", 5.4f, 1),

        new("combat_leviathan", "Colossus", ShipClass.Battleship, 577_500_000L,
            34_000f, 28_000f, 24_000f, 5_400f, 32f, 165f, 2.6f, 1_500.0, 6, 6, 4, 5, 6, 0f, 165f, 0f, 5,
            new[] { "tachyon_mk3", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "claim_link_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 7_750_000, [MineralType.Pyroclite] = 2_250_000, [MineralType.Corundum] = 656_250, [MineralType.Cryolite] = 237_500, [MineralType.Nebulite] = 75_000, [MineralType.Aetherium] = 21_875, [MineralType.Astralite] = 8_375, [MineralType.Xenonite] = 1_150 },
            "Flagship battleship built for heavy Void-Sec fleets, gatecamps, and conquest. Cannot pierce Dreadnought capital armor solo.", 5.8f, 1),

        new("dread_sovereign", "Aegis Sovereign", ShipClass.Dreadnought, 2_543_750_000L,
            145_000f, 125_000f, 105_000f, 18_000f, 38f, 118f, 2.2f, 2_800.0, 7, 7, 5, 6, 8, 0f, 240f, 0f, 8,
            new[] { "capital_siege_mk1", "capital_siege_mk1", "capital_siege_mk1", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "cap_mk1", "claim_link_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1", "wcs_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 33_750_000, [MineralType.Pyroclite] = 8_750_000, [MineralType.Corundum] = 2_750_000, [MineralType.Cryolite] = 1_000_000, [MineralType.Nebulite] = 337_500, [MineralType.Aetherium] = 100_000, [MineralType.Astralite] = 37_500, [MineralType.Xenonite] = 6_875 },
            "Apex Capital Dreadnought armed with Siege Lances. Required to destroy -0.6 to -0.9 Dreadnoughts and Apex Throne's twin capital guards.", 7.5f, 4),
    };

    public static readonly IReadOnlyDictionary<string, ShipDef> ShipById =
        Ships.ToDictionary(s => s.Id);
}
