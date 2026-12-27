using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum SecurityBand
{
    HighSec,
    LowSec,
    NullSec
}

public sealed record MoonDef(string Id, string Name, MoonOreType OreType, float Richness);

public sealed record StarSystemDef(
    string Id,
    string Name,
    string Region,
    double Security,
    float MapX,
    float MapY,
    IReadOnlyList<string> Connections,
    bool HasStation,
    string? StationName,
    int BeltCount,
    IReadOnlyList<MoonDef> Moons,
    float NebulaR,
    float NebulaG,
    float NebulaB,
    double MarketPriceMultiplier,
    int CitadelTier = 1,
    float SunAngleRad = 0.7f
)
{
    public SecurityBand SecurityBand =>
        Security >= 0.5 ? SecurityBand.HighSec :
        Security >= 0.1 ? SecurityBand.LowSec :
        SecurityBand.NullSec;

    public string SecurityBandLabel => SecurityBand switch
    {
        SecurityBand.HighSec => "CORE-SEC",
        SecurityBand.LowSec  => "BORDER-SEC",
        _                    => "VOID-SEC"
    };

    public uint SecurityColorHex => SecurityBand switch
    {
        SecurityBand.HighSec => 0xFF22C55E,
        SecurityBand.LowSec  => 0xFFFAAD3F,
        _                    => 0xFFEF4444
    };

    public bool IsConquerable => Security <= 0.4;

    public IReadOnlyList<OreType> AvailableOres()
    {
        var list = ResourceCatalog.Ores
            .Where(o => Security >= o.MinSec - 0.01 && Security <= o.MaxSec + 0.01)
            .Select(o => o.Type)
            .ToList();
        return list.Count > 0 ? list : new List<OreType> { OreType.Veldite };
    }
}

