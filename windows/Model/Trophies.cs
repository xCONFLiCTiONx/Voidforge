using System;
using System.Collections.Generic;
using System.Linq;

namespace Voidforge.Model;

public enum TrophyDifficulty
{
    Bronze,
    Silver,
    Gold,
    Platinum
}

public sealed record TrophyDef(
    string Id,
    string Title,
    string Description,
    TrophyDifficulty Difficulty,
    string Category,
    int? GameJoltTrophyId = null
);

public static class TrophyCatalog
{
    public const string GameJoltGameId = "1136707";

    public static readonly IReadOnlyList<TrophyDef> All = new List<TrophyDef>
    {
        // Mining
        new("first_ore", "First Vein", "Mine 100 m3 of asteroid ore.", TrophyDifficulty.Bronze, "Mining"),
        new("deep_core_miner", "Deep-Core Veteran", "Mine 10,000 m3 of asteroid ore.", TrophyDifficulty.Silver, "Mining"),
        new("strip_titan", "Asteroid Stripper", "Mine 100,000 m3 of asteroid ore.", TrophyDifficulty.Gold, "Mining"),

        // Combat
        new("first_blood", "First Blood", "Destroy your first pirate vessel.", TrophyDifficulty.Bronze, "Combat"),
        new("bounty_hunter", "Bounty Hunter", "Destroy 25 pirate vessels.", TrophyDifficulty.Silver, "Combat"),
        new("void_reaper", "Void Reaper", "Destroy 150 pirate vessels.", TrophyDifficulty.Gold, "Combat"),
        new("alien_encounter", "Into the Rift", "Venture into Alien Space.", TrophyDifficulty.Silver, "Combat"),

        // Exploration & Contracts
        new("relic_hunter", "Relic Hunter", "Crack 5 hidden stashes.", TrophyDifficulty.Bronze, "Exploration"),
        new("master_cracker", "Vault Breaker", "Crack 25 hidden stashes.", TrophyDifficulty.Silver, "Exploration"),
        new("agent_contractor", "Trusted Contractor", "Complete 10 Agent Contracts.", TrophyDifficulty.Silver, "Contracts"),

        // Industry & Moons
        new("moon_pioneer", "Lunar Pioneer", "Deploy your first Moon Extractor.", TrophyDifficulty.Bronze, "Industry"),
        new("moon_baron", "Moon Baron", "Operate 4 Moon Extractors simultaneously.", TrophyDifficulty.Silver, "Industry"),
        new("foreman_boss", "Industrialist", "Hire a Mining Foreman crew.", TrophyDifficulty.Silver, "Industry"),

        // Fleet & Wingman
        new("fleet_commander", "Fleet Commander", "Own 4 different ship hulls.", TrophyDifficulty.Bronze, "Fleet"),
        new("armada_admiral", "Armada Admiral", "Own 8 different ship hulls.", TrophyDifficulty.Gold, "Fleet"),
        new("wingman_bond", "Trusted Wingman", "Hire a contract Wingman.", TrophyDifficulty.Bronze, "Fleet"),

        // Wealth & Sovereignty
        new("first_million", "Millionaire", "Reach 1,000,000 CR net worth.", TrophyDifficulty.Bronze, "Wealth"),
        new("hundred_million", "Tycoon", "Reach 100,000,000 CR net worth.", TrophyDifficulty.Silver, "Wealth"),
        new("first_sovereignty", "Star Sovereign", "Conquer your first star system.", TrophyDifficulty.Gold, "Sovereignty"),
        new("voidforge_victor", "Lord of the Void", "Achieve Voidforge Victory.", TrophyDifficulty.Platinum, "Sovereignty"),
    };

    public static readonly IReadOnlyDictionary<string, TrophyDef> ById =
        All.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);

    public static bool IsConditionMet(string trophyId, GameState s) => trophyId switch
    {
        "first_ore" => s.Wealth.TotalOreMinedM3 >= 100.0,
        "deep_core_miner" => s.Wealth.TotalOreMinedM3 >= 10_000.0,
        "strip_titan" => s.Wealth.TotalOreMinedM3 >= 100_000.0,

        "first_blood" => s.Wealth.TotalRatsDestroyed >= 1,
        "bounty_hunter" => s.Wealth.TotalRatsDestroyed >= 25,
        "void_reaper" => s.Wealth.TotalRatsDestroyed >= 150,
        "alien_encounter" => s.InAlienSpace || s.AlienWaveNumber > 0,

        "relic_hunter" => s.Wealth.TotalStashesCracked >= 5,
        "master_cracker" => s.Wealth.TotalStashesCracked >= 25,
        "agent_contractor" => s.CompletedContractsCount >= 10,

        "moon_pioneer" => s.MoonExtractors.Count >= 1,
        "moon_baron" => s.MoonExtractors.Count >= 4,
        "foreman_boss" => s.HiredForemen.Count >= 1,

        "fleet_commander" => s.OwnedShipIds.Count >= 4,
        "armada_admiral" => s.OwnedShipIds.Count >= 8,
        "wingman_bond" => s.WingmanHired,

        "first_million" => s.EstimateNetWorth() >= 1_000_000L,
        "hundred_million" => s.EstimateNetWorth() >= 100_000_000L,
        "first_sovereignty" => s.ConqueredSystems.Count >= 1,
        "voidforge_victor" => s.HasWonGame,
        _ => false
    };
}

public sealed record ScoreboardDef(
    string Id,
    string Name,
    string Description,
    bool IsPrimary = false,
    int? GameJoltTableId = null
);

public sealed record ScoreboardEntry(
    int Rank,
    string PlayerName,
    string ScoreText,
    long SortValue,
    string StoredAt
);

public static class ScoreboardCatalog
{
    public static readonly IReadOnlyList<ScoreboardDef> All = new List<ScoreboardDef>
    {
        new("net_worth", "Net Worth", "Total empire net worth in Credits (CR).", IsPrimary: true),
        new("pirates_destroyed", "Pirates Destroyed", "Total pirate vessels destroyed."),
        new("ore_mined", "Ore Mined", "Total asteroid ore mined (m3)."),
        new("stashes_cracked", "Stashes Cracked", "Total hidden stashes cracked."),
        new("systems_conquered", "Systems Conquered", "Total star systems conquered.")
    };

    public static readonly IReadOnlyDictionary<string, ScoreboardDef> ById =
        All.ToDictionary(b => b.Id, StringComparer.OrdinalIgnoreCase);

    public static (long Sort, string Display) Evaluate(string boardId, GameState s) => boardId switch
    {
        "net_worth" => (Math.Max(0L, s.EstimateNetWorth()), $"{Math.Max(0L, s.EstimateNetWorth()):N0} CR"),
        "pirates_destroyed" => (Math.Max(0L, s.Wealth.TotalRatsDestroyed), $"{Math.Max(0L, s.Wealth.TotalRatsDestroyed):N0} Pirates"),
        "ore_mined" => (Math.Max(0L, (long)s.Wealth.TotalOreMinedM3), $"{Math.Max(0L, (long)s.Wealth.TotalOreMinedM3):N0} m3"),
        "stashes_cracked" => (Math.Max(0L, s.Wealth.TotalStashesCracked), $"{Math.Max(0L, s.Wealth.TotalStashesCracked):N0} Stashes"),
        "systems_conquered" => (Math.Max(0L, s.ConqueredSystems.Count), $"{Math.Max(0L, s.ConqueredSystems.Count):N0} Systems"),
        _ => (0L, "0")
    };
}
