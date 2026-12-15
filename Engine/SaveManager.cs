using System;
using System.IO;
using System.Text.Json;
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

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed class SavePayload
    {
        public int Version { get; set; } = 1;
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
        public Dictionary<SkillType, int> SkillLevels { get; set; } = new();
        public List<SkillTrainingState> ActiveTrainings { get; set; } = new();
        public List<ManufacturingJob> ManufacturingJobs { get; set; } = new();
        public HashSet<string> ScannedMoonIds { get; set; } = new();
        public Dictionary<string, MoonExtractorState> MoonExtractors { get; set; } = new();
        public Dictionary<string, ConqueredSystemState> ConqueredSystems { get; set; } = new();
        public bool AfkMiningActive { get; set; }
        public long LastActiveAtMs { get; set; }
        public WealthStats Wealth { get; set; } = new();
        public long SaveUpdatedAtMs { get; set; }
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
        if (!_persistToDisk) return new GameSettings();
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var cfg = JsonSerializer.Deserialize<GameSettings>(json, JsonOpts);
                if (cfg != null) return cfg;
            }
        }
        catch { }
        return new GameSettings();
    }

    public void SaveSettings(GameSettings settings)
    {
        if (!_persistToDisk) return;
        try
        {
            Directory.CreateDirectory(AppDataDir);
            var tmp = SettingsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(settings, JsonOpts));
            File.Move(tmp, SettingsPath, overwrite: true);
        }
        catch { }
    }

    public GameState? Load()
    {
        if (!_persistToDisk) return null;
        var payload = TryReadPayload(SavePath) ?? TryReadPayload(BackupSavePath);
        if (payload == null) return null;

        var s = new GameState
        {
            Credits = payload.Credits,
            CurrentSystemId = GalaxyMap.SystemById.ContainsKey(payload.CurrentSystemId) ? payload.CurrentSystemId : "helios_prime",
            HomeCitadelSystemId = GalaxyMap.SystemById.ContainsKey(payload.HomeCitadelSystemId) ? payload.HomeCitadelSystemId : "helios_prime",
            CurrentSiteId = payload.CurrentSiteId,
            CurrentSiteName = payload.CurrentSiteName,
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
            ActiveTrainings = payload.ActiveTrainings ?? new(),
            ManufacturingJobs = payload.ManufacturingJobs ?? new(),
            ScannedMoonIds = payload.ScannedMoonIds ?? new(),
            MoonExtractors = payload.MoonExtractors ?? new(),
            ConqueredSystems = payload.ConqueredSystems ?? new(),
            AfkMiningActive = payload.AfkMiningActive,
            LastActiveAtMs = payload.LastActiveAtMs,
            Wealth = payload.Wealth ?? new(),
            SaveUpdatedAtMs = payload.SaveUpdatedAtMs,
            Settings = LoadSettings()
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
            var payload = new SavePayload
            {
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
                SkillLevels = new Dictionary<SkillType, int>(s.SkillLevels),
                ActiveTrainings = new List<SkillTrainingState>(s.ActiveTrainings),
                ManufacturingJobs = new List<ManufacturingJob>(s.ManufacturingJobs),
                ScannedMoonIds = new HashSet<string>(s.ScannedMoonIds),
                MoonExtractors = new Dictionary<string, MoonExtractorState>(s.MoonExtractors),
                ConqueredSystems = new Dictionary<string, ConqueredSystemState>(s.ConqueredSystems),
                AfkMiningActive = s.AfkMiningActive,
                LastActiveAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Wealth = s.Wealth,
                SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            if (File.Exists(SavePath))
                File.Copy(SavePath, BackupSavePath, overwrite: true);

            var tmp = SavePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, JsonOpts));
            File.Move(tmp, SavePath, overwrite: true);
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
}