public static class GalaxyMap
{
    public static readonly IReadOnlyList<StarSystemDef> Systems = new List<StarSystemDef>
    {
        // === REGION 1: AURELIA CORE (CORE-SEC 1.0 - 0.5) ===
        new("helios_prime", "Helios Prime", "Aurelia Core", 1.0, 0.14f, 0.48f,
            new[] { "solaris_gate", "veridian_belt", "kestrel_dock" },
            true, "Helios Prime Starforge", 3,
            new[] {
                new MoonDef("hel_m1", "Helios I - Moon 1", MoonOreType.Bitumenite, 0.90f),
                new MoonDef("hel_m2", "Helios III - Moon 2", MoonOreType.Quartzite, 0.85f)
            },
            0.16f, 0.24f, 0.42f, 1.00, 3, 0.65f),
        new("solaris_gate", "Solaris Gate", "Aurelia Core", 0.9, 0.23f, 0.30f,
            new[] { "helios_prime", "foundry_nine", "veridian_belt" },
            true, "Solaris Bulwark Refinery", 3,
            new[] {
                new MoonDef("sol_m1", "Solaris II - Moon 1", MoonOreType.Bitumenite, 0.95f),
                new MoonDef("sol_m2", "Solaris IV - Moon 1", MoonOreType.Quartzite, 0.90f)
            },
            0.20f, 0.26f, 0.38f, 1.01, 2, 1.15f),
        new("veridian_belt", "Veridian Belt", "Aurelia Core", 0.8, 0.25f, 0.55f,
            new[] { "helios_prime", "solaris_gate", "kestrel_dock", "amber_cross" },
            true, "Veridian Ore Starport", 4,
            new[] {
                new MoonDef("ver_m1", "Veridian III - Moon 1", MoonOreType.Bitumenite, 1.00f),
                new MoonDef("ver_m2", "Veridian V - Moon 2", MoonOreType.Quartzite, 0.95f)
            },
            0.14f, 0.30f, 0.34f, 1.02, 2, 1.75f),
        new("kestrel_dock", "Kestrel Dock", "Aurelia Core", 0.7, 0.20f, 0.76f,
            new[] { "helios_prime", "veridian_belt", "bastion_watch" },
            true, "Kestrel Shipyard Starforge", 3,
            new[] {
                new MoonDef("kes_m1", "Kestrel II - Moon 1", MoonOreType.Bitumenite, 1.00f),
                new MoonDef("kes_m2", "Kestrel IV - Moon 1", MoonOreType.Quartzite, 1.05f)
            },
            0.24f, 0.22f, 0.36f, 1.03, 3, 2.30f),
        new("foundry_nine", "Foundry Nine", "Aurelia Core", 0.6, 0.34f, 0.22f,
            new[] { "solaris_gate", "amber_cross", "cinder_entry" },
            true, "Foundry IX Bulwark", 4,
            new[] {
                new MoonDef("fnd_m1", "Foundry III - Moon 1", MoonOreType.Bitumenite, 1.10f),
                new MoonDef("fnd_m2", "Foundry VI - Moon 1", MoonOreType.Quartzite, 1.05f)
            },
            0.30f, 0.20f, 0.26f, 1.04, 2, 2.85f),
        new("amber_cross", "Amber Cross", "Aurelia Core", 0.5, 0.36f, 0.48f,
            new[] { "veridian_belt", "foundry_nine", "bastion_watch", "cinder_entry", "rust_hollow" },
            true, "Amber Border Bulwark", 4,
            new[] {
                new MoonDef("amb_m1", "Amber II - Moon 1", MoonOreType.Quartzite, 1.15f),
                new MoonDef("amb_m2", "Amber V - Moon 1", MoonOreType.Sylvinite, 0.90f)
            },
            0.34f, 0.22f, 0.18f, 1.05, 2, 3.40f),
        new("bastion_watch", "Bastion Watch", "Aurelia Core", 0.4, 0.33f, 0.74f,
            new[] { "kestrel_dock", "amber_cross", "pyre_rift" },
            true, "Bastion Watch Outpost", 3,
            new[] {
                new MoonDef("bas_m1", "Bastion I - Moon 1", MoonOreType.Quartzite, 1.15f),
                new MoonDef("bas_m2", "Bastion IV - Moon 2", MoonOreType.Sylvinite, 0.95f)
            },
            0.28f, 0.22f, 0.30f, 1.05, 2, 3.95f),

        // === REGION 2: CINDER REACH (BORDER-SEC 0.3 to VOID-SEC -0.2) ===
        new("cinder_entry", "Cinder Entry", "Cinder Reach", 0.3, 0.47f, 0.24f,
            new[] { "foundry_nine", "amber_cross", "ash_basin", "rust_hollow" },
            true, "Cinder Freeport Outpost", 4,
            new[] {
                new MoonDef("cinder_m1", "Cinder II - Moon 1", MoonOreType.Bitumenite, 1.0f),
                new MoonDef("cinder_m2", "Cinder IV - Moon 3", MoonOreType.Bitumenite, 1.2f)
            },
            0.44f, 0.20f, 0.14f, 1.08, 2, 4.45f),
        new("rust_hollow", "Rust Hollow", "Cinder Reach", 0.2, 0.49f, 0.48f,
            new[] { "amber_cross", "cinder_entry", "pyre_rift", "slag_spire" },
            true, "Rust Hollow Sanctuary", 4,
            new[] {
                new MoonDef("rust_m1", "Rust III - Moon 2", MoonOreType.Bitumenite, 1.25f),
                new MoonDef("rust_m2", "Rust V - Moon 1", MoonOreType.Quartzite, 1.05f)
            },
            0.46f, 0.18f, 0.18f, 1.10, 1, 5.05f),
        new("pyre_rift", "Pyre Rift", "Cinder Reach", 0.1, 0.46f, 0.74f,
            new[] { "bastion_watch", "rust_hollow", "scarlet_vein" },
            true, "Pyre Rift Freeport Outpost", 5,
            new[] { new MoonDef("pyre_m1", "Pyre I - Moon 4", MoonOreType.Quartzite, 1.15f) },
            0.50f, 0.16f, 0.22f, 1.10, 1, 5.60f),
        new("ash_basin", "Ash Basin", "Cinder Reach", 0.0, 0.58f, 0.18f,
            new[] { "cinder_entry", "slag_spire", "obsidian_gate" },
            true, "Ash Basin Sanctuary", 5,
            new[] {
                new MoonDef("ash_m1", "Ash II - Moon 1", MoonOreType.Quartzite, 1.3f),
                new MoonDef("ash_m2", "Ash VI - Moon 2", MoonOreType.Bitumenite, 1.4f)
            },
            0.42f, 0.15f, 0.24f, 1.12, 1, 0.35f),
        new("slag_spire", "Slag Spire", "Cinder Reach", -0.1, 0.60f, 0.46f,
            new[] { "rust_hollow", "ash_basin", "scarlet_vein", "vanguard_zero" },
            true, "Slag Spire Bulwark", 5,
            new[] { new MoonDef("slag_m1", "Slag IV - Moon 1", MoonOreType.Quartzite, 1.4f) },
            0.48f, 0.14f, 0.20f, 1.14, 2, 0.90f),
        new("scarlet_vein", "Scarlet Vein", "Cinder Reach", -0.2, 0.57f, 0.76f,
            new[] { "pyre_rift", "slag_spire", "iron_shroud" },
            true, "Scarlet Vein Frontier Outpost", 5,
            new[] { new MoonDef("scarlet_m1", "Scarlet V - Moon 3", MoonOreType.Quartzite, 1.35f) },
            0.52f, 0.12f, 0.24f, 1.14, 1, 1.45f),

        // === REGION 3: OBSIDIAN EXPANSE (VOID-SEC -0.3 to -0.6) ===
        new("obsidian_gate", "Obsidian Gate", "Obsidian Expanse", -0.3, 0.70f, 0.20f,
            new[] { "ash_basin", "vanguard_zero", "dusk_reach" },
            true, "Obsidian Gate Bulwark", 5,
            new[] {
                new MoonDef("obs_m1", "Obsidian II - Moon 1", MoonOreType.Sylvinite, 1.15f),
                new MoonDef("obs_m2", "Obsidian V - Moon 2", MoonOreType.Sylvinite, 1.30f)
            },
            0.28f, 0.14f, 0.42f, 1.18, 2, 2.05f),
        new("vanguard_zero", "Vanguard Zero", "Obsidian Expanse", -0.4, 0.72f, 0.46f,
            new[] { "slag_spire", "obsidian_gate", "iron_shroud", "nyx_hollow", "dusk_reach" },
            true, "Vanguard Void Starforge", 6,
            new[] {
                new MoonDef("van_m1", "Vanguard III - Moon 1", MoonOreType.Sylvinite, 1.35f),
                new MoonDef("van_m2", "Vanguard VII - Moon 4", MoonOreType.Zeolite, 1.10f)
            },
            0.26f, 0.12f, 0.46f, 1.20, 3, 2.60f),
        new("iron_shroud", "Iron Shroud", "Obsidian Expanse", -0.4, 0.69f, 0.75f,
            new[] { "scarlet_vein", "vanguard_zero", "eclipse_basin" },
            true, "Iron Shroud Sanctuary", 6,
            new[] { new MoonDef("iron_m1", "Shroud IV - Moon 2", MoonOreType.Zeolite, 1.25f) },
            0.22f, 0.14f, 0.44f, 1.20, 1, 3.15f),
        new("dusk_reach", "Dusk Reach", "Obsidian Expanse", -0.5, 0.81f, 0.24f,
            new[] { "obsidian_gate", "vanguard_zero", "nyx_hollow", "kronos_deep" },
            true, "Dusk Reach Outpost", 6,
            new[] {
                new MoonDef("dusk_m1", "Dusk II - Moon 3", MoonOreType.Zeolite, 1.35f),
                new MoonDef("dusk_m2", "Dusk VI - Moon 1", MoonOreType.Vanadite, 1.05f)
            },
            0.34f, 0.14f, 0.40f, 1.22, 1, 3.70f),
        new("nyx_hollow", "Umbra Hollow", "Obsidian Expanse", -0.5, 0.82f, 0.50f,
            new[] { "vanguard_zero", "dusk_reach", "eclipse_basin", "void_citadel" },
            true, "Umbra Syndicate Bastion", 6,
            new[] { new MoonDef("nyx_m1", "Umbra V - Moon 1", MoonOreType.Vanadite, 1.20f) },
            0.30f, 0.10f, 0.48f, 1.24, 2, 4.25f),
        new("eclipse_basin", "Eclipse Basin", "Obsidian Expanse", -0.6, 0.79f, 0.78f,
            new[] { "iron_shroud", "nyx_hollow", "sovereign_end" },
            true, "Eclipse Basin Freeport", 6,
            new[] { new MoonDef("ecl_m1", "Eclipse III - Moon 2", MoonOreType.Vanadite, 1.25f) },
            0.24f, 0.12f, 0.50f, 1.24, 1, 4.80f),

        // === REGION 4: ABYSSAL CROWN (DEEP VOID -0.6 to -1.0) ===
        new("kronos_deep", "Acheron Deep", "Abyssal Crown", -0.7, 0.91f, 0.22f,
            new[] { "dusk_reach", "void_citadel", "apex_throne" },
            true, "Acheron Deep Sanctuary", 6,
            new[] {
                new MoonDef("kro_m1", "Acheron IV - Moon 1", MoonOreType.Vanadite, 1.45f),
                new MoonDef("kro_m2", "Acheron VIII - Moon 3", MoonOreType.Monazite, 1.05f)
            },
            0.42f, 0.12f, 0.34f, 1.28, 1, 5.35f),
        new("void_citadel", "Void Nexus", "Abyssal Crown", -0.8, 0.92f, 0.48f,
            new[] { "nyx_hollow", "kronos_deep", "sovereign_end", "apex_throne" },
            true, "Void Nexus Starforge", 7,
            new[] { new MoonDef("voi_m1", "Void II - Moon 2", MoonOreType.Monazite, 1.25f) },
            0.46f, 0.10f, 0.30f, 1.30, 3, 5.90f),
        new("sovereign_end", "Sovereign's End", "Abyssal Crown", -0.9, 0.90f, 0.76f,
            new[] { "eclipse_basin", "void_citadel", "apex_throne" },
            true, "Sovereign's End Bastion", 7,
            new[] { new MoonDef("sov_m1", "Sovereign V - Moon 1", MoonOreType.Monazite, 1.45f) },
            0.50f, 0.14f, 0.22f, 1.32, 1, 0.45f),
        new("apex_throne", "Apex Throne", "Abyssal Crown", -1.0, 0.96f, 0.36f,
            new[] { "kronos_deep", "void_citadel", "sovereign_end" },
            true, "Apex Throne Abyssal Sanctuary", 8,
            new[] {
                new MoonDef("apx_m1", "Apex Prime - Moon 1", MoonOreType.Monazite, 1.75f),
                new MoonDef("apx_m2", "Apex Prime - Moon 2", MoonOreType.Monazite, 1.60f)
            },
            0.56f, 0.18f, 0.16f, 1.35, 2, 1.25f),
    };

