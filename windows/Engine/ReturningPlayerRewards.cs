using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Voidforge.Engine;

/// <summary>
/// Strictly read-only detection of sibling game save files on local disk so returning players
/// receive a modest, thematic one-time-per-profile thank-you reward. Games remain completely
/// separate and never read contents of, write to, or modify each other's save files.
/// </summary>
public static class ReturningPlayerRewards
{
    public sealed record RewardGrant(
        string SourceGameId,
        string SourceGameName,
        long CreditsReward,
        IReadOnlyList<string> ModuleIds,
        string Note);

    private sealed record GameProbe(
        string Id,
        string DisplayName,
        Func<bool> ExistsOnDisk,
        long CreditsReward,
        string[] ModuleIds,
        string Note);

    private static readonly GameProbe[] Probes =
    {
        new(
            "deepcore",
            "DeepCore",
            () => HasFile(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "AppData", "LocalLow", "DeepCore", "DeepCore", "deepcore_save.json")),
            0L,
            new[] { "bm_mod_ice_harvester_mk1" },
            "A Blackmarket Cryo Harvesting Beam I (+30% yield, -12% cycle, -10% cap, +15% range) has been placed in your station hangar — ready to fit onto your Frostbite Cryo-Barge."),
        new(
            "hollowed_night",
            "HollowedNight",
            () => HasFile(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Godot", "app_userdata", "HollowedNight", "savegame.json")),
            15_000L,
            Array.Empty<string>(),
            "Thank you for surviving HollowedNight — enjoy a small supply stipend in Voidforge."),
        new(
            "stormline_intercept",
            "STORMLINE: INTERCEPT",
            () => HasMatchingFile(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Godot", "app_userdata", "STORMLINE- INTERCEPT"),
                "save*.json"),
            15_000L,
            Array.Empty<string>(),
            "Thank you for chasing storms in STORMLINE: INTERCEPT — enjoy a small supply stipend in Voidforge."),
        new(
            "gridlock",
            "GRIDLOCK — Underground Empire",
            () => HasMatchingFile(
                Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Godot", "app_userdata", "GRIDLOCK — Underground Empire"),
                "save*.json"),
            15_000L,
            Array.Empty<string>(),
            "Thank you for playing GRIDLOCK — enjoy a small supply stipend in Voidforge.")
    };

    public static List<RewardGrant> DetectUnclaimedRewards(ISet<string> alreadyClaimedIds)
    {
        var grants = new List<RewardGrant>();
        foreach (var probe in Probes)
        {
            if (alreadyClaimedIds.Contains(probe.Id)) continue;
            if (probe.ExistsOnDisk())
            {
                grants.Add(new RewardGrant(
                    probe.Id,
                    probe.DisplayName,
                    probe.CreditsReward,
                    probe.ModuleIds,
                    probe.Note));
            }
        }
        return grants;
    }

    private static bool HasFile(string path)
    {
        try { return !string.IsNullOrEmpty(path) && File.Exists(path); }
        catch { return false; }
    }

    private static bool HasMatchingFile(string directory, string pattern)
    {
        try
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                return false;
            return Directory.EnumerateFiles(directory, pattern, SearchOption.TopDirectoryOnly).Any();
        }
        catch
        {
            return false;
        }
    }
}
