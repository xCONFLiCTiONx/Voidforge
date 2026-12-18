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

public enum ModuleCategory
{
    MiningLaser,
    StripMiner,
    Turret,
    Missile,
    ShieldBooster,
    ArmorRepairer,
    Afterburner,
    Microwarpdrive,
    CapBattery,
    StashAnalyzer,
    MiningUpgrade,
    WeaponUpgrade,
    WarpStabilizer,
    EntosisLink,
    AutoLoot,
    RiftDrive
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
    bool RequiresDreadnought = false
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
    int BaseWarpStability = 0
)
{
    public string ClassLabel => ShipClass switch
    {
        ShipClass.Corvette      => "Corvette",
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

        // Combat High Slots
        new("laser_mk1", "Light Pulse Laser I", "PLS1", ModuleSlotType.High, ModuleCategory.Turret,
            12_000L, 3.2f, 10f, 18f, 28f, false,
            "Rapid-fire pulse laser turret for frigates."),
        new("rail_mk2", "Medium Railgun II", "RAL2", ModuleSlotType.High, ModuleCategory.Turret,
            420_000L, 4.2f, 24f, 32f, 98f, false,
            "Long-range magnetic railgun with high volley damage."),
        new("missile_mk2", "Heavy Assault Launcher", "MSL2", ModuleSlotType.High, ModuleCategory.Missile,
            1_850_000L, 5.0f, 16f, 36f, 185f, false,
            "Guided heavy missiles effective against cruisers and battleships."),
        new("tachyon_mk3", "Siege Tachyon Beam", "TCH3", ModuleSlotType.High, ModuleCategory.Turret,
            18_000_000L, 6.0f, 65f, 48f, 460f, false,
            "Capital-grade beam cannon for Void-Sec ratting & conquest."),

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
        new("entosis_mk1", "Sector Claim Link", "CLM", ModuleSlotType.Mid, ModuleCategory.EntosisLink,
            2_500_000L, 10.0f, 35f, 25f, 2.0f, false,
            "Doubles Border-Sec & Void-Sec sector capture speed on cleared beacons."),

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
            "Capital spinal lance required to breach enemy Dreadnought plating. Dreadnought only.",
            true),
        new("rift_drive_mk1", "Xenorift Dimensional Drive", "RIFT", ModuleSlotType.Mid, ModuleCategory.RiftDrive,
            18_000_000L, 0f, 0f, 0f, 1f, false,
            "Opens a portal into Alien Space for massive Xenocrystal and XenoCore rewards. Going AFK guarantees ship loss."),
    };

    public static readonly IReadOnlyDictionary<string, ModuleDef> ModuleById =
        Modules.ToDictionary(m => m.Id);

    public static readonly IReadOnlyList<ShipDef> Ships = new List<ShipDef>
    {
        new("corvette_drifter", "Drifter Mk I", ShipClass.Corvette, 0L,
            220f, 180f, 160f, 140f, 28f, 310f, 4.5f, 180.0, 2, 2, 1, 1, 2, 0f, 0f, 0f, 0,
            new[] { "miner_mk1", "laser_mk1", "shield_mk1", "armor_mk1" },
            new Dictionary<MineralType, int>(),
            "Starter utility corvette with active shield defense and twin combat/mining drones.", 2.2f, 0),

        new("miner_prospector", "Prospector", ShipClass.MiningFrigate, 350_000L,
            480f, 360f, 320f, 240f, 32f, 280f, 4.2f, 1_500.0, 3, 2, 3, 2, 2, 25f, 0f, 0f, 1,
            new[] { "miner_mk1", "miner_mk1", "shield_mk1", "auto_loot_mk1", "ab_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 24_000, [MineralType.Pyroclite] = 6_500, [MineralType.Corundum] = 1_600 },
            "Dedicated mining frigate with twin laser hardpoints and a 1,500 m3 ore bay.", 2.4f, 0),

        new("combat_viper", "Viper", ShipClass.Frigate, 450_000L,
            640f, 520f, 420f, 260f, 26f, 420f, 5.0f, 120.0, 4, 3, 2, 2, 2, 0f, 20f, 0f, 3,
            new[] { "laser_mk1", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 30_000, [MineralType.Pyroclite] = 8_200, [MineralType.Corundum] = 2_200 },
            "Agile combat frigate built for Core-Sec and Border-Sec pirate anomalies.", 2.0f, 0),

        new("explorer_specter", "Specter", ShipClass.Explorer, 1_650_000L,
            580f, 460f, 400f, 320f, 24f, 490f, 6.5f, 450.0, 4, 2, 3, 2, 2, 0f, 0f, 60f, 6,
            new[] { "laser_mk1", "miner_mk2", "analyzer_mk1", "auto_loot_mk1", "ab_mk1", "shield_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 65_000, [MineralType.Pyroclite] = 18_000, [MineralType.Corundum] = 6_500, [MineralType.Cryolite] = 1_400 },
            "Fast covert exploration frigate. Rapid system scanning and +60% stash value.", 1.8f, 2),

        new("miner_harvester", "Harvester Mk II", ShipClass.MiningFrigate, 2_400_000L,
            920f, 720f, 600f, 380f, 30f, 260f, 4.0f, 4_200.0, 4, 3, 3, 2, 2, 45f, 0f, 0f, 1,
            new[] { "miner_mk2", "miner_mk2", "miner_mk2", "shield_mk1", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 95_000, [MineralType.Pyroclite] = 26_000, [MineralType.Corundum] = 9_000, [MineralType.Cryolite] = 2_200 },
            "Upgraded tri-cutter mining frigate for extended Border-Sec belt runs.", 2.4f, 0),

        new("combat_talon", "Talon", ShipClass.Destroyer, 3_200_000L,
            1_350f, 1_100f, 950f, 460f, 28f, 340f, 4.5f, 220.0, 5, 4, 2, 3, 2, 0f, 35f, 0f, 3,
            new[] { "rail_mk2", "rail_mk2", "laser_mk1", "laser_mk1", "shield_mk1", "ab_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 125_000, [MineralType.Pyroclite] = 34_000, [MineralType.Corundum] = 11_500, [MineralType.Cryolite] = 2_800 },
            "Heavy gunship destroyer that shreds frigate and destroyer pirate fleets.", 2.8f, 0),

        new("hauler_mammoth", "Titan Freighter", ShipClass.Hauler, 6_500_000L,
            2_400f, 2_100f, 2_600f, 540f, 36f, 190f, 3.8f, 36_000.0, 2, 1, 3, 3, 2, 0f, 0f, 0f, 7,
            new[] { "miner_mk1", "shield_mk2", "ab_mk1", "cap_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 280_000, [MineralType.Pyroclite] = 65_000, [MineralType.Corundum] = 18_000, [MineralType.Cryolite] = 5_500 },
            "Massive 36,000 m3 industrial ore & moon-chunk freighter.", 4.8f, 0),

        new("barge_excavator", "Excavator", ShipClass.MiningBarge, 18_500_000L,
            4_200f, 3_200f, 2_800f, 900f, 32f, 175f, 3.2f, 24_000.0, 4, 2, 3, 3, 4, 85f, 0f, 0f, 2,
            new[] { "strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "mlu_mk1", "mlu_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 650_000, [MineralType.Pyroclite] = 160_000, [MineralType.Corundum] = 48_000, [MineralType.Cryolite] = 16_000, [MineralType.Nebulite] = 4_200 },
            "Armored Harvest Barge with dual Plasma Bores, 4 defense drones, and a 24,000 m3 hold.", 4.0f, 0),

        new("combat_valkyrie", "Corsair", ShipClass.Cruiser, 24_000_000L,
            4_800f, 3_900f, 3_400f, 1_100f, 30f, 265f, 3.6f, 450.0, 5, 4, 3, 4, 3, 0f, 55f, 0f, 4,
            new[] { "missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "ab_mk1", "cap_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 820_000, [MineralType.Pyroclite] = 210_000, [MineralType.Corundum] = 62_000, [MineralType.Cryolite] = 22_000, [MineralType.Nebulite] = 6_000 },
            "Versatile combat cruiser capable of clearing Border-Sec & early Void-Sec anomalies.", 3.6f, 0),

        new("barge_retriever", "Vanguard Harvester", ShipClass.MiningBarge, 68_000_000L,
            8_500f, 6_800f, 5_800f, 1_650f, 30f, 160f, 3.0f, 52_000.0, 5, 3, 4, 3, 5, 135f, 0f, 0f, 2,
            new[] { "strip_mk1", "strip_mk1", "strip_mk1", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 1_800_000, [MineralType.Pyroclite] = 480_000, [MineralType.Corundum] = 140_000, [MineralType.Cryolite] = 52_000, [MineralType.Nebulite] = 16_000, [MineralType.Aetherium] = 3_800 },
            "Heavy Border/Void-Sec harvest barge with triple Plasma Bores, 5 combat drones, and a 52,000 m3 hold.", 4.2f, 0),

        new("combat_bastion", "Bastion", ShipClass.Battlecruiser, 85_000_000L,
            11_500f, 9_400f, 8_200f, 2_200f, 32f, 215f, 3.1f, 650.0, 6, 5, 4, 4, 5, 0f, 85f, 0f, 4,
            new[] { "missile_mk2", "missile_mk2", "missile_mk2", "rail_mk2", "rail_mk2", "shield_mk2", "cap_mk1", "entosis_mk1", "ab_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 2_400_000, [MineralType.Pyroclite] = 620_000, [MineralType.Corundum] = 190_000, [MineralType.Cryolite] = 68_000, [MineralType.Nebulite] = 22_000, [MineralType.Aetherium] = 6_200 },
            "Frontline Void-Sec battlecruiser engineered for ratting and sector conquest.", 4.8f, 0),

        new("exhumer_sovereign", "Sovereign Bore", ShipClass.Exhumer, 380_000_000L,
            24_000f, 18_500f, 15_000f, 4_000f, 28f, 150f, 2.8f, 160_000.0, 6, 4, 4, 4, 6, 240f, 0f, 0f, 2,
            new[] { "strip_mk2", "strip_mk2", "strip_mk2", "strip_mk2", "shield_mk2", "auto_loot_mk1", "cap_mk1", "ab_mk1", "mlu_mk2", "mlu_mk2", "mlu_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 8_500_000, [MineralType.Pyroclite] = 2_400_000, [MineralType.Corundum] = 720_000, [MineralType.Cryolite] = 260_000, [MineralType.Nebulite] = 85_000, [MineralType.Aetherium] = 24_000, [MineralType.Astralite] = 8_500, [MineralType.Xenonite] = 1_200 },
            "Pinnacle Deep-Void mining fortress: Quad Plasma Bores, 6 heavy defense drones, and a massive 160,000 m3 ore bay.", 5.4f, 1),

        new("combat_leviathan", "Colossus", ShipClass.Battleship, 420_000_000L,
            34_000f, 28_000f, 24_000f, 5_400f, 32f, 165f, 2.6f, 1_500.0, 6, 6, 4, 5, 6, 0f, 165f, 0f, 5,
            new[] { "tachyon_mk3", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "entosis_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 10_000_000, [MineralType.Pyroclite] = 2_900_000, [MineralType.Corundum] = 850_000, [MineralType.Cryolite] = 310_000, [MineralType.Nebulite] = 98_000, [MineralType.Aetherium] = 28_000, [MineralType.Astralite] = 11_000, [MineralType.Xenonite] = 1_500 },
            "Flagship battleship built for heavy Void-Sec fleets, gatecamps, and conquest. Cannot pierce Dreadnought capital armor solo.", 5.8f, 1),

        new("dread_sovereign", "Aegis Sovereign", ShipClass.Dreadnought, 1_850_000_000L,
            145_000f, 125_000f, 105_000f, 18_000f, 38f, 118f, 2.2f, 2_800.0, 7, 7, 5, 6, 8, 0f, 240f, 0f, 8,
            new[] { "capital_siege_mk1", "capital_siege_mk1", "capital_siege_mk1", "tachyon_mk3", "tachyon_mk3", "missile_mk2", "missile_mk2", "shield_mk2", "shield_mk2", "cap_mk1", "cap_mk1", "entosis_mk1", "dmg_mk1", "dmg_mk1", "dmg_mk1", "wcs_mk2" },
            new Dictionary<MineralType, int> { [MineralType.Ferrite] = 42_000_000, [MineralType.Pyroclite] = 11_000_000, [MineralType.Corundum] = 3_400_000, [MineralType.Cryolite] = 1_250_000, [MineralType.Nebulite] = 420_000, [MineralType.Aetherium] = 125_000, [MineralType.Astralite] = 46_000, [MineralType.Xenonite] = 8_500 },
            "Apex Capital Dreadnought armed with Siege Lances. Required to destroy -0.6 to -0.9 Dreadnoughts and Apex Throne's twin capital guards.", 7.5f, 4),
    };

    public static readonly IReadOnlyDictionary<string, ShipDef> ShipById =
        Ships.ToDictionary(s => s.Id);
}
