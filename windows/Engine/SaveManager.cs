using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Voidforge.Model;

namespace Voidforge.Engine;

public sealed class SaveManager
{
    public static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Voidforge");

    public static readonly string SavePath = Path.Combine(AppDataDir, "save.json");
    public static readonly string BackupSavePath = Path.Combine(AppDataDir, "save.bak.json");
    public static readonly string SettingsPath = Path.Combine(AppDataDir, "settings.json");

    public sealed record LocalProfileSummary(
        string ProfileId,
        long Credits,
        string ActiveShipId,
        string CurrentSystemId,
        long UpdatedAtMs,
        int ShipCount);

    public static string SanitizeProfileId(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return "default";
        var cleaned = new string(profileId.Trim()
            .Where(c => char.IsLetterOrDigit(c) || c == '_' || c == '-')
            .Take(32)
            .ToArray())
            .ToLowerInvariant();
        return string.IsNullOrWhiteSpace(cleaned) ? "default" : cleaned;
    }

    public static string GetSavePath(string? profileId)
    {
        var id = SanitizeProfileId(profileId);
        return id == "default" ? SavePath : Path.Combine(AppDataDir, $"save_{id}.json");
    }

    public static string GetBackupSavePath(string? profileId)
    {
        var id = SanitizeProfileId(profileId);
        return id == "default" ? BackupSavePath : Path.Combine(AppDataDir, $"save_{id}.bak.json");
    }

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new TolerantEnumConverter<OreType>(ParseOreType),
            new TolerantEnumConverter<MoonOreType>(ParseMoonOreType),
            new TolerantEnumConverter<MineralType>(ParseMineralType),
            new TolerantEnumConverter<LootItemType>(s => ParseEnumNormalized<LootItemType>(s)),
            new TolerantEnumConverter<SkillType>(s => ParseEnumNormalized<SkillType>(s)),
            new TolerantEnumConverter<FlightMode>(s => ParseEnumNormalized<FlightMode>(s)),
            new JsonStringEnumConverter()
        }
    };

    private sealed class TolerantEnumConverter<TEnum> : JsonConverter<TEnum> where TEnum : struct, Enum
    {
        private readonly Func<string, TEnum?> _parser;
        public TolerantEnumConverter(Func<string, TEnum?> parser) => _parser = parser;

        public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
                return (TEnum)Enum.ToObject(typeof(TEnum), num);
            var raw = reader.GetString() ?? "";
            return _parser(raw) ?? default;
        }

        public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
            => writer.WriteStringValue(value.ToString());

        public override TEnum ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var raw = reader.GetString() ?? "";
            return _parser(raw) ?? default;
        }

        public override void WriteAsPropertyName(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options)
            => writer.WritePropertyName(value.ToString());
    }

    private sealed class SavePayload
    {
        public int Version { get; set; } = 1;
        public GameplayMode GameplayMode { get; set; } = GameplayMode.Normal;
        public long Credits { get; set; } = 5_000L;
        public string CurrentSystemId { get; set; } = "helios_prime";
        public string HomeCitadelSystemId { get; set; } = "helios_prime";
        public string CurrentSiteId { get; set; } = "";
        public string CurrentSiteName { get; set; } = "";
        public string ActiveShipId { get; set; } = "corvette_drifter";
        public HashSet<string> OwnedShipIds { get; set; } = new() { "corvette_drifter" };
        public List<string> OwnedModuleIds { get; set; } = new();
        public Dictionary<string, List<string>> ShipFittings { get; set; } = new();
        public bool DronesDeployed { get; set; } = true;
        public FlightMode FlightMode { get; set; } = FlightMode.Idle;
        public float ShipX { get; set; }
        public float ShipY { get; set; }
        public float ShipZ { get; set; }
        public float ShipYaw { get; set; }
        public Dictionary<OreType, int> OreHold { get; set; } = new();
        public Dictionary<MoonOreType, int> MoonHold { get; set; } = new();
        public Dictionary<LootItemType, int> LootHold { get; set; } = new();
        public Dictionary<OreType, int> HangarOres { get; set; } = new();
        public Dictionary<MineralType, int> HangarMinerals { get; set; } = new();
        public Dictionary<MoonOreType, int> HangarMoonOres { get; set; } = new();
        public Dictionary<LootItemType, int> HangarLoot { get; set; } = new();
        public Dictionary<string, StationHangarStorage> StationHangars { get; set; } = new();
        public FreighterHaulJob? ActiveFreighterHaul { get; set; }
        public Dictionary<SkillType, int> SkillLevels { get; set; } = new();
        public List<SkillTrainingState> ActiveTrainings { get; set; } = new();
        public List<ManufacturingJob> ManufacturingJobs { get; set; } = new();
        public HashSet<string> ScannedMoonIds { get; set; } = new();
        public HashSet<string> DiscoveredSiteIds { get; set; } = new();
        public Dictionary<string, MoonExtractorState> MoonExtractors { get; set; } = new();
        public Dictionary<string, ConqueredSystemState> ConqueredSystems { get; set; } = new();
        public List<AgentContract> Contracts { get; set; } = new();
        public int CompletedContractsCount { get; set; }
        public int PlayerPortraitId { get; set; }
        public bool WingmanHired { get; set; }
        public string WingmanGender { get; set; } = "Female";
        public string WingmanName { get; set; } = "Sera Vance";
        public int WingmanPortraitId { get; set; } = 4;
        public int WingmanLoyaltyRank { get; set; } = 1;
        public int WingmanRunsCompleted { get; set; }
        public long WingmanRunStartCredits { get; set; }
        public long WingmanTotalPaidCr { get; set; }
        public bool HasSeenPoliceStandingJumpWarning { get; set; }
        public Dictionary<string, int> RegionStandings { get; set; } = new();
        public int ContractStreak { get; set; }
        public float AgentStanding { get; set; }
        public List<NpcTradeOffer> DockTradeOffers { get; set; } = new();
        public string DockTradeSystemId { get; set; } = "";
        public long DockTradeLastRefreshMs { get; set; }
        public Dictionary<string, ShipLeaseState> LeasedShips { get; set; } = new();
        public List<HiredForemanCrew> HiredForemen { get; set; } = new();
        public bool AfkMiningActive { get; set; }
        public bool FriendlyFireWarningAccepted { get; set; }
        public long LastActiveAtMs { get; set; }
        public WealthStats Wealth { get; set; } = new();
        public long SaveUpdatedAtMs { get; set; }
        public int SyncRevision { get; set; }
        public HashSet<string> InsuredShipIds { get; set; } = new();
        public bool AutoInsureShips { get; set; } = true;
        public string LastLoginBonusDate { get; set; } = "";
        public int LoginStreakDays { get; set; }
        public int MiningTripsUntilAmbush { get; set; } = 28;
        public HashSet<string> ClaimedVeteranRewardIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UnlockedTrophyIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private readonly bool _persistToDisk;

    public SaveManager(bool persistToDisk = true)
    {
        _persistToDisk = persistToDisk;
        if (_persistToDisk)
            Directory.CreateDirectory(AppDataDir);
    }

    public GameSettings LoadSettings()
    {
        GameSettings? cfg = null;
        if (_persistToDisk)
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    cfg = JsonSerializer.Deserialize<GameSettings>(json, JsonOpts);
                }
            }
            catch { }
        }
        cfg ??= new GameSettings();
        if (string.IsNullOrWhiteSpace(cfg.SyncProfileId))
            cfg.SyncProfileId = "default";
        if (string.IsNullOrWhiteSpace(cfg.DeviceId))
            cfg.DeviceId = "pc_" + Guid.NewGuid().ToString("N")[..10];
        return cfg;
    }

    public void SaveSettings(GameSettings settings)
    {
        if (!_persistToDisk) return;
        try
        {
            Directory.CreateDirectory(AppDataDir);
            if (string.IsNullOrWhiteSpace(settings.DeviceId))
                settings.DeviceId = "pc_" + Guid.NewGuid().ToString("N")[..10];
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch { }
    }

    public List<LocalProfileSummary> ListLocalProfiles()
    {
        var list = new List<LocalProfileSummary>();
        if (!_persistToDisk)
            return list;
        try
        {
            Directory.CreateDirectory(AppDataDir);
            void AddIfReadable(string id, string path, string bakPath)
            {
                var p = TryReadPayload(path) ?? TryReadPayload(bakPath);
                if (p != null)
                {
                    list.Add(new LocalProfileSummary(
                        id,
                        p.Credits,
                        string.IsNullOrWhiteSpace(p.ActiveShipId) ? "corvette_drifter" : p.ActiveShipId,
                        string.IsNullOrWhiteSpace(p.CurrentSystemId) ? "helios_prime" : p.CurrentSystemId,
                        p.SaveUpdatedAtMs > 0 ? p.SaveUpdatedAtMs : p.LastActiveAtMs,
                        Math.Max(1, p.OwnedShipIds?.Count ?? 1)));
                }
            }

            if (File.Exists(SavePath) || File.Exists(BackupSavePath))
                AddIfReadable("default", SavePath, BackupSavePath);

            foreach (var file in Directory.EnumerateFiles(AppDataDir, "save_*.json"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.StartsWith("save_", StringComparison.OrdinalIgnoreCase)) continue;
                var id = SanitizeProfileId(name["save_".Length..]);
                if (id == "default") continue;
                AddIfReadable(id, GetSavePath(id), GetBackupSavePath(id));
            }
        }
        catch { }

        return list
            .OrderByDescending(p => p.UpdatedAtMs)
            .ToList();
    }

    public bool DeleteProfile(string profileId)
    {
        if (!_persistToDisk) return false;
        var id = SanitizeProfileId(profileId);
        try
        {
            bool removed = false;
            var mainPath = GetSavePath(id);
            var bakPath = GetBackupSavePath(id);
            if (File.Exists(mainPath)) { File.Delete(mainPath); removed = true; }
            if (File.Exists(bakPath)) { File.Delete(bakPath); removed = true; }
            return removed;
        }
        catch { return false; }
    }

    public GameState? Load(string? profileId = null)
    {
        if (!_persistToDisk) return null;
        var settings = LoadSettings();
        var effectiveProfile = SanitizeProfileId(profileId ?? settings.SyncProfileId);
        var path = GetSavePath(effectiveProfile);
        var bakPath = GetBackupSavePath(effectiveProfile);
        var payload = TryReadPayload(path) ?? TryReadPayload(bakPath);
        if (payload == null) return null;

        var sysId = GalaxyMap.SystemById.ContainsKey(payload.CurrentSystemId) ? payload.CurrentSystemId : "helios_prime";
        var homeId = GalaxyMap.SystemById.ContainsKey(payload.HomeCitadelSystemId) ? payload.HomeCitadelSystemId : "helios_prime";
        var siteName = SanitizeSiteName(payload.CurrentSiteName);
        if (string.IsNullOrWhiteSpace(siteName) && GalaxyMap.SystemById.TryGetValue(sysId, out var sysDef))
            siteName = sysDef.StationName ?? "";

        settings.SyncProfileId = effectiveProfile;
        var s = new GameState
        {
            GameplayMode = payload.GameplayMode,
            Credits = payload.Credits,
            CurrentSystemId = sysId,
            HomeCitadelSystemId = homeId,
            CurrentSiteId = string.IsNullOrWhiteSpace(payload.CurrentSiteId) ? $"station_{sysId}" : payload.CurrentSiteId,
            CurrentSiteName = siteName,
            ActiveShipId = GameCatalog.ShipById.ContainsKey(payload.ActiveShipId) ? payload.ActiveShipId : "corvette_drifter",
            OwnedShipIds = payload.OwnedShipIds.Count > 0 ? payload.OwnedShipIds : new HashSet<string> { "corvette_drifter" },
            OwnedModuleIds = payload.OwnedModuleIds ?? new List<string>(),
            ShipFittings = payload.ShipFittings ?? new Dictionary<string, List<string>>(),
            DronesDeployed = payload.DronesDeployed,
            FlightMode = payload.FlightMode,
            ShipX = payload.ShipX,
            ShipY = payload.ShipY,
            ShipZ = payload.ShipZ,
            ShipYaw = payload.ShipYaw,
            OreHold = payload.OreHold ?? new(),
            MoonHold = payload.MoonHold ?? new(),
            LootHold = payload.LootHold ?? new(),
            HangarOres = payload.HangarOres ?? new(),
            HangarMinerals = payload.HangarMinerals ?? new(),
            HangarMoonOres = payload.HangarMoonOres ?? new(),
            HangarLoot = payload.HangarLoot ?? new(),
            StationHangars = payload.StationHangars ?? new(),
            ActiveFreighterHaul = payload.ActiveFreighterHaul,
            ActiveTrainings = payload.ActiveTrainings ?? new(),
            ManufacturingJobs = payload.ManufacturingJobs ?? new(),
            ScannedMoonIds = payload.ScannedMoonIds ?? new(),
            DiscoveredSiteIds = payload.DiscoveredSiteIds ?? new(),
            MoonExtractors = payload.MoonExtractors ?? new(),
            ConqueredSystems = payload.ConqueredSystems ?? new(),
            Contracts = payload.Contracts ?? new(),
            CompletedContractsCount = payload.CompletedContractsCount,
            PlayerPortraitId = payload.PlayerPortraitId,
            WingmanHired = payload.WingmanHired,
            WingmanGender = string.IsNullOrWhiteSpace(payload.WingmanGender) ? "Female" : payload.WingmanGender,
            WingmanName = string.IsNullOrWhiteSpace(payload.WingmanName) ? "Sera Vance" : payload.WingmanName,
            WingmanPortraitId = payload.WingmanPortraitId,
            WingmanLoyaltyRank = Math.Clamp(payload.WingmanLoyaltyRank, 1, 10),
            WingmanRunsCompleted = payload.WingmanRunsCompleted,
            WingmanRunStartCredits = payload.WingmanRunStartCredits,
            WingmanTotalPaidCr = payload.WingmanTotalPaidCr,
            HasSeenPoliceStandingJumpWarning = payload.HasSeenPoliceStandingJumpWarning,
            RegionStandings = payload.RegionStandings != null ? new Dictionary<string, int>(payload.RegionStandings) : new(),
            ContractStreak = payload.ContractStreak,
            AgentStanding = payload.AgentStanding,
            DockTradeOffers = payload.DockTradeOffers ?? new(),
            DockTradeSystemId = payload.DockTradeSystemId ?? "",
            DockTradeLastRefreshMs = payload.DockTradeLastRefreshMs,
            LeasedShips = payload.LeasedShips ?? new(),
            HiredForemen = payload.HiredForemen ?? new(),
            AfkMiningActive = payload.AfkMiningActive,
            FriendlyFireWarningAccepted = payload.FriendlyFireWarningAccepted,
            LastActiveAtMs = payload.LastActiveAtMs,
            Wealth = payload.Wealth ?? new(),
            SaveUpdatedAtMs = payload.SaveUpdatedAtMs,
            SyncRevision = payload.SyncRevision,
            InsuredShipIds = payload.InsuredShipIds ?? new(),
            AutoInsureShips = payload.AutoInsureShips,
            LastLoginBonusDate = payload.LastLoginBonusDate ?? "",
            LoginStreakDays = payload.LoginStreakDays,
            MiningTripsUntilAmbush = payload.MiningTripsUntilAmbush > 0 ? payload.MiningTripsUntilAmbush : 28,
            ClaimedVeteranRewardIds = payload.ClaimedVeteranRewardIds != null
                ? new HashSet<string>(payload.ClaimedVeteranRewardIds, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            UnlockedTrophyIds = payload.UnlockedTrophyIds != null
                ? new HashSet<string>(payload.UnlockedTrophyIds, StringComparer.OrdinalIgnoreCase)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            Settings = settings
        };

        foreach (var sk in Enum.GetValues<SkillType>())
        {
            s.SkillLevels[sk] = payload.SkillLevels != null && payload.SkillLevels.TryGetValue(sk, out var lvl)
                ? Math.Clamp(lvl, 1, 5)
                : 1;
        }

        if (!s.OwnedShipIds.Contains(s.ActiveShipId))
            s.OwnedShipIds.Add(s.ActiveShipId);

        return s;
    }

    public void Save(GameState s)
    {
        if (!_persistToDisk) return;
        try
        {
            Directory.CreateDirectory(AppDataDir);
            var profileId = SanitizeProfileId(s.Settings.SyncProfileId);
            s.Settings.SyncProfileId = profileId;
            var savePath = GetSavePath(profileId);
            var bakPath = GetBackupSavePath(profileId);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var payload = new SavePayload
            {
                GameplayMode = s.GameplayMode,
                Credits = s.Credits,
                CurrentSystemId = s.CurrentSystemId,
                HomeCitadelSystemId = s.HomeCitadelSystemId,
                CurrentSiteId = s.CurrentSiteId,
                CurrentSiteName = s.CurrentSiteName,
                ActiveShipId = s.ActiveShipId,
                OwnedShipIds = new HashSet<string>(s.OwnedShipIds),
                OwnedModuleIds = new List<string>(s.OwnedModuleIds),
                ShipFittings = new Dictionary<string, List<string>>(s.ShipFittings),
                DronesDeployed = s.DronesDeployed,
                FlightMode = s.FlightMode,
                ShipX = s.ShipX,
                ShipY = s.ShipY,
                ShipZ = s.ShipZ,
                ShipYaw = s.ShipYaw,
                OreHold = new Dictionary<OreType, int>(s.OreHold),
                MoonHold = new Dictionary<MoonOreType, int>(s.MoonHold),
                LootHold = new Dictionary<LootItemType, int>(s.LootHold),
                HangarOres = new Dictionary<OreType, int>(s.HangarOres),
                HangarMinerals = new Dictionary<MineralType, int>(s.HangarMinerals),
                HangarMoonOres = new Dictionary<MoonOreType, int>(s.HangarMoonOres),
                HangarLoot = new Dictionary<LootItemType, int>(s.HangarLoot),
                StationHangars = new Dictionary<string, StationHangarStorage>(s.StationHangars),
                ActiveFreighterHaul = s.ActiveFreighterHaul,
                SkillLevels = new Dictionary<SkillType, int>(s.SkillLevels),
                ActiveTrainings = new List<SkillTrainingState>(s.ActiveTrainings),
                ManufacturingJobs = new List<ManufacturingJob>(s.ManufacturingJobs),
                ScannedMoonIds = new HashSet<string>(s.ScannedMoonIds),
                DiscoveredSiteIds = new HashSet<string>(s.DiscoveredSiteIds),
                MoonExtractors = new Dictionary<string, MoonExtractorState>(s.MoonExtractors),
                ConqueredSystems = new Dictionary<string, ConqueredSystemState>(s.ConqueredSystems),
                Contracts = new List<AgentContract>(s.Contracts),
                CompletedContractsCount = s.CompletedContractsCount,
                PlayerPortraitId = s.PlayerPortraitId,
                WingmanHired = s.WingmanHired,
                WingmanGender = s.WingmanGender,
                WingmanName = s.WingmanName,
                WingmanPortraitId = s.WingmanPortraitId,
                WingmanLoyaltyRank = s.WingmanLoyaltyRank,
                WingmanRunsCompleted = s.WingmanRunsCompleted,
                WingmanRunStartCredits = s.WingmanRunStartCredits,
                WingmanTotalPaidCr = s.WingmanTotalPaidCr,
                HasSeenPoliceStandingJumpWarning = s.HasSeenPoliceStandingJumpWarning,
                RegionStandings = new Dictionary<string, int>(s.RegionStandings),
                ContractStreak = s.ContractStreak,
                AgentStanding = s.AgentStanding,
                DockTradeOffers = new List<NpcTradeOffer>(s.DockTradeOffers),
                DockTradeSystemId = s.DockTradeSystemId,
                DockTradeLastRefreshMs = s.DockTradeLastRefreshMs,
                LeasedShips = new Dictionary<string, ShipLeaseState>(s.LeasedShips),
                HiredForemen = new List<HiredForemanCrew>(s.HiredForemen),
                AfkMiningActive = s.AfkMiningActive,
                FriendlyFireWarningAccepted = s.FriendlyFireWarningAccepted,
                LastActiveAtMs = now,
                Wealth = s.Wealth,
                SaveUpdatedAtMs = s.SaveUpdatedAtMs > 0 ? s.SaveUpdatedAtMs : now,
                SyncRevision = s.SyncRevision,
                InsuredShipIds = new HashSet<string>(s.InsuredShipIds),
                AutoInsureShips = s.AutoInsureShips,
                LastLoginBonusDate = s.LastLoginBonusDate,
                LoginStreakDays = s.LoginStreakDays,
                MiningTripsUntilAmbush = s.MiningTripsUntilAmbush,
                ClaimedVeteranRewardIds = new HashSet<string>(s.ClaimedVeteranRewardIds, StringComparer.OrdinalIgnoreCase),
                UnlockedTrophyIds = new HashSet<string>(s.UnlockedTrophyIds, StringComparer.OrdinalIgnoreCase)
            };

            if (File.Exists(savePath))
                File.Copy(savePath, bakPath, overwrite: true);

            var tmp = savePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, JsonOpts));
            File.Move(tmp, savePath, overwrite: true);
            SaveSettings(s.Settings);
        }
        catch { }
    }

    private static SavePayload? TryReadPayload(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<SavePayload>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    // === Cross-Platform Cloud Sync JSON Serialization & Merge (Android-Compatible) ===

    public static JsonObject SerializeSyncJson(GameState state, bool includeSettings = false)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var root = new JsonObject
        {
            ["gameplayMode"] = ToSyncEnumName(state.GameplayMode),
            ["credits"] = state.Credits,
            ["currentSystemId"] = state.CurrentSystemId,
            ["homeCitadelSystemId"] = state.HomeCitadelSystemId,
            ["currentSiteId"] = state.CurrentSiteId,
            ["currentSiteName"] = state.CurrentSiteName,
            ["flightMode"] = ToSyncEnumName(state.FlightMode),
            ["shipX"] = (double)state.ShipX,
            ["shipY"] = (double)state.ShipY,
            ["shipZ"] = (double)state.ShipZ,
            ["shipYaw"] = (double)state.ShipYaw,
            ["dronesDeployed"] = state.DronesDeployed,
            ["afkMiningActive"] = state.AfkMiningActive,
            ["friendlyFireWarningAccepted"] = state.FriendlyFireWarningAccepted,
            ["lastActiveAtMs"] = state.LastActiveAtMs > 0 ? state.LastActiveAtMs : now,
            ["activeShipId"] = state.ActiveShipId,
            ["ownedShipIds"] = ToStringArray(state.OwnedShipIds),
            ["insuredShipIds"] = ToStringArray(state.InsuredShipIds),
            ["autoInsureShips"] = state.AutoInsureShips,
            ["ownedModuleIds"] = ToStringArray(state.OwnedModuleIds),
            ["saveUpdatedAtMs"] = state.SaveUpdatedAtMs > 0 ? state.SaveUpdatedAtMs : now,
            ["syncRevision"] = state.SyncRevision,
            ["lastLoginBonusDate"] = state.LastLoginBonusDate,
            ["loginStreakDays"] = state.LoginStreakDays,
            ["miningTripsUntilAmbush"] = state.MiningTripsUntilAmbush,
            ["playerPortraitId"] = state.PlayerPortraitId,
            ["wingmanHired"] = state.WingmanHired,
            ["wingmanGender"] = state.WingmanGender,
            ["wingmanName"] = state.WingmanName,
            ["wingmanPortraitId"] = state.WingmanPortraitId,
            ["wingmanLoyaltyRank"] = state.WingmanLoyaltyRank,
            ["wingmanRunsCompleted"] = state.WingmanRunsCompleted,
            ["wingmanRunStartCredits"] = state.WingmanRunStartCredits,
            ["wingmanTotalPaidCr"] = state.WingmanTotalPaidCr,
            ["hasSeenPoliceStandingJumpWarning"] = state.HasSeenPoliceStandingJumpWarning,
            ["completedContractsCount"] = state.CompletedContractsCount,
            ["contractStreak"] = state.ContractStreak,
            ["agentStanding"] = (double)state.AgentStanding,
            ["claimedVeteranRewardIds"] = ToStringArray(state.ClaimedVeteranRewardIds),
            ["unlockedTrophyIds"] = ToStringArray(state.UnlockedTrophyIds)
        };

        var regionObj = new JsonObject();
        foreach (var (reg, val) in state.RegionStandings)
            regionObj[reg] = val;
        root["regionStandings"] = regionObj;

        var contractsArr = new JsonArray();
        foreach (var c in state.Contracts)
        {
            var cObj = new JsonObject
            {
                ["id"] = c.Id,
                ["title"] = c.Title,
                ["description"] = c.Description,
                ["type"] = c.Type.ToString(),
                ["tier"] = c.Tier,
                ["targetAmount"] = c.TargetAmount,
                ["currentAmount"] = c.CurrentAmount,
                ["rewardCr"] = c.RewardCr,
                ["bonusMineralQty"] = c.BonusMineralQty,
                ["skillBoostSeconds"] = c.SkillBoostSeconds,
                ["standingGain"] = (double)c.StandingGain,
                ["accepted"] = c.Accepted
            };
            if (c.BonusMineral.HasValue)
                cObj["bonusMineral"] = c.BonusMineral.Value.ToString();
            contractsArr.Add(cObj);
        }
        root["contracts"] = contractsArr;

        var leasedArr = new JsonArray();
        foreach (var ls in state.LeasedShips.Values)
        {
            leasedArr.Add(new JsonObject
            {
                ["shipId"] = ls.ShipId,
                ["lesseeName"] = ls.LesseeName,
                ["startedAtMs"] = ls.StartedAtMs,
                ["endsAtMs"] = ls.EndsAtMs,
                ["ratePerHourCr"] = ls.RatePerHourCr,
                ["accruedCr"] = ls.AccruedCr,
                ["lastTickMs"] = ls.LastTickMs
            });
        }
        root["leasedShips"] = leasedArr;

        var foremenArr = new JsonArray();
        foreach (var fm in state.HiredForemen)
        {
            foremenArr.Add(new JsonObject
            {
                ["id"] = fm.Id,
                ["tierId"] = fm.TierId,
                ["foremanName"] = fm.ForemanName,
                ["crewTitle"] = fm.CrewTitle,
                ["systemId"] = fm.SystemId,
                ["targetOre"] = ToSyncEnumName(fm.TargetOre),
                ["active"] = fm.Active,
                ["unitsPerMinute"] = fm.UnitsPerMinute,
                ["upkeepPerMinuteCr"] = fm.UpkeepPerMinuteCr,
                ["totalUnitsMined"] = fm.TotalUnitsMined,
                ["lastTickMs"] = fm.LastTickMs,
                ["partialUnitCarry"] = fm.PartialUnitCarry
            });
        }
        root["hiredForemen"] = foremenArr;

        var fittingsObj = new JsonObject();
        foreach (var (shipId, mods) in state.ShipFittings)
            fittingsObj[shipId] = ToStringArray(mods);
        root["shipFittings"] = fittingsObj;

        root["oreHold"] = EnumMapToJson(state.OreHold);
        root["moonHold"] = EnumMapToJson(state.MoonHold);
        root["lootHold"] = EnumMapToJson(state.LootHold);
        root["hangarOres"] = EnumMapToJson(state.HangarOres);
        root["hangarMinerals"] = EnumMapToJson(state.HangarMinerals);
        root["hangarMoonOres"] = EnumMapToJson(state.HangarMoonOres);
        root["hangarLoot"] = EnumMapToJson(state.HangarLoot);
        root["skillLevels"] = EnumMapToJson(state.SkillLevels);

        var trainingsArr = new JsonArray();
        foreach (var tr in state.ActiveTrainings)
        {
            trainingsArr.Add(new JsonObject
            {
                ["skill"] = ToSyncEnumName(tr.Skill),
                ["targetLevel"] = tr.TargetLevel,
                ["endsAtMs"] = tr.EndsAtMs
            });
        }
        root["activeTrainings"] = trainingsArr;
        if (state.ActiveTrainings.Count > 0)
        {
            var first = state.ActiveTrainings[0];
            root["activeTraining"] = new JsonObject
            {
                ["skill"] = ToSyncEnumName(first.Skill),
                ["targetLevel"] = first.TargetLevel,
                ["endsAtMs"] = first.EndsAtMs
            };
        }

        var jobsArr = new JsonArray();
        foreach (var job in state.ManufacturingJobs)
        {
            jobsArr.Add(new JsonObject
            {
                ["id"] = job.Id,
                ["recipeId"] = job.RecipeId,
                ["quantity"] = job.Quantity,
                ["startedAtMs"] = job.StartedAtMs,
                ["endsAtMs"] = job.EndsAtMs,
                ["completed"] = job.Completed
            });
        }
        root["manufacturingJobs"] = jobsArr;
        root["scannedMoonIds"] = ToStringArray(state.ScannedMoonIds);
        root["discoveredSiteIds"] = ToStringArray(state.DiscoveredSiteIds);

        var moonArr = new JsonArray();
        foreach (var ex in state.MoonExtractors.Values)
        {
            moonArr.Add(new JsonObject
            {
                ["moonId"] = ex.MoonId,
                ["systemId"] = ex.SystemId,
                ["moonName"] = ex.MoonName,
                ["oreType"] = ToSyncEnumName(ex.OreType),
                ["richness"] = (double)ex.Richness,
                ["level"] = ex.Level,
                ["storedUnits"] = ex.StoredUnits,
                ["maxStorageUnits"] = ex.MaxStorageUnits,
                ["lastTickMs"] = ex.LastTickMs
            });
        }
        root["moonExtractors"] = moonArr;

        var sovArr = new JsonArray();
        foreach (var cs in state.ConqueredSystems.Values)
        {
            sovArr.Add(new JsonObject
            {
                ["systemId"] = cs.SystemId,
                ["hasOutpost"] = cs.HasOutpost,
                ["oreUpgradeLevel"] = cs.OreUpgradeLevel,
                ["anomalyUpgradeLevel"] = cs.AnomalyUpgradeLevel,
                ["defenseLevel"] = cs.DefenseLevel,
                ["lastTaxMs"] = cs.LastTaxMs
            });
        }
        root["conqueredSystems"] = sovArr;
        root["hasWonGame"] = state.HasWonGame;

        root["wealth"] = new JsonObject
        {
            ["lifetimeMiningCr"] = state.Wealth.LifetimeMiningCr,
            ["lifetimeRattingCr"] = state.Wealth.LifetimeRattingCr,
            ["lifetimeMoonCr"] = state.Wealth.LifetimeMoonCr,
            ["lifetimeStashCr"] = state.Wealth.LifetimeStashCr,
            ["lifetimeConquestCr"] = state.Wealth.LifetimeConquestCr,
            ["lifetimeIndustryCr"] = state.Wealth.LifetimeIndustryCr,
            ["totalOreMinedM3"] = state.Wealth.TotalOreMinedM3,
            ["totalRatsDestroyed"] = state.Wealth.TotalRatsDestroyed,
            ["totalStashesCracked"] = state.Wealth.TotalStashesCracked,
            ["totalLootDrops"] = state.Wealth.TotalLootDrops
        };

        if (includeSettings)
        {
            root["settings"] = new JsonObject
            {
                ["hudScale"] = (double)state.Settings.HudScale,
                ["autoMineNext"] = state.Settings.AutoMineNext,
                ["orbitRangeKm"] = (double)state.Settings.OrbitRangeKm,
                ["syncServerUrl"] = state.Settings.SyncServerUrl,
                ["syncProfileId"] = state.Settings.SyncProfileId,
                ["syncKey"] = state.Settings.SyncKey,
                ["autoSyncEnabled"] = state.Settings.AutoSyncEnabled,
                ["deviceId"] = state.Settings.DeviceId
            };
        }

        return root;
    }

    public static GameState? DeserializeSyncJson(JsonObject root)
    {
        try
        {
            var ownedShips = new HashSet<string>();
            if (root["ownedShipIds"] is JsonArray shipsArr)
            {
                foreach (var n in shipsArr)
                {
                    var id = n?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id)) ownedShips.Add(id);
                }
            }
            if (ownedShips.Count == 0) ownedShips.Add("corvette_drifter");

            var ownedMods = new List<string>();
            if (root["ownedModuleIds"] is JsonArray modsArr)
            {
                foreach (var n in modsArr)
                {
                    var id = n?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id)) ownedMods.Add(id);
                }
            }

            var fittings = new Dictionary<string, List<string>>();
            if (root["shipFittings"] is JsonObject fitObj)
            {
                foreach (var kv in fitObj)
                {
                    if (kv.Value is not JsonArray arr) continue;
                    var list = new List<string>();
                    foreach (var item in arr)
                    {
                        var mid = item?.GetValue<string>();
                        if (!string.IsNullOrWhiteSpace(mid)) list.Add(mid);
                    }
                    fittings[kv.Key] = list;
                }
            }

            var skills = Enum.GetValues<SkillType>().ToDictionary(s => s, _ => 1);
            if (root["skillLevels"] is JsonObject skillObj)
            {
                foreach (var kv in skillObj)
                {
                    var st = ParseEnumNormalized<SkillType>(kv.Key);
                    if (st.HasValue)
                        skills[st.Value] = Math.Clamp(GetInt(kv.Value, 1), 1, 5);
                }
            }

            var trainings = new List<SkillTrainingState>();
            if (root["activeTrainings"] is JsonArray trArr)
            {
                foreach (var item in trArr)
                {
                    if (item is not JsonObject o) continue;
                    var st = ParseEnumNormalized<SkillType>(GetString(o["skill"]));
                    if (!st.HasValue) continue;
                    trainings.Add(new SkillTrainingState
                    {
                        Skill = st.Value,
                        TargetLevel = Math.Clamp(GetInt(o["targetLevel"], 1), 1, 5),
                        EndsAtMs = GetLong(o["endsAtMs"])
                    });
                }
            }
            else if (root["activeTraining"] is JsonObject singleTr)
            {
                var st = ParseEnumNormalized<SkillType>(GetString(singleTr["skill"]));
                if (st.HasValue)
                {
                    trainings.Add(new SkillTrainingState
                    {
                        Skill = st.Value,
                        TargetLevel = Math.Clamp(GetInt(singleTr["targetLevel"], 1), 1, 5),
                        EndsAtMs = GetLong(singleTr["endsAtMs"])
                    });
                }
            }

            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var mfgJobs = new List<ManufacturingJob>();
            if (root["manufacturingJobs"] is JsonArray jobsArr)
            {
                int idx = 0;
                foreach (var item in jobsArr)
                {
                    if (item is not JsonObject o) { idx++; continue; }
                    var recipeId = GetString(o["recipeId"]);
                    if (!ResourceCatalog.RecipeById.ContainsKey(recipeId)) { idx++; continue; }
                    mfgJobs.Add(new ManufacturingJob
                    {
                        Id = GetString(o["id"], $"job_{idx}"),
                        RecipeId = recipeId,
                        Quantity = Math.Max(1, GetInt(o["quantity"], 1)),
                        StartedAtMs = GetLong(o["startedAtMs"], now),
                        EndsAtMs = GetLong(o["endsAtMs"], now),
                        Completed = GetBool(o["completed"])
                    });
                    idx++;
                }
            }

            var scannedMoons = new HashSet<string>();
            if (root["scannedMoonIds"] is JsonArray scannedArr)
            {
                foreach (var item in scannedArr)
                {
                    var id = item?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id)) scannedMoons.Add(id);
                }
            }
            var discoveredSites = new HashSet<string>();
            if (root["discoveredSiteIds"] is JsonArray discArr)
            {
                foreach (var item in discArr)
                {
                    var id = item?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(id)) discoveredSites.Add(id);
                }
            }

            var extractors = new Dictionary<string, MoonExtractorState>();
            void ReadExtractorObj(JsonObject o, string? fallbackId = null)
            {
                var ore = ParseMoonOreType(GetString(o["oreType"]));
                if (!ore.HasValue) return;
                var moonId = GetString(o["moonId"], fallbackId ?? "");
                if (string.IsNullOrWhiteSpace(moonId)) return;
                extractors[moonId] = new MoonExtractorState
                {
                    MoonId = moonId,
                    SystemId = GetString(o["systemId"]),
                    MoonName = GetString(o["moonName"]),
                    OreType = ore.Value,
                    Richness = GetFloat(o["richness"], 1.0f),
                    Level = Math.Max(1, GetInt(o["level"], 1)),
                    StoredUnits = Math.Max(0, GetInt(o["storedUnits"])),
                    MaxStorageUnits = Math.Max(1, GetInt(o["maxStorageUnits"], 250)),
                    LastTickMs = GetLong(o["lastTickMs"], now)
                };
            }
            if (root["moonExtractors"] is JsonArray extArr)
            {
                foreach (var item in extArr)
                    if (item is JsonObject o) ReadExtractorObj(o);
            }
            else if (root["moonExtractors"] is JsonObject extObj)
            {
                foreach (var kv in extObj)
                    if (kv.Value is JsonObject o) ReadExtractorObj(o, kv.Key);
            }

            var conquered = new Dictionary<string, ConqueredSystemState>();
            void ReadConqObj(JsonObject o, string? fallbackId = null)
            {
                var systemId = GetString(o["systemId"], fallbackId ?? "");
                if (string.IsNullOrWhiteSpace(systemId)) return;
                conquered[systemId] = new ConqueredSystemState
                {
                    SystemId = systemId,
                    HasOutpost = GetBool(o["hasOutpost"]),
                    OreUpgradeLevel = Math.Max(0, GetInt(o["oreUpgradeLevel"])),
                    AnomalyUpgradeLevel = Math.Max(0, GetInt(o["anomalyUpgradeLevel"])),
                    DefenseLevel = Math.Max(0, GetInt(o["defenseLevel"])),
                    LastTaxMs = GetLong(o["lastTaxMs"], now)
                };
            }
            if (root["conqueredSystems"] is JsonArray conqArr)
            {
                foreach (var item in conqArr)
                    if (item is JsonObject o) ReadConqObj(o);
            }
            else if (root["conqueredSystems"] is JsonObject conqObj)
            {
                foreach (var kv in conqObj)
                    if (kv.Value is JsonObject o) ReadConqObj(o, kv.Key);
            }

            var wealth = new WealthStats { SessionStartMs = now };
            if (root["wealth"] is JsonObject wObj)
            {
                wealth.LifetimeMiningCr = GetLong(wObj["lifetimeMiningCr"]);
                wealth.LifetimeRattingCr = GetLong(wObj["lifetimeRattingCr"]);
                wealth.LifetimeMoonCr = GetLong(wObj["lifetimeMoonCr"]);
                wealth.LifetimeStashCr = GetLong(wObj["lifetimeStashCr"]);
                wealth.LifetimeConquestCr = GetLong(wObj["lifetimeConquestCr"]);
                wealth.LifetimeIndustryCr = GetLong(wObj["lifetimeIndustryCr"]);
                wealth.TotalOreMinedM3 = GetDouble(wObj["totalOreMinedM3"]);
                wealth.TotalRatsDestroyed = GetInt(wObj["totalRatsDestroyed"]);
                wealth.TotalStashesCracked = GetInt(wObj["totalStashesCracked"]);
                wealth.TotalLootDrops = GetInt(wObj["totalLootDrops"]);
            }

            var rawSysId = GetString(root["currentSystemId"], "helios_prime");
            var sysId = GalaxyMap.SystemById.ContainsKey(rawSysId) ? rawSysId : "helios_prime";
            var rawHomeId = GetString(root["homeCitadelSystemId"], "helios_prime");
            var homeId = GalaxyMap.SystemById.ContainsKey(rawHomeId) ? rawHomeId : "helios_prime";
            var rawShipId = GetString(root["activeShipId"], "corvette_drifter");
            var activeShipId = GameCatalog.ShipById.ContainsKey(rawShipId) ? rawShipId : "corvette_drifter";

            var siteId = GetString(root["currentSiteId"]);
            if (string.IsNullOrWhiteSpace(siteId)) siteId = $"station_{sysId}";
            var siteName = SanitizeSiteName(GetString(root["currentSiteName"]));
            if (string.IsNullOrWhiteSpace(siteName) && GalaxyMap.SystemById.TryGetValue(sysId, out var sysDef))
                siteName = sysDef.StationName ?? "";

            var flightMode = ParseEnumNormalized<FlightMode>(GetString(root["flightMode"])) ?? FlightMode.Idle;

            if (!ownedShips.Contains(activeShipId))
                ownedShips.Add(activeShipId);

            var mode = ParseEnumNormalized<GameplayMode>(GetString(root["gameplayMode"])) ?? GameplayMode.Normal;

            var regionStandings = new Dictionary<string, int>();
            if (root["regionStandings"] is JsonObject regObj)
            {
                foreach (var kv in regObj)
                    regionStandings[kv.Key] = GetInt(kv.Value);
            }

            var leasedShips = new Dictionary<string, ShipLeaseState>();
            if (root["leasedShips"] is JsonArray leaseArr)
            {
                foreach (var item in leaseArr)
                {
                    if (item is not JsonObject o) continue;
                    var shipId = GetString(o["shipId"]);
                    if (string.IsNullOrWhiteSpace(shipId)) continue;
                    leasedShips[shipId] = new ShipLeaseState
                    {
                        ShipId = shipId,
                        LesseeName = GetString(o["lesseeName"]),
                        StartedAtMs = GetLong(o["startedAtMs"]),
                        EndsAtMs = GetLong(o["endsAtMs"]),
                        RatePerHourCr = GetLong(o["ratePerHourCr"]),
                        AccruedCr = GetLong(o["accruedCr"]),
                        LastTickMs = GetLong(o["lastTickMs"], now)
                    };
                }
            }

            var hiredForemen = new List<HiredForemanCrew>();
            if (root["hiredForemen"] is JsonArray fmArr)
            {
                foreach (var item in fmArr)
                {
                    if (item is not JsonObject o) continue;
                    var id = GetString(o["id"]);
                    var tierId = GetString(o["tierId"]);
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(tierId)) continue;
                    hiredForemen.Add(new HiredForemanCrew
                    {
                        Id = id,
                        TierId = tierId,
                        ForemanName = GetString(o["foremanName"]),
                        CrewTitle = GetString(o["crewTitle"]),
                        SystemId = GetString(o["systemId"], "helios_prime"),
                        TargetOre = ParseOreType(GetString(o["targetOre"])) ?? OreType.Veldite,
                        Active = GetBool(o["active"], true),
                        UnitsPerMinute = Math.Max(1, GetInt(o["unitsPerMinute"], 180)),
                        UpkeepPerMinuteCr = Math.Max(0, GetLong(o["upkeepPerMinuteCr"], 15_000L)),
                        TotalUnitsMined = Math.Max(0, GetLong(o["totalUnitsMined"])),
                        LastTickMs = GetLong(o["lastTickMs"], now),
                        PartialUnitCarry = GetDouble(o["partialUnitCarry"])
                    });
                }
            }

            return new GameState
            {
                GameplayMode = mode,
                Credits = GetLong(root["credits"], 5_000L),
                CurrentSystemId = sysId,
                HomeCitadelSystemId = homeId,
                CurrentSiteId = siteId,
                CurrentSiteName = siteName,
                FlightMode = flightMode,
                ShipX = GetFloat(root["shipX"]),
                ShipY = GetFloat(root["shipY"]),
                ShipZ = GetFloat(root["shipZ"], 4.5f),
                ShipYaw = GetFloat(root["shipYaw"]),
                DronesDeployed = GetBool(root["dronesDeployed"], true),
                AfkMiningActive = GetBool(root["afkMiningActive"]),
                FriendlyFireWarningAccepted = GetBool(root["friendlyFireWarningAccepted"]),
                LastActiveAtMs = GetLong(root["lastActiveAtMs"], GetLong(root["saveUpdatedAtMs"])),
                ActiveShipId = activeShipId,
                OwnedShipIds = ownedShips,
                InsuredShipIds = ReadStringSet(root["insuredShipIds"]),
                AutoInsureShips = GetBool(root["autoInsureShips"], true),
                OwnedModuleIds = ownedMods,
                ShipFittings = fittings,
                OreHold = JsonToEnumMap(root["oreHold"] as JsonObject, ParseOreType),
                MoonHold = JsonToEnumMap(root["moonHold"] as JsonObject, ParseMoonOreType),
                LootHold = JsonToEnumMap(root["lootHold"] as JsonObject, s => ParseEnumNormalized<LootItemType>(s)),
                HangarOres = JsonToEnumMap(root["hangarOres"] as JsonObject, ParseOreType),
                HangarMinerals = JsonToEnumMap(root["hangarMinerals"] as JsonObject, ParseMineralType),
                HangarMoonOres = JsonToEnumMap(root["hangarMoonOres"] as JsonObject, ParseMoonOreType),
                HangarLoot = JsonToEnumMap(root["hangarLoot"] as JsonObject, s => ParseEnumNormalized<LootItemType>(s)),
                SkillLevels = skills,
                ActiveTrainings = trainings,
                ManufacturingJobs = mfgJobs,
                ScannedMoonIds = scannedMoons,
                DiscoveredSiteIds = discoveredSites,
                MoonExtractors = extractors,
                ConqueredSystems = conquered,
                Wealth = wealth,
                HasWonGame = GetBool(root["hasWonGame"]),
                SaveUpdatedAtMs = GetLong(root["saveUpdatedAtMs"]),
                SyncRevision = GetInt(root["syncRevision"]),
                LastLoginBonusDate = GetString(root["lastLoginBonusDate"]),
                LoginStreakDays = GetInt(root["loginStreakDays"]),
                MiningTripsUntilAmbush = GetInt(root["miningTripsUntilAmbush"], 28),
                PlayerPortraitId = Math.Clamp(GetInt(root["playerPortraitId"]), 0, 7),
                WingmanHired = GetBool(root["wingmanHired"]),
                WingmanGender = GetString(root["wingmanGender"], "Female"),
                WingmanName = GetString(root["wingmanName"], "Sera Vance"),
                WingmanPortraitId = Math.Clamp(GetInt(root["wingmanPortraitId"], 4), 0, 7),
                WingmanLoyaltyRank = Math.Clamp(GetInt(root["wingmanLoyaltyRank"], 1), 1, 10),
                WingmanRunsCompleted = GetInt(root["wingmanRunsCompleted"]),
                WingmanRunStartCredits = GetLong(root["wingmanRunStartCredits"]),
                WingmanTotalPaidCr = GetLong(root["wingmanTotalPaidCr"]),
                HasSeenPoliceStandingJumpWarning = GetBool(root["hasSeenPoliceStandingJumpWarning"]),
                RegionStandings = regionStandings,
                Contracts = ReadContracts(root["contracts"]),
                CompletedContractsCount = GetInt(root["completedContractsCount"]),
                ContractStreak = GetInt(root["contractStreak"]),
                AgentStanding = GetFloat(root["agentStanding"]),
                LeasedShips = leasedShips,
                HiredForemen = hiredForemen,
                ClaimedVeteranRewardIds = new HashSet<string>(ReadStringSet(root["claimedVeteranRewardIds"]), StringComparer.OrdinalIgnoreCase),
                UnlockedTrophyIds = new HashSet<string>(ReadStringSet(root["unlockedTrophyIds"]), StringComparer.OrdinalIgnoreCase)
            };
        }
        catch
        {
            return null;
        }
    }

    private static List<AgentContract> ReadContracts(JsonNode? node)
    {
        var list = new List<AgentContract>();
        if (node is not JsonArray arr) return list;
        foreach (var item in arr)
        {
            if (item is not JsonObject obj) continue;
            var id = GetString(obj["id"]);
            if (string.IsNullOrWhiteSpace(id)) continue;
            var typeStr = GetString(obj["type"]);
            var cType = ParseEnumNormalized<ContractType>(typeStr) ?? ContractType.MiningQuota;
            MineralType? bonusMin = null;
            var bmStr = GetString(obj["bonusMineral"]);
            if (!string.IsNullOrWhiteSpace(bmStr))
                bonusMin = ParseEnumNormalized<MineralType>(bmStr);
            list.Add(new AgentContract
            {
                Id = id,
                Title = GetString(obj["title"]),
                Description = GetString(obj["description"]),
                Type = cType,
                Tier = Math.Clamp(GetInt(obj["tier"], 1), 1, 3),
                TargetAmount = Math.Max(1, GetInt(obj["targetAmount"], 1)),
                CurrentAmount = Math.Max(0, GetInt(obj["currentAmount"])),
                RewardCr = GetLong(obj["rewardCr"]),
                BonusMineral = bonusMin,
                BonusMineralQty = Math.Max(0, GetInt(obj["bonusMineralQty"])),
                SkillBoostSeconds = Math.Max(0, GetInt(obj["skillBoostSeconds"])),
                StandingGain = GetFloat(obj["standingGain"], 0.25f),
                Accepted = GetBool(obj["accepted"])
            });
        }
        return list;
    }

    public static GameState MergeStates(GameState a, GameState b)
    {
        var primary = b.SyncRevision != a.SyncRevision
            ? (b.SyncRevision > a.SyncRevision ? b : a)
            : (b.SaveUpdatedAtMs >= a.SaveUpdatedAtMs ? b : a);
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        var merged = new GameState
        {
            GameplayMode = primary.GameplayMode,
            Credits = Math.Max(a.Credits, b.Credits),
            CurrentSystemId = primary.CurrentSystemId,
            HomeCitadelSystemId = primary.HomeCitadelSystemId,
            CurrentSiteId = primary.CurrentSiteId,
            CurrentSiteName = primary.CurrentSiteName,
            ActiveShipId = primary.ActiveShipId,
            DronesDeployed = primary.DronesDeployed,
            FlightMode = primary.FlightMode,
            ShipX = primary.ShipX,
            ShipY = primary.ShipY,
            ShipZ = primary.ShipZ,
            ShipYaw = primary.ShipYaw,
            AfkMiningActive = primary.AfkMiningActive,
            FriendlyFireWarningAccepted = a.FriendlyFireWarningAccepted || b.FriendlyFireWarningAccepted,
            OwnedShipIds = a.OwnedShipIds.Union(b.OwnedShipIds).ToHashSet(),
            InsuredShipIds = a.InsuredShipIds.Union(b.InsuredShipIds).ToHashSet(),
            OwnedModuleIds = MergeModuleBag(a.OwnedModuleIds, b.OwnedModuleIds),
            LastLoginBonusDate = string.CompareOrdinal(a.LastLoginBonusDate, b.LastLoginBonusDate) >= 0 ? a.LastLoginBonusDate : b.LastLoginBonusDate,
            LoginStreakDays = Math.Max(a.LoginStreakDays, b.LoginStreakDays),
            MiningTripsUntilAmbush = Math.Clamp(primary.MiningTripsUntilAmbush, 1, 50),
            OreHold = MergeMapMax(a.OreHold, b.OreHold),
            MoonHold = MergeMapMax(a.MoonHold, b.MoonHold),
            LootHold = MergeMapMax(a.LootHold, b.LootHold),
            HangarOres = MergeMapMax(a.HangarOres, b.HangarOres),
            HangarMinerals = MergeMapMax(a.HangarMinerals, b.HangarMinerals),
            HangarMoonOres = MergeMapMax(a.HangarMoonOres, b.HangarMoonOres),
            HangarLoot = MergeMapMax(a.HangarLoot, b.HangarLoot),
            ScannedMoonIds = a.ScannedMoonIds.Union(b.ScannedMoonIds).ToHashSet(),
            DiscoveredSiteIds = a.DiscoveredSiteIds.Union(b.DiscoveredSiteIds).ToHashSet(),
            Contracts = primary.Contracts.Count > 0 ? primary.Contracts : a.Contracts,
            CompletedContractsCount = Math.Max(a.CompletedContractsCount, b.CompletedContractsCount),
            PlayerPortraitId = primary.PlayerPortraitId != 0 ? primary.PlayerPortraitId : (a.PlayerPortraitId != 0 ? a.PlayerPortraitId : b.PlayerPortraitId),
            WingmanHired = primary.WingmanHired || a.WingmanHired || b.WingmanHired,
            WingmanGender = primary.WingmanGender,
            WingmanName = primary.WingmanName,
            WingmanPortraitId = primary.WingmanPortraitId,
            ClaimedVeteranRewardIds = new HashSet<string>(a.ClaimedVeteranRewardIds.Union(b.ClaimedVeteranRewardIds, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase),
            UnlockedTrophyIds = new HashSet<string>(a.UnlockedTrophyIds.Union(b.UnlockedTrophyIds, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase),
            WingmanLoyaltyRank = Math.Max(a.WingmanLoyaltyRank, b.WingmanLoyaltyRank),
            WingmanRunsCompleted = Math.Max(a.WingmanRunsCompleted, b.WingmanRunsCompleted),
            WingmanRunStartCredits = primary.WingmanRunStartCredits,
            WingmanTotalPaidCr = Math.Max(a.WingmanTotalPaidCr, b.WingmanTotalPaidCr),
            HasSeenPoliceStandingJumpWarning = a.HasSeenPoliceStandingJumpWarning || b.HasSeenPoliceStandingJumpWarning,
            RegionStandings = new Dictionary<string, int>(primary.RegionStandings),
            ContractStreak = Math.Max(a.ContractStreak, b.ContractStreak),
            AgentStanding = Math.Max(a.AgentStanding, b.AgentStanding),
            DockTradeOffers = primary.DockTradeOffers.Count > 0 ? primary.DockTradeOffers : a.DockTradeOffers,
            DockTradeSystemId = !string.IsNullOrEmpty(primary.DockTradeSystemId) ? primary.DockTradeSystemId : a.DockTradeSystemId,
            DockTradeLastRefreshMs = Math.Max(a.DockTradeLastRefreshMs, b.DockTradeLastRefreshMs),
            LeasedShips = primary.LeasedShips.Count > 0 ? primary.LeasedShips : a.LeasedShips,
            HiredForemen = primary.HiredForemen.Count > 0 ? primary.HiredForemen : a.HiredForemen,
            Settings = a.Settings,
            SaveUpdatedAtMs = Math.Max(Math.Max(a.SaveUpdatedAtMs, b.SaveUpdatedAtMs), now),
            SyncRevision = Math.Max(a.SyncRevision, b.SyncRevision),
            LastActiveAtMs = Math.Max(Math.Max(a.LastActiveAtMs, b.LastActiveAtMs), now)
        };

        foreach (var shipId in a.ShipFittings.Keys.Union(b.ShipFittings.Keys))
        {
            if (b.ShipFittings.TryGetValue(shipId, out var bFit))
                merged.ShipFittings[shipId] = new List<string>(bFit);
            else if (a.ShipFittings.TryGetValue(shipId, out var aFit))
                merged.ShipFittings[shipId] = new List<string>(aFit);
        }

        foreach (var sk in Enum.GetValues<SkillType>())
        {
            int la = a.SkillLevels.GetValueOrDefault(sk, 1);
            int lb = b.SkillLevels.GetValueOrDefault(sk, 1);
            merged.SkillLevels[sk] = Math.Clamp(Math.Max(la, lb), 1, 5);
        }

        merged.ActiveTrainings = a.ActiveTrainings
            .Concat(b.ActiveTrainings)
            .Where(t => t.EndsAtMs > now)
            .GroupBy(t => t.Skill)
            .Select(g => g.OrderByDescending(t => t.EndsAtMs).First())
            .ToList();

        merged.ManufacturingJobs = a.ManufacturingJobs
            .Concat(b.ManufacturingJobs)
            .GroupBy(j => j.Id)
            .Select(g => g.First())
            .ToList();

        foreach (var moonId in a.MoonExtractors.Keys.Union(b.MoonExtractors.Keys))
        {
            var hasA = a.MoonExtractors.TryGetValue(moonId, out var exA);
            var hasB = b.MoonExtractors.TryGetValue(moonId, out var exB);
            if (hasA && hasB && exA != null && exB != null)
            {
                merged.MoonExtractors[moonId] = new MoonExtractorState
                {
                    MoonId = moonId,
                    SystemId = exB.SystemId.Length > 0 ? exB.SystemId : exA.SystemId,
                    MoonName = exB.MoonName.Length > 0 ? exB.MoonName : exA.MoonName,
                    OreType = exA.OreType,
                    Richness = Math.Max(exA.Richness, exB.Richness),
                    Level = Math.Max(exA.Level, exB.Level),
                    StoredUnits = Math.Max(exA.StoredUnits, exB.StoredUnits),
                    MaxStorageUnits = Math.Max(exA.MaxStorageUnits, exB.MaxStorageUnits),
                    LastTickMs = Math.Max(exA.LastTickMs, exB.LastTickMs)
                };
            }
            else if (hasB && exB != null) merged.MoonExtractors[moonId] = exB;
            else if (hasA && exA != null) merged.MoonExtractors[moonId] = exA;
        }

        foreach (var sysId in a.ConqueredSystems.Keys.Union(b.ConqueredSystems.Keys))
        {
            var hasA = a.ConqueredSystems.TryGetValue(sysId, out var csA);
            var hasB = b.ConqueredSystems.TryGetValue(sysId, out var csB);
            if (hasA && hasB && csA != null && csB != null)
            {
                merged.ConqueredSystems[sysId] = new ConqueredSystemState
                {
                    SystemId = sysId,
                    HasOutpost = csA.HasOutpost || csB.HasOutpost,
                    OreUpgradeLevel = Math.Max(csA.OreUpgradeLevel, csB.OreUpgradeLevel),
                    AnomalyUpgradeLevel = Math.Max(csA.AnomalyUpgradeLevel, csB.AnomalyUpgradeLevel),
                    DefenseLevel = Math.Max(csA.DefenseLevel, csB.DefenseLevel),
                    LastTaxMs = Math.Max(csA.LastTaxMs, csB.LastTaxMs)
                };
            }
            else if (hasB && csB != null) merged.ConqueredSystems[sysId] = csB;
            else if (hasA && csA != null) merged.ConqueredSystems[sysId] = csA;
        }

        merged.Wealth = new WealthStats
        {
            LifetimeMiningCr = Math.Max(a.Wealth.LifetimeMiningCr, b.Wealth.LifetimeMiningCr),
            LifetimeRattingCr = Math.Max(a.Wealth.LifetimeRattingCr, b.Wealth.LifetimeRattingCr),
            LifetimeMoonCr = Math.Max(a.Wealth.LifetimeMoonCr, b.Wealth.LifetimeMoonCr),
            LifetimeStashCr = Math.Max(a.Wealth.LifetimeStashCr, b.Wealth.LifetimeStashCr),
            LifetimeConquestCr = Math.Max(a.Wealth.LifetimeConquestCr, b.Wealth.LifetimeConquestCr),
            LifetimeIndustryCr = Math.Max(a.Wealth.LifetimeIndustryCr, b.Wealth.LifetimeIndustryCr),
            SessionEarnedCr = Math.Max(a.Wealth.SessionEarnedCr, b.Wealth.SessionEarnedCr),
            SessionStartMs = Math.Min(a.Wealth.SessionStartMs, b.Wealth.SessionStartMs),
            TotalOreMinedM3 = Math.Max(a.Wealth.TotalOreMinedM3, b.Wealth.TotalOreMinedM3),
            TotalRatsDestroyed = Math.Max(a.Wealth.TotalRatsDestroyed, b.Wealth.TotalRatsDestroyed),
            TotalStashesCracked = Math.Max(a.Wealth.TotalStashesCracked, b.Wealth.TotalStashesCracked),
            TotalLootDrops = Math.Max(a.Wealth.TotalLootDrops, b.Wealth.TotalLootDrops)
        };

        return merged;
    }

    private static readonly HashSet<string> StarterShipIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "barge_frostbite",
        "corvette_drifter"
    };

    public static long ComputeProgressScore(GameState state)
    {
        long shipBonus = state.OwnedShipIds.Count(id => !StarterShipIds.Contains(id)) * 25_000L;
        long skillBonus = state.SkillLevels.Values.Sum(v => Math.Max(0, v - 1) * 5_000L);
        long extBonus = state.MoonExtractors.Count * 12_500L;
        long sovBonus = state.ConqueredSystems.Count * 200_000L;
        long lifetime = state.Wealth.LifetimeMiningCr +
                        state.Wealth.LifetimeRattingCr +
                        state.Wealth.LifetimeMoonCr +
                        state.Wealth.LifetimeStashCr +
                        state.Wealth.LifetimeConquestCr +
                        state.Wealth.LifetimeIndustryCr;
        long mfgBonus = state.ManufacturingJobs.Count * 20_000L;
        long cargoCount = state.OreHold.Values.Sum() +
                          state.MoonHold.Values.Sum() +
                          state.LootHold.Values.Sum() +
                          state.HangarOres.Values.Sum() +
                          state.HangarMinerals.Values.Sum() +
                          state.HangarMoonOres.Values.Sum() +
                          state.HangarLoot.Values.Sum();
        return Math.Max(0L, state.Credits + shipBonus + skillBonus + extBonus + sovBonus + mfgBonus + lifetime + cargoCount * 10L);
    }

    public static bool HasMeaningfulProgress(GameState state)
    {
        long lifetime = state.Wealth.LifetimeMiningCr +
                        state.Wealth.LifetimeRattingCr +
                        state.Wealth.LifetimeMoonCr +
                        state.Wealth.LifetimeStashCr +
                        state.Wealth.LifetimeConquestCr +
                        state.Wealth.LifetimeIndustryCr;
        return ComputeProgressScore(state) > 5_000L ||
               state.OwnedShipIds.Any(id => !StarterShipIds.Contains(id)) ||
               lifetime > 0L ||
               state.ActiveTrainings.Count > 0 ||
               state.ManufacturingJobs.Count > 0 ||
               state.MoonExtractors.Count > 0 ||
               state.ConqueredSystems.Count > 0 ||
               state.OreHold.Count > 0 ||
               state.HangarOres.Count > 0 ||
               state.HangarMinerals.Count > 0 ||
               state.CurrentSystemId != "helios_prime";
    }

    // === Enum & Alias Helpers ===

    public static string ToSyncEnumName<TEnum>(TEnum value) where TEnum : struct, Enum
    {
        var name = value.ToString();
        var sb = new StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (i > 0 && char.IsUpper(c) && !char.IsUpper(name[i - 1]))
                sb.Append('_');
            sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    private static string NormToken(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw.Trim())
        {
            if (c is '_' or '-' or ' ') continue;
            sb.Append(char.ToUpperInvariant(c));
        }
        return sb.ToString();
    }

    private static TEnum? ParseEnumNormalized<TEnum>(string? raw) where TEnum : struct, Enum
    {
        var n = NormToken(raw);
        if (n.Length == 0) return null;
        foreach (var val in Enum.GetValues<TEnum>())
        {
            if (NormToken(val.ToString()) == n)
                return val;
        }
        return null;
    }

    public static OreType? ParseOreType(string? raw) => NormToken(raw) switch
    {
        "VELDITE" or "VELDSPAR" => OreType.Veldite,
        "SCORIAM" or "SCORDITE" => OreType.Scoriam,
        "PYROXENE" or "PYROXERES" => OreType.Pyroxene,
        "PLAGIOITE" or "PLAGIOCLASE" => OreType.Plagioite,
        "KERNIFER" or "KERNITE" => OreType.Kernifer,
        "JASPIRITE" or "JASPET" => OreType.Jaspirite,
        "HAEMATITE" or "HEMORPHITE" => OreType.Haematite,
        "HEDBERGINE" or "HEDBERGITE" => OreType.Hedbergine,
        "SPODUMITE" or "SPODUMAIN" => OreType.Spodumite,
        "BISTORITE" or "BISTOT" => OreType.Bistorite,
        "ARKONITE" or "ARKONOR" => OreType.Arkonite,
        "MERCOXIUM" or "MERCOXIT" => OreType.Mercoxium,
        _ => ParseEnumNormalized<OreType>(raw)
    };

    public static MoonOreType? ParseMoonOreType(string? raw) => NormToken(raw) switch
    {
        "BITUMENITE" or "BITUMENS" => MoonOreType.Bitumenite,
        "QUARTZITE" or "COESITE" => MoonOreType.Quartzite,
        "SYLVINITE" or "SYLVITE" => MoonOreType.Sylvinite,
        "ZEOLITE" or "ZEOLITES" => MoonOreType.Zeolite,
        "VANADITE" or "VANADINITE" => MoonOreType.Vanadite,
        "MONAZITE" => MoonOreType.Monazite,
        _ => ParseEnumNormalized<MoonOreType>(raw)
    };

    public static MineralType? ParseMineralType(string? raw) => NormToken(raw) switch
    {
        "FERRITE" or "TRITANIUM" => MineralType.Ferrite,
        "PYROCLITE" or "PYERITE" => MineralType.Pyroclite,
        "CORUNDUM" or "MEXALLON" => MineralType.Corundum,
        "CRYOLITE" or "ISOGEN" => MineralType.Cryolite,
        "NEBULITE" or "NOCXIUM" => MineralType.Nebulite,
        "AETHERIUM" or "ZYDRINE" => MineralType.Aetherium,
        "ASTRALITE" or "MEGACYTE" => MineralType.Astralite,
        "XENONITE" or "MORPHITE" => MineralType.Xenonite,
        _ => ParseEnumNormalized<MineralType>(raw)
    };

    private static string SanitizeSiteName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        return name
            .Replace("Keepstar", "Starforge", StringComparison.OrdinalIgnoreCase)
            .Replace("Fortizar", "Bulwark", StringComparison.OrdinalIgnoreCase)
            .Replace("Astrahus", "Sanctuary", StringComparison.OrdinalIgnoreCase)
            .Replace("Citadel", "Bastion", StringComparison.OrdinalIgnoreCase);
    }

    private static JsonArray ToStringArray(IEnumerable<string> items)
    {
        var arr = new JsonArray();
        foreach (var item in items) arr.Add(item);
        return arr;
    }

    private static JsonObject EnumMapToJson<TEnum>(IReadOnlyDictionary<TEnum, int> map) where TEnum : struct, Enum
    {
        var obj = new JsonObject();
        foreach (var (k, v) in map)
        {
            if (v > 0) obj[ToSyncEnumName(k)] = v;
        }
        return obj;
    }

    private static Dictionary<TEnum, int> JsonToEnumMap<TEnum>(JsonObject? obj, Func<string, TEnum?> parser)
        where TEnum : struct, Enum
    {
        var result = new Dictionary<TEnum, int>();
        if (obj == null) return result;
        foreach (var kv in obj)
        {
            var key = parser(kv.Key);
            if (!key.HasValue) continue;
            int v = GetInt(kv.Value, 0);
            if (v > 0)
                result[key.Value] = Math.Max(result.GetValueOrDefault(key.Value, 0), v);
        }
        return result;
    }

    private static HashSet<string> ReadStringSet(JsonNode? node)
    {
        var set = new HashSet<string>();
        if (node is not JsonArray arr) return set;
        foreach (var item in arr)
        {
            var id = item?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(id)) set.Add(id);
        }
        return set;
    }

    private static List<string> MergeModuleBag(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var counts = new Dictionary<string, int>();
        var aCounts = new Dictionary<string, int>();
        var bCounts = new Dictionary<string, int>();
        foreach (var id in a)
            if (!string.IsNullOrWhiteSpace(id)) aCounts[id] = aCounts.GetValueOrDefault(id, 0) + 1;
        foreach (var id in b)
            if (!string.IsNullOrWhiteSpace(id)) bCounts[id] = bCounts.GetValueOrDefault(id, 0) + 1;
        foreach (var id in aCounts.Keys.Union(bCounts.Keys))
            counts[id] = Math.Max(aCounts.GetValueOrDefault(id, 0), bCounts.GetValueOrDefault(id, 0));
        var merged = new List<string>();
        foreach (var (id, n) in counts)
            for (int i = 0; i < n; i++) merged.Add(id);
        return merged;
    }

    private static Dictionary<TKey, int> MergeMapMax<TKey>(
        IReadOnlyDictionary<TKey, int> m1,
        IReadOnlyDictionary<TKey, int> m2) where TKey : notnull
    {
        var outMap = new Dictionary<TKey, int>();
        foreach (var (k, v) in m1)
            if (v > 0) outMap[k] = Math.Max(outMap.GetValueOrDefault(k, 0), v);
        foreach (var (k, v) in m2)
            if (v > 0) outMap[k] = Math.Max(outMap.GetValueOrDefault(k, 0), v);
        return outMap;
    }

    private static string GetString(JsonNode? node, string fallback = "")
    {
        if (node == null) return fallback;
        try { return node.GetValue<string>() ?? fallback; } catch { return fallback; }
    }

    private static int GetInt(JsonNode? node, int fallback = 0)
    {
        if (node == null) return fallback;
        try { return Convert.ToInt32(node.GetValue<double>()); } catch { return fallback; }
    }

    private static long GetLong(JsonNode? node, long fallback = 0L)
    {
        if (node == null) return fallback;
        try { return node.GetValue<long>(); }
        catch
        {
            try { return Convert.ToInt64(node.GetValue<double>()); } catch { return fallback; }
        }
    }

    private static float GetFloat(JsonNode? node, float fallback = 0f)
    {
        if (node == null) return fallback;
        try { return (float)node.GetValue<double>(); } catch { return fallback; }
    }

    private static double GetDouble(JsonNode? node, double fallback = 0.0)
    {
        if (node == null) return fallback;
        try { return node.GetValue<double>(); } catch { return fallback; }
    }

    private static bool GetBool(JsonNode? node, bool fallback = false)
    {
        if (node == null) return fallback;
        try { return node.GetValue<bool>(); } catch { return fallback; }
    }
}