    public static readonly IReadOnlyDictionary<string, StarSystemDef> SystemById =
        Systems.ToDictionary(s => s.Id);

    public static int GetJumpDistance(string startId, string targetId)
    {
        if (string.IsNullOrWhiteSpace(startId) || string.IsNullOrWhiteSpace(targetId) || startId == targetId)
            return 0;
        var route = FindRoute(startId, targetId);
        return route.Count > 0 ? route.Count : 1;
    }

    public static List<string> FindRoute(string startId, string targetId)
    {
        if (startId == targetId) return new List<string>();
        var visited = new HashSet<string> { startId };
        var queue = new Queue<List<string>>();
        queue.Enqueue(new List<string> { startId });

        while (queue.Count > 0)
        {
            var path = queue.Dequeue();
            var last = path[^1];
            if (!SystemById.TryGetValue(last, out var sys)) continue;
            foreach (var next in sys.Connections)
            {
                if (next == targetId)
                {
                    var result = new List<string>(path.Count);
                    for (int i = 1; i < path.Count; i++) result.Add(path[i]);
                    result.Add(next);
                    return result;
                }
                if (visited.Add(next))
                {
                    var nextPath = new List<string>(path) { next };
                    queue.Enqueue(nextPath);
                }
            }
        }
        return new List<string>();
    }
}
