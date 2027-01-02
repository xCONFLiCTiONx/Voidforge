using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Voidforge.Model;

namespace Voidforge.Engine;

public sealed class GameEngine
{
    public const float UnitsPerKm = 1.0f;
    private readonly SaveManager _saveManager;
    private readonly bool _persistToDisk;
    private readonly Random _rng = new();
    private readonly object _lock = new();
    private readonly object _syncRunLock = new();
    private readonly GameJoltClient _gameJolt = new();
    private readonly Queue<(string Title, TrophyDifficulty Difficulty)> _trophyToastQueue = new();
    private float _trophyEvalTimer;
    private float _gameJoltPingTimer;
    private float _gameJoltScoreSyncTimer;

    public GameState State { get; private set; }

    private float _autoSaveTimer;
    private float _droneFireTimer;
    private float _sentryFireTimer;
    private float _beltRatRespawnTimer = 140f;
    private float _passiveTickTimer;
    private float _syncDebounceTimer;
    private int _npcProvocationLevel;
    private readonly List<(long DeliverAtMs, Action<GameState> Action)> _pendingChatReplies = new();
    private static readonly string[] QuickHagglePhrases =
    {
        "Can you cut me a deal on that?",
        "How about a discount?",
        "Too expensive — lower the price?",
        "Let's barter, what's the best you can do?",
        "Knock a bit off the price and we have a deal."
    };
    private float _ambientGankTimer = 210f;
    private int _oreFieldsUntilSpyAmbush = 3; // 3 to 5 safe ore fields before spy + gank ambush
    private int _spyAmbushPhase; // 0=idle, 1=armed, 2=spy warping in, 3=spy watching (30s), 4=spy warping out, 5=gank countdown (30s)
    private float _spyAmbushTimer;
    private string? _spyAmbushSiteId;
    private bool _spyChatSent;
    private float _allyCleanupTimer;
    private float _npcMinerBeamTimer;
    private bool _minerUnderAttackRewardPending;
    private string? _warnedGateTargetSystemId;
    private long _warnedGateExpiresAtMs;
    private string? _warnedPoliceRegion;
    private string? _escalatedPoliceSiteId;
    private readonly HashSet<string> _attackedFriendlyIds = new();
    private bool _allyHelpActive;
    private float _allyReinforceTimer;
    private int _allyReinforceWavesSpawned;
    private bool _stationWarActive;
    private string? _stationWarSiteId;
    private float _stationWarReinforceTimer;
    private string? _wingmanLastSiteId;
    private float _wingmanWarpDelay;
    private string? _wingmanTargetRockId;
    private bool _wingmanScatterMode;
    private bool _wingmanFollowMode;
    private bool _wingmanKeepDistanceMode;
    private bool _wingmanPassiveMode;
    private float _wingmanMoonScoutTimer;
    private float _wingmanMineTimer;
    private float _wingmanDroneTimer;
    private float _wingmanRepairTimer;
    private bool _dirty;
    private bool _syncDirty;
    private bool _initialSyncDone;
    private bool _syncInFlight;

    public GameEngine(bool persistToDisk = true)
    {
        _persistToDisk = persistToDisk;
        _saveManager = new SaveManager(persistToDisk);
        var loaded = _saveManager.Load();
        bool isFresh = loaded == null;
        var baseState = loaded ?? new GameState
        {
            Credits = 5_000L,
            CurrentSystemId = "helios_prime",
            HomeCitadelSystemId = "helios_prime",
            ActiveShipId = "barge_frostbite",
            FlightMode = FlightMode.Docked,
            Settings = _saveManager.LoadSettings()
        };

        State = HydrateShipAndSystem(baseState, warpToBeltOnFreshStart: isFresh);
        InitStationHangars(State);
        if (!string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl))
            State.SyncStatusText = $"Configured (rev #{State.SyncRevision})";

        if (!isFresh)
        {
            // Ensure gifted Frostbite Cryo-Barge is always owned on login
            if (State.OwnedShipIds.Add("barge_frostbite"))
            {
                if (!State.ShipFittings.ContainsKey("barge_frostbite"))
                    State.ShipFittings["barge_frostbite"] = GameCatalog.ShipById["barge_frostbite"].DefaultModules.ToList();
                _dirty = true;
            }
            // Ensure player has at least Lv 1 piloting skill for any hull they already own (never force Lv 5)
            foreach (var ownedId in State.OwnedShipIds)
            {
                if (ownedId != "corvette_drifter" && ownedId != "barge_frostbite" && GameCatalog.ShipById.TryGetValue(ownedId, out var ownedShip))
                {
                    var req = ownedShip.RequiredPilotingSkill;
                    if (State.SkillLevels.GetValueOrDefault(req, 0) < 1)
                        State.SkillLevels[req] = 1;
                }
            }
            ProcessOfflineProgress(State, isResumeFromOffline: true);
            CheckReturningPlayerRewardsLocked(State);
        }
        else
        {
            CheckDailyLoginBonusLocked(State);
            CheckReturningPlayerRewardsLocked(State);
            AppendLog("Welcome to Voidforge! Your gifted Frostbite Cryo-Barge is ready in the Helios Prime hangar.", 0xFFFAAD3F);
            AppendLog("Undock and warp to the Helios Prime Glacial Ice Field to start ice mining immediately!", 0xFF38BDF8);
        }
    }

    private List<FittedModuleState> BuildInitialModules(List<string> fitting)
    {
        var list = new List<FittedModuleState>(fitting.Count);
        for (int i = 0; i < fitting.Count; i++)
        {
            var id = fitting[i];
            bool autoOn = GameCatalog.ModuleById.TryGetValue(id, out var d) &&
                          (d.Category == ModuleCategory.ShieldBooster || d.Category == ModuleCategory.AutoLoot || d.Category == ModuleCategory.SectorClaimLink);
            list.Add(new FittedModuleState
            {
                SlotIndex = i,
                ModuleId = id,
                Active = autoOn,
                CycleProgress = 0f
            });
        }
        return list;
    }

    private GameState HydrateShipAndSystem(GameState s, bool warpToBeltOnFreshStart)
    {
        var ship = s.ActiveShip;
        if (!s.ShipFittings.TryGetValue(ship.Id, out var fitting) || fitting.Count == 0)
        {
            fitting = ship.DefaultModules.ToList();
            s.ShipFittings[ship.Id] = fitting;
        }
        s.Modules = BuildInitialModules(fitting);

        float shieldBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.ShieldOps, 1) - 1) * 0.08f;
        float armorBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.ArmorOps, 1) - 1) * 0.08f;
        float capBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Capacitor, 1) - 1) * 0.08f;

        s.MaxShield = ship.MaxShield * shieldBonus;
        s.MaxArmor = ship.MaxArmor * armorBonus;
        s.MaxHull = ship.MaxHull;
        s.MaxCapacitor = ship.MaxCap * capBonus;
        s.Shield = s.MaxShield;
        s.Armor = s.MaxArmor;
        s.Hull = s.MaxHull;
        s.Capacitor = s.MaxCapacitor;

        var sov = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
        s.WarpSites = GenerateSitesForSystem(s.CurrentSystem, sov, s.DiscoveredSiteIds);

        WarpSite startSite;
        if (warpToBeltOnFreshStart)
        {
            startSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites[0];
        }
        else if (!string.IsNullOrWhiteSpace(s.CurrentSiteId))
        {
            startSite = s.WarpSites.FirstOrDefault(w => w.Id == s.CurrentSiteId)
                        ?? s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station)
                        ?? s.WarpSites[0];
        }
        else
        {
            startSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites[0];
        }

        s.CurrentSiteId = startSite.Id;
        s.CurrentSiteName = startSite.Name;
        s.SitePlanetOffsetX = startSite.SystemX * 3.2f;
        s.SitePlanetOffsetZ = startSite.SystemZ * 3.2f;
        s.Entities = GenerateEntitiesForSite(s.CurrentSystem, startSite, sov);
        EnsureContractsPopulated(s);

        bool isStation = startSite.Type == WarpSiteType.Station;
        bool isBelt = startSite.Type == WarpSiteType.AsteroidBelt;
        bool restoredDocked = (warpToBeltOnFreshStart && isStation) || (!warpToBeltOnFreshStart && s.FlightMode == FlightMode.Docked && isStation);
        var stationEntity = isStation ? s.Entities.FirstOrDefault(e => e.Type == EntityType.Station) : null;

        s.FlightMode = restoredDocked ? FlightMode.Docked : FlightMode.Idle;
        s.ShipX = (!warpToBeltOnFreshStart && !isStation) ? Math.Clamp(s.ShipX, -600f, 600f) : 0f;
        s.ShipY = (!warpToBeltOnFreshStart && !isStation) ? Math.Clamp(s.ShipY, -150f, 150f) : 0f;
        s.ShipZ = (!warpToBeltOnFreshStart && !isStation)
            ? Math.Clamp(s.ShipZ, -600f, 600f)
            : (stationEntity != null ? stationEntity.Z + 60f : (isStation ? 42f : 4.5f));
        if (isStation)
        {
            s.ShipYaw = 0f;
            s.ShipPitch = 0f;
            s.ShipRoll = 0f;
            s.IsInCitadelTether = !restoredDocked && stationEntity != null;
        }
        s.DronesDeployed = warpToBeltOnFreshStart ? ship.DroneBandwidth > 0 : (s.DronesDeployed && ship.DroneBandwidth > 0);
        s.LockedEntityIds.Clear();

        if (isBelt && !restoredDocked)
        {
            var nearestRock = s.Entities
                .Where(e => e.Type == EntityType.Asteroid)
                .OrderBy(e => Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z))
                .FirstOrDefault();
            if (nearestRock != null)
            {
                s.SelectedEntityId = nearestRock.Id;
                s.LockedEntityIds.Add(nearestRock.Id);
                foreach (var m in s.Modules)
                {
                    if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) &&
                        (d.Category == ModuleCategory.MiningLaser || d.Category == ModuleCategory.StripMiner))
                    {
                        m.Active = true;
                        m.TargetEntityId = nearestRock.Id;
                    }
                }
            }
        }

        s.ActiveOverlay = restoredDocked ? ActiveOverlay.Station : ActiveOverlay.None;

        return s;
    }

    public void SaveNow()
    {
        lock (_lock)
        {
            State.AfkMiningActive = State.CurrentSiteId.StartsWith("belt_") &&
                                    State.FlightMode != FlightMode.Docked &&
                                    State.HasMiningModuleFitted();
            State.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _saveManager.Save(State);
            _dirty = false;
            _syncDirty = true;
        }
    }

    public void SaveSettings()
    {
        lock (_lock)
        {
            _saveManager.SaveSettings(State.Settings);
        }
    }

    public void UpdateSyncSettings(string serverUrl, string profileId, string syncKey, bool autoSync)
    {
        lock (_lock)
        {
            var cfg = State.Settings;
            cfg.SyncServerUrl = (serverUrl ?? "").Trim();
            cfg.SyncProfileId = CloudSyncClient.SanitizeProfileId(profileId);
            cfg.SyncKey = (syncKey ?? "").Trim();
            cfg.AutoSyncEnabled = autoSync;
            State.SyncStatusText = string.IsNullOrWhiteSpace(cfg.SyncServerUrl)
                ? "Not configured"
                : $"Configured (rev #{State.SyncRevision})";
            _saveManager.SaveSettings(cfg);
            _dirty = true;
        }
    }

    public void SyncOnStartup()
    {
        ConnectGameJoltOnStartup();
        if (!_persistToDisk) { _initialSyncDone = true; return; }
        string url;
        bool autoSync;
        lock (_lock)
        {
            url = State.Settings.SyncServerUrl;
            autoSync = State.Settings.AutoSyncEnabled;
        }
        if (string.IsNullOrWhiteSpace(url) || !autoSync)
        {
            _initialSyncDone = true;
            return;
        }
        _ = Task.Run(() => SyncBidirectionalAsync(quietIfUnreachable: true));
    }

    public void ConnectGameJoltOnStartup()
    {
        string user, token, key;
        List<string> unlocked;
        lock (_lock)
        {
            user = State.Settings.GameJoltUsername;
            token = State.Settings.GameJoltToken;
            key = GameJoltClient.ResolvePrivateKey(State.Settings);
            unlocked = State.UnlockedTrophyIds.ToList();
        }
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(key))
            return;

        _ = Task.Run(async () =>
        {
            var (ok, msg) = await _gameJolt.SignInAsync(user, token, key, unlocked);
            string boardId;
            lock (_lock)
            {
                State.GameJoltConnected = ok;
                State.GameJoltStatusText = msg;
                boardId = State.GameJoltSelectedBoardId;
            }
            if (ok)
            {
                SyncGameJoltScores(force: true);
                FetchGameJoltScores(boardId);
            }
        });
    }

    public void SignInGameJolt(string username, string token, string privateKey)
    {
        string u = (username ?? "").Trim();
        string t = (token ?? "").Trim();
        string k = (privateKey ?? "").Trim();
        List<string> unlocked;
        lock (_lock)
        {
            State.Settings.GameJoltUsername = u;
            State.Settings.GameJoltToken = t;
            if (!string.IsNullOrWhiteSpace(k))
                State.Settings.GameJoltPrivateKey = k;
            _saveManager.SaveSettings(State.Settings);
            k = GameJoltClient.ResolvePrivateKey(State.Settings);
            unlocked = State.UnlockedTrophyIds.ToList();
            State.GameJoltStatusText = "Signing in...";
        }

        _ = Task.Run(async () =>
        {
            var (ok, msg) = await _gameJolt.SignInAsync(u, t, k, unlocked);
            string boardId;
            lock (_lock)
            {
                State.GameJoltConnected = ok;
                State.GameJoltStatusText = msg;
                boardId = State.GameJoltSelectedBoardId;
                if (ok)
                {
                    State.StatusToast = $"Game Jolt connected: {u}";
                    State.StatusToastTtl = 3.5f;
                }
            }
            if (ok)
            {
                SyncGameJoltScores(force: true);
                FetchGameJoltScores(boardId);
            }
        });
    }

    public void SignOutGameJolt()
    {
        lock (_lock)
        {
            State.GameJoltConnected = false;
            State.GameJoltStatusText = "Not signed in";
        }
        _ = Task.Run(() => _gameJolt.SignOutAsync());
    }

    public void SyncGameJoltScores(bool force = false)
    {
        if (!_gameJolt.IsAuthenticated) return;
        var payload = new List<(ScoreboardDef Def, long Sort, string Display)>();
        string boardId;
        lock (_lock)
        {
            boardId = State.GameJoltSelectedBoardId;
            foreach (var def in ScoreboardCatalog.All)
            {
                var (sort, display) = ScoreboardCatalog.Evaluate(def.Id, State);
                if (sort > 0)
                    payload.Add((def, sort, display));
            }
        }
        if (payload.Count == 0) return;

        _ = Task.Run(async () =>
        {
            int count = await _gameJolt.SyncAllScoresAsync(payload, force);
            if (count > 0 && force)
            {
                lock (_lock)
                {
                    State.StatusToast = $"Synced {count} Game Jolt score{(count == 1 ? "" : "s")}";
                    State.StatusToastTtl = 3.0f;
                }
                FetchGameJoltScores(boardId);
            }
        });
    }

    public void FetchGameJoltScores(string boardId)
    {
        string targetId = string.IsNullOrWhiteSpace(boardId) ? "net_worth" : boardId;
        lock (_lock)
        {
            State.GameJoltSelectedBoardId = targetId;
            State.GameJoltScoresLoading = true;
            State.GameJoltScoresStatus = "Loading scores...";
        }

        _ = Task.Run(async () =>
        {
            var (ok, msg, entries) = await _gameJolt.FetchScoresAsync(targetId, 25);
            lock (_lock)
            {
                if (string.Equals(State.GameJoltSelectedBoardId, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    State.GameJoltScores = entries;
                    State.GameJoltScoresLoading = false;
                    State.GameJoltScoresStatus = ok ? msg : $"Error: {msg}";
                }
            }
        });
    }

    public void ShutdownGameJolt()
    {
        if (!_gameJolt.IsAuthenticated) return;
        try { _gameJolt.SignOutAsync().Wait(1500); } catch { }
    }

    private void EvaluateTrophiesLocked(GameState s)
    {
        bool anyNew = false;
        foreach (var def in TrophyCatalog.All)
        {
            if (s.UnlockedTrophyIds.Contains(def.Id)) continue;
            if (!TrophyCatalog.IsConditionMet(def.Id, s)) continue;

            s.UnlockedTrophyIds.Add(def.Id);
            anyNew = true;
            _trophyToastQueue.Enqueue((def.Title, def.Difficulty));
            s.Logs.Add(new CombatLogEntry
            {
                TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                Message = $"TROPHY UNLOCKED [{def.Difficulty}]: {def.Title} - {def.Description}",
                ColorHex = 0xFFF38020
            });
            if (s.Logs.Count > 80) s.Logs.RemoveAt(0);

            if (_gameJolt.IsAuthenticated)
            {
                string idCopy = def.Id;
                _ = Task.Run(() => _gameJolt.SyncTrophyAsync(idCopy));
            }
        }
        if (anyNew)
            _dirty = true;
    }

    public void TestSyncServer()
    {
        string url, key;
        lock (_lock)
        {
            url = State.Settings.SyncServerUrl;
            key = State.Settings.SyncKey;
            if (string.IsNullOrWhiteSpace(url))
            {
                State.SyncStatusText = "Enter server IP or hostname first";
                return;
            }
            State.IsSyncing = true;
            State.SyncStatusText = "Testing connection...";
        }
        _ = Task.Run(async () =>
        {
            var res = await CloudSyncClient.TestHealthAsync(url, key).ConfigureAwait(false);
            lock (_lock)
            {
                State.IsSyncing = false;
                State.SyncStatusText = res.Ok ? $"Connected ({res.LatencyMs}ms)" : $"Failed: {res.Message}";
                AppendLog(res.Ok ? $"Sync server reachable ({res.LatencyMs}ms)." : $"Sync test failed: {res.Message}",
                    res.Ok ? 0xFF22C55Eu : 0xFFEF4444u);
            }
        });
    }

    public void SyncNow()
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl))
            {
                State.SyncStatusText = "Enter server IP or hostname first";
                return;
            }
        }
        _ = Task.Run(() => SyncBidirectionalAsync(quietIfUnreachable: false));
    }

    public void ForceUploadToServer()
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl))
            {
                State.SyncStatusText = "Enter server IP or hostname first";
                return;
            }
        }
        _ = Task.Run(() => PushCurrentSaveAsync(force: true));
    }

    public void ForceDownloadFromServer()
    {
        string url, profile, key;
        lock (_lock)
        {
            url = State.Settings.SyncServerUrl;
            profile = State.Settings.SyncProfileId;
            key = State.Settings.SyncKey;
            if (string.IsNullOrWhiteSpace(url))
            {
                State.SyncStatusText = "Enter server IP or hostname first";
                return;
            }
            State.IsSyncing = true;
            State.SyncStatusText = "Downloading save...";
        }
        _ = Task.Run(async () =>
        {
            lock (_syncRunLock)
            {
                if (_syncInFlight) return;
                _syncInFlight = true;
            }
            try
            {
                var remote = await CloudSyncClient.FetchRemoteAsync(url, profile, key).ConfigureAwait(false);
                if (remote == null || remote.Error != null)
                {
                    lock (_lock)
                    {
                        State.IsSyncing = false;
                        State.SyncStatusText = $"Download failed: {remote?.Error ?? "No response"}";
                        AppendLog($"Cloud download failed: {remote?.Error ?? "No response"}", 0xFFEF4444);
                    }
                    return;
                }
                if (!remote.Exists || remote.StateJson == null)
                {
                    lock (_lock)
                    {
                        State.IsSyncing = false;
                        State.SyncStatusText = $"No save on server for '{CloudSyncClient.SanitizeProfileId(profile)}'";
                        AppendLog("No cloud save found on server yet.", 0xFFFAAD3F);
                    }
                    return;
                }
                ApplyRemoteEnvelopeAndPush(remote, preferRemoteDirectly: true);
            }
            finally
            {
                lock (_syncRunLock) { _syncInFlight = false; }
            }
        });
    }

    public void PushSyncOnExit()
    {
        if (!_persistToDisk) return;
        string url, profile, key, devId;
        bool autoSync, meaningful;
        int baseRev;
        long stampedMs;
        System.Text.Json.Nodes.JsonObject json;
        lock (_lock)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            State.AfkMiningActive = State.CurrentSiteId.StartsWith("belt_") &&
                                    State.FlightMode != FlightMode.Docked &&
                                    State.HasMiningModuleFitted();
            State.SaveUpdatedAtMs = now;
            State.LastActiveAtMs = now;
            _saveManager.Save(State);
            url = State.Settings.SyncServerUrl;
            profile = State.Settings.SyncProfileId;
            key = State.Settings.SyncKey;
            devId = string.IsNullOrWhiteSpace(State.Settings.DeviceId) ? "pc" : State.Settings.DeviceId;
            autoSync = State.Settings.AutoSyncEnabled;
            meaningful = SaveManager.HasMeaningfulProgress(State) || State.SyncRevision > 0;
            baseRev = State.SyncRevision;
            stampedMs = now;
            json = SaveManager.SerializeSyncJson(State, includeSettings: false);
        }
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            var task = CloudSyncClient.UploadSaveAsync(url, profile, key, devId, baseRev, stampedMs, json, force: true);
            task.Wait(TimeSpan.FromMilliseconds(3500));
        }
        catch { }
    }

    private async Task SyncBidirectionalAsync(bool quietIfUnreachable)
    {
        lock (_syncRunLock)
        {
            if (_syncInFlight) return;
            _syncInFlight = true;
        }
        try
        {
            string url, profile, key;
            bool localMeaningful;
            long localScore, localUpdated;
            int localRev;
            lock (_lock)
            {
                url = State.Settings.SyncServerUrl;
                profile = State.Settings.SyncProfileId;
                key = State.Settings.SyncKey;
                if (string.IsNullOrWhiteSpace(url)) return;
                State.IsSyncing = true;
                State.SyncStatusText = "Checking server...";
                localMeaningful = SaveManager.HasMeaningfulProgress(State);
                localScore = SaveManager.ComputeProgressScore(State);
                localRev = State.SyncRevision;
                localUpdated = State.SaveUpdatedAtMs;
            }

            var remote = await CloudSyncClient.FetchRemoteAsync(url, profile, key).ConfigureAwait(false);
            if (remote == null || remote.Error != null)
            {
                var err = remote?.Error ?? "Unreachable";
                lock (_lock)
                {
                    State.IsSyncing = false;
                    State.SyncStatusText = $"Offline ({err})";
                    if (!quietIfUnreachable) AppendLog($"Cloud sync error: {err}", 0xFFEF4444);
                }
                return;
            }

            if (!remote.Exists || remote.StateJson == null)
            {
                _initialSyncDone = true;
                if (localMeaningful)
                {
                    await PushCurrentSaveInternalAsync(force: false).ConfigureAwait(false);
                }
                else
                {
                    lock (_lock)
                    {
                        State.IsSyncing = false;
                        State.SyncStatusText = "Connected (no remote save yet)";
                    }
                }
                return;
            }

            bool remoteAheadByRev = remote.Revision > localRev;
            bool remoteAheadByTime = remote.Revision == localRev && remote.SavedAtMs > localUpdated + 1_500L;
            bool remoteMuchRicher = localRev == 0 && remote.ProgressScore > localScore + 10_000L;

            if ((!localMeaningful && remote.ProgressScore > 5_000L) || remoteAheadByRev || remoteAheadByTime || remoteMuchRicher)
            {
                ApplyRemoteEnvelopeAndPush(remote, preferRemoteDirectly: remoteAheadByRev || !localMeaningful);
            }
            else if (remote.Revision == localRev && !_syncDirty && localUpdated <= remote.SavedAtMs)
            {
                lock (_lock)
                {
                    State.IsSyncing = false;
                    State.SyncRevision = remote.Revision;
                    State.LastSyncedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    State.SyncStatusText = $"Up to date (rev #{remote.Revision})";
                }
                _initialSyncDone = true;
            }
            else if (localMeaningful)
            {
                _initialSyncDone = true;
                await PushCurrentSaveInternalAsync(force: false).ConfigureAwait(false);
            }
            else
            {
                lock (_lock)
                {
                    State.IsSyncing = false;
                    State.SyncRevision = remote.Revision;
                    State.LastSyncedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    State.SyncStatusText = $"Up to date (rev #{remote.Revision})";
                }
                _initialSyncDone = true;
            }
        }
        finally
        {
            lock (_syncRunLock) { _syncInFlight = false; }
        }
    }

    private async Task PushCurrentSaveAsync(bool force)
    {
        lock (_syncRunLock)
        {
            if (_syncInFlight) return;
            _syncInFlight = true;
        }
        try
        {
            await PushCurrentSaveInternalAsync(force).ConfigureAwait(false);
        }
        finally
        {
            lock (_syncRunLock) { _syncInFlight = false; }
        }
    }

    private async Task PushCurrentSaveInternalAsync(bool force)
    {
        string url, profile, key, devId;
        int baseRev;
        long stampedMs;
        System.Text.Json.Nodes.JsonObject json;

        lock (_lock)
        {
            url = State.Settings.SyncServerUrl;
            profile = State.Settings.SyncProfileId;
            key = State.Settings.SyncKey;
            devId = string.IsNullOrWhiteSpace(State.Settings.DeviceId) ? "pc" : State.Settings.DeviceId;
            if (string.IsNullOrWhiteSpace(url)) return;
            if (!force && !SaveManager.HasMeaningfulProgress(State) && State.SyncRevision == 0)
            {
                State.IsSyncing = false;
                State.SyncStatusText = "Ready (local starter untouched)";
                return;
            }
            State.IsSyncing = true;
            State.SyncStatusText = "Uploading save...";
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            stampedMs = State.SaveUpdatedAtMs > 0 ? State.SaveUpdatedAtMs : now;
            baseRev = State.SyncRevision;
            json = SaveManager.SerializeSyncJson(State, includeSettings: false);
        }

        var res = await CloudSyncClient.UploadSaveAsync(url, profile, key, devId, baseRev, stampedMs, json, force).ConfigureAwait(false);
        if (res.Ok)
        {
            lock (_lock)
            {
                State.IsSyncing = false;
                State.SyncRevision = res.Revision;
                State.SaveUpdatedAtMs = stampedMs;
                State.LastSyncedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                State.SyncStatusText = $"Synced rev #{res.Revision}";
                _syncDirty = false;
                _saveManager.Save(State);
            }
        }
        else if (res.ServerEnvelope != null && res.ConflictReason != null)
        {
            var srv = res.ServerEnvelope;
            bool shouldPull = false;
            lock (_lock)
            {
                shouldPull = srv.StateJson != null && (
                    srv.Revision > State.SyncRevision ||
                    res.ConflictReason == "stale_revision" ||
                    res.ConflictReason == "progress_regression_blocked" ||
                    !SaveManager.HasMeaningfulProgress(State));
                if (!shouldPull)
                {
                    State.IsSyncing = false;
                    State.SyncStatusText = $"Conflict ({res.ConflictReason}) — server rev #{srv.Revision}";
                    AppendLog($"Sync conflict ({res.ConflictReason}). Use Upload or Download in Settings.", 0xFFFAAD3F);
                }
            }
            if (shouldPull)
                ApplyRemoteEnvelopeAndPush(srv, preferRemoteDirectly: srv.Revision > State.SyncRevision || res.ConflictReason == "stale_revision");
        }
        else
        {
            lock (_lock)
            {
                State.IsSyncing = false;
                State.SyncStatusText = $"Sync failed: {res.Error ?? "Unknown error"}";
            }
        }
    }

    private void ApplyRemoteEnvelopeAndPush(RemoteSaveEnvelope remote, bool preferRemoteDirectly = false)
    {
        if (remote.StateJson == null) return;
        var parsed = SaveManager.DeserializeSyncJson(remote.StateJson);
        if (parsed == null) return;

        bool pushMerged = false;
        lock (_lock)
        {
            var overlay = State.ActiveOverlay;
            var curSettings = State.Settings;
            var curLogs = State.Logs;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            parsed.Settings = curSettings;
            parsed.SyncRevision = Math.Max(parsed.SyncRevision, remote.Revision);
            var remoteHydrated = HydrateShipAndSystem(parsed, warpToBeltOnFreshStart: false);
            ProcessOfflineProgress(remoteHydrated, isResumeFromOffline: true);

            GameState merged;
            bool adoptDirectly = preferRemoteDirectly || remote.Revision > State.SyncRevision;
            if (adoptDirectly)
            {
                merged = remoteHydrated;
                merged.UnlockedTrophyIds = new HashSet<string>(
                    State.UnlockedTrophyIds.Union(remoteHydrated.UnlockedTrophyIds, StringComparer.OrdinalIgnoreCase),
                    StringComparer.OrdinalIgnoreCase);
                merged.Settings = curSettings;
                merged.SaveUpdatedAtMs = remote.SavedAtMs > 0 ? remote.SavedAtMs : now;
                merged.SyncRevision = remote.Revision;
                merged.LastSyncedAtMs = now;
                merged.IsSyncing = false;
                merged.SyncStatusText = $"Synced rev #{remote.Revision}";
            }
            else
            {
                merged = SaveManager.MergeStates(State, remoteHydrated);
                merged.Settings = curSettings;
                merged.SaveUpdatedAtMs = now;
                merged.SyncRevision = Math.Max(remote.Revision, State.SyncRevision);
                merged.LastSyncedAtMs = now;
                merged.IsSyncing = false;
                merged.SyncStatusText = $"Synced rev #{merged.SyncRevision}";
            }

            var prevState = State;
            bool preserveActiveFlight = !adoptDirectly &&
                                        prevState.FlightMode != FlightMode.Docked &&
                                        merged.CurrentSystemId == prevState.CurrentSystemId;

            var finalState = HydrateShipAndSystem(merged, warpToBeltOnFreshStart: false);
            if (preserveActiveFlight)
            {
                finalState.CurrentSiteId = prevState.CurrentSiteId;
                finalState.CurrentSiteName = prevState.CurrentSiteName;
                finalState.SitePlanetOffsetX = prevState.SitePlanetOffsetX;
                finalState.SitePlanetOffsetZ = prevState.SitePlanetOffsetZ;
                finalState.Entities = prevState.Entities;
                finalState.FlightMode = prevState.FlightMode;
                finalState.ShipX = prevState.ShipX;
                finalState.ShipY = prevState.ShipY;
                finalState.ShipZ = prevState.ShipZ;
                finalState.ShipYaw = prevState.ShipYaw;
                finalState.ShipPitch = prevState.ShipPitch;
                finalState.ShipRoll = prevState.ShipRoll;
                finalState.ShipSpeedMs = prevState.ShipSpeedMs;
                finalState.IsInCitadelTether = prevState.IsInCitadelTether;
                finalState.WarpTargetSiteId = prevState.WarpTargetSiteId;
                finalState.WarpTargetSiteName = prevState.WarpTargetSiteName;
                finalState.WarpDistanceTotalAu = prevState.WarpDistanceTotalAu;
                finalState.WarpDistanceRemainingAu = prevState.WarpDistanceRemainingAu;
                finalState.WarpLandingRangeKm = prevState.WarpLandingRangeKm;
                finalState.WarpHeadingYaw = prevState.WarpHeadingYaw;
                finalState.WarpTotalSec = prevState.WarpTotalSec;
                finalState.AlignProgress = prevState.AlignProgress;
                finalState.WarpProgress = prevState.WarpProgress;
                finalState.WarpElapsedSec = prevState.WarpElapsedSec;
                finalState.WarpDepartureOffset = prevState.WarpDepartureOffset;
                finalState.WarpArrivalOffset = prevState.WarpArrivalOffset;
                finalState.WarpDestinationLoaded = prevState.WarpDestinationLoaded;
                finalState.AutoDockOnArrival = prevState.AutoDockOnArrival;
                finalState.LockedEntityIds = prevState.LockedEntityIds;
                finalState.SelectedEntityId = prevState.SelectedEntityId;
                finalState.PendingInteractEntityId = prevState.PendingInteractEntityId;
                if (finalState.ActiveShipId == prevState.ActiveShipId &&
                    finalState.Modules.Count == prevState.Modules.Count &&
                    finalState.Modules.Zip(prevState.Modules).All(p => p.First.ModuleId == p.Second.ModuleId))
                {
                    finalState.Modules = prevState.Modules;
                }
            }
            finalState.ActiveOverlay = overlay == ActiveOverlay.Station && finalState.FlightMode != FlightMode.Docked
                ? ActiveOverlay.None
                : (overlay == ActiveOverlay.None && finalState.FlightMode == FlightMode.Docked
                    ? ActiveOverlay.Station
                    : overlay);
            finalState.ShowLoginScreen = State.ShowLoginScreen;
            finalState.Logs = curLogs;
            finalState.SyncRevision = merged.SyncRevision;
            finalState.LastSyncedAtMs = merged.LastSyncedAtMs;
            finalState.IsSyncing = false;
            finalState.SyncStatusText = merged.SyncStatusText;

            State = finalState;
            AppendLog(adoptDirectly
                ? $"Cloud sync loaded rev #{remote.Revision} ({State.CurrentSystem.Name})."
                : $"Cloud sync merged rev #{remote.Revision} ({State.CurrentSystem.Name}).", 0xFF38BDF8);
            _dirty = false;
            _syncDirty = !adoptDirectly;
            _initialSyncDone = true;
            _saveManager.Save(State);
            pushMerged = !adoptDirectly && !string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl);
        }

        if (pushMerged)
            _ = Task.Run(() => PushCurrentSaveInternalAsync(force: true));
    }

    public void DismissOfflineSummary()
    {
        lock (_lock) { State.OfflineSummary = null; }
    }

    private void ProcessOfflineProgress(GameState s, bool isResumeFromOffline)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long elapsedSec = s.LastActiveAtMs > 0 ? Math.Clamp((now - s.LastActiveAtMs) / 1000L, 0L, 86_400L) : 0L;

        int moonOreUnits = 0;
        long sovTaxCr = 0L;
        int jobsCompleted = 0;
        var skillsDone = new List<string>();

        // 1. Skills
        for (int i = s.ActiveTrainings.Count - 1; i >= 0; i--)
        {
            var tr = s.ActiveTrainings[i];
            if (now >= tr.EndsAtMs)
            {
                s.SkillLevels[tr.Skill] = Math.Clamp(tr.TargetLevel, 1, 5);
                var info = ResourceCatalog.Skill(tr.Skill);
                skillsDone.Add($"{info.DisplayName} Lv.{tr.TargetLevel}");
                s.ActiveTrainings.RemoveAt(i);
            }
        }

        // 2. Manufacturing jobs
        foreach (var job in s.ManufacturingJobs)
        {
            if (!job.Completed && now >= job.EndsAtMs)
            {
                job.Completed = true;
                jobsCompleted++;
            }
        }

        // 2b. Automated Titan Freighter haul completion
        if (s.ActiveFreighterHaul != null && now >= s.ActiveFreighterHaul.EndsAtMs)
        {
            CompleteFreighterHaulInternal(s);
        }

        // 1b. Auto-Train Skill Plan (pulls credits only when Credits >= SkillReserveCredits + cost)
        if (s.Settings.AutoTrainSkills && s.ActiveTrainings.Count < s.MaxConcurrentSkillTrainings())
        {
            while (s.ActiveTrainings.Count < s.MaxConcurrentSkillTrainings())
            {
                var nextSkill = ResourceCatalog.Skills
                    .Select(sk => (Skill: sk.Type, Lvl: s.SkillLevels.GetValueOrDefault(sk.Type, 0)))
                    .Where(x => x.Lvl < 5 && !s.ActiveTrainings.Any(t => t.Skill == x.Skill))
                    .OrderBy(x => x.Lvl)
                    .FirstOrDefault();
                if (nextSkill.Lvl >= 5 || s.ActiveTrainings.Any(t => t.Skill == nextSkill.Skill)) break;
                int targetLvl = nextSkill.Lvl + 1;
                long cost = ResourceCatalog.SkillTrainingCost(nextSkill.Skill, targetLvl);
                long reserve = Math.Clamp(s.Settings.SkillReserveCredits, 0L, 9_000_000_000L);
                if (s.Credits < reserve + cost) break;
                s.Credits -= cost;
                long durSec = ResourceCatalog.SkillTrainingDurationSec(nextSkill.Skill, nextSkill.Lvl);
                s.ActiveTrainings.Add(new SkillTrainingState { Skill = nextSkill.Skill, TargetLevel = targetLvl, EndsAtMs = now + durSec * 1000L });
                AppendLog($"Auto-Train started {ResourceCatalog.Skill(nextSkill.Skill).DisplayName} Lv.{targetLvl} (-{FormatCr(cost)}, kept {FormatCr(reserve)} reserve).", 0xFF38BDF8);
                _dirty = true;
            }
        }

        // 3. Moon Extractors (Yields balanced to 25% base rate)
        float moonSkillMult = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.MoonHarvesting, 0) - 1) * 0.14f;
        foreach (var ext in s.MoonExtractors.Values)
        {
            long dtSec = Math.Clamp((now - ext.LastTickMs) / 1000L, 0L, 86_400L);
            if (dtSec >= 10)
            {
                double unitsPerMin = 0.80 * ext.Richness * (1.0 + (ext.Level - 1) * 0.45) * Math.Max(0.5f, moonSkillMult);
                int gained = (int)(unitsPerMin * (dtSec / 60.0));
                if (gained > 0)
                {
                    bool wasFull = ext.MaxStorageUnits > 0 && ext.StoredUnits >= ext.MaxStorageUnits;
                    int room = Math.Max(0, ext.MaxStorageUnits - ext.StoredUnits);
                    int actual = Math.Min(room, gained);
                    ext.StoredUnits += actual;
                    moonOreUnits += actual;
                    ext.LastTickMs = now;
                    if (!wasFull && ext.MaxStorageUnits > 0 && ext.StoredUnits >= ext.MaxStorageUnits)
                    {
                        AppendLog($"Moon Extractor FULL on {ext.MoonName} ({ext.StoredUnits}/{ext.MaxStorageUnits} units) — ready to collect!", 0xFF22C55E);
                        ShowToast($"Moon Extractor FULL: {ext.MoonName}");
                    }
                }
            }
        }

        // 4. Sovereignty taxes (works while offline & AFK)
        double sovMult = 1.0 + (s.SkillLevels.GetValueOrDefault(SkillType.Sovereignty, 1) - 1) * 0.15;
        foreach (var conq in s.ConqueredSystems.Values)
        {
            long dtSec = Math.Clamp((now - conq.LastTaxMs) / 1000L, 0L, 86_400L);
            if (dtSec >= 30)
            {
                long basePerMin = 3_000L + (conq.HasOutpost ? 4_500L : 0L) +
                                  (conq.OreUpgradeLevel + conq.AnomalyUpgradeLevel + conq.DefenseLevel) * 2_000L;
                long earned = (long)(basePerMin * sovMult * (dtSec / 60.0));
                if (earned > 0)
                {
                    s.Credits += earned;
                    s.Wealth.LifetimeConquestCr += earned;
                    s.Wealth.SessionEarnedCr += earned;
                    sovTaxCr += earned;
                    conq.LastTaxMs = now;
                }
            }
        }

        // 5. Offline AFK Belt Mining
        double minedM3 = 0.0;
        string? minedSummary = null;
        int ratsRepelled = 0;
        long ratBounties = 0L;
        bool retreated = false;
        string? retreatReason = null;

        if (isResumeFromOffline && elapsedSec >= 120 && s.AfkMiningActive && s.HasMiningModuleFitted())
        {
            double capM3 = s.OreHoldCapacityM3();
            double usedM3 = s.OreHoldUsedM3();
            double freeM3 = Math.Max(0.0, capM3 - usedM3);

            float defPower = s.BeltAfkDefensePower();
            float reqThreat = s.BeltAfkThreatRequired();
            if (defPower < reqThreat && s.CurrentSystem.Security < 0.5)
            {
                retreated = true;
                retreatReason = $"Belt threat ({reqThreat:0}) exceeded AFK drone defense ({defPower:0}). Auto-warped to Starport.";
                DockAtStationInternal(s);
            }
            else if (freeM3 > 1.0)
            {
                double m3PerSec = ComputeMiningM3PerSec(s);
                long effectiveSec = Math.Min(elapsedSec, 7_200L); // Cap closed-game offline mining at 2h trickle
                double targetM3 = Math.Min(freeM3 * 0.35, m3PerSec * effectiveSec * 0.15);
                var ores = s.CurrentSystem.AvailableOres();
                var primaryOre = ores[_rng.Next(ores.Count)];
                var info = ResourceCatalog.Ore(primaryOre);
                int units = (int)(targetM3 / Math.Max(0.05, info.VolumeM3));
                if (units > 0)
                {
                    s.OreHold[primaryOre] = s.OreHold.GetValueOrDefault(primaryOre, 0) + units;
                    minedM3 = units * info.VolumeM3;
                    s.Wealth.TotalOreMinedM3 += minedM3;
                    minedSummary = $"{units:N0} {info.DisplayName} ({minedM3:N1} m3)";
                }
                if (s.CurrentSystem.Security <= 0.7 && effectiveSec >= 300)
                {
                    ratsRepelled = (int)Math.Min(12, effectiveSec / 300L);
                    long perRat = s.CurrentSystem.Security >= 0.5 ? 5_000L :
                                  s.CurrentSystem.Security >= 0.1 ? 20_000L : 65_000L;
                    ratBounties = ratsRepelled * perRat;
                    s.Credits += ratBounties;
                    s.Wealth.LifetimeRattingCr += ratBounties;
                    s.Wealth.SessionEarnedCr += ratBounties;
                    s.Wealth.TotalRatsDestroyed += ratsRepelled;
                }
            }
        }

        s.LastActiveAtMs = now;

        // Tick ship leases & hired mining foreman crews (online + offline)
        TickShipLeasesAndForemen(s, now);

        if (isResumeFromOffline && elapsedSec >= 30 &&
            (minedM3 > 0.1 || moonOreUnits > 0 || jobsCompleted > 0 || skillsDone.Count > 0 || sovTaxCr > 0 || retreated))
        {
            s.OfflineSummary = new OfflineProgressSummary
            {
                ElapsedSeconds = elapsedSec,
                MinedOreM3 = minedM3,
                MinedOreSummary = minedSummary,
                RatsRepelled = ratsRepelled,
                RatBountiesCr = ratBounties,
                RetreatedToCitadel = retreated,
                RetreatReason = retreatReason,
                MoonOreUnits = moonOreUnits,
                JobsCompleted = jobsCompleted,
                SkillsCompleted = skillsDone,
                SovTaxCr = sovTaxCr
            };
        }
    }

    public double ComputeMiningM3PerSec(GameState s)
    {
        float miningSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Mining, 1) - 1) * 0.10f;
        float stripSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.StripMining, 1) - 1) * 0.12f;
        float shipBonus = 1f + s.ActiveShip.MiningBonusPct / 100f;
        float mluBonus = 1f + s.Modules.Sum(m =>
            GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.MiningUpgrade
                ? d.PowerValue : 0f);

        double total = 0.0;
        foreach (var m in s.Modules)
        {
            if (!GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d)) continue;
            if (d.Category == ModuleCategory.MiningLaser)
                total += (d.PowerValue * miningSkill * shipBonus * mluBonus) / Math.Max(1f, d.CycleSeconds);
            else if (d.Category == ModuleCategory.StripMiner)
                total += (d.PowerValue * stripSkill * shipBonus * mluBonus) / Math.Max(1f, d.CycleSeconds);
        }
        return total;
    }

    public double ComputeWeaponDps(GameState s)
    {
        float gunnerySkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Gunnery, 1) - 1) * 0.08f;
        float dmgBonus = 1f + s.Modules.Sum(m =>
            GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.WeaponUpgrade
                ? d.PowerValue : 0f);
        double total = 0.0;
        foreach (var m in s.Modules)
        {
            if (!GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d)) continue;
            if (d.Category is ModuleCategory.Turret or ModuleCategory.Missile)
                total += (d.PowerValue * gunnerySkill * (1f + s.ActiveShip.CombatBonusPct / 100f) * dmgBonus) / Math.Max(0.5f, d.CycleSeconds);
        }
        return total;
    }

    public double ComputeDroneDps(GameState s)
    {
        if (s.ActiveShip.DroneBandwidth <= 0) return 0.0;
        float droneSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.DroneOps, 1) - 1) * 0.10f;
        return (28.0 * s.ActiveShip.DroneBandwidth * droneSkill) / 2.0;
    }

    public float GetSiteDistanceAu(GameState s, WarpSite site)
    {
        if (site.Id == s.CurrentSiteId) return 0f;
        var cur = s.WarpSites.FirstOrDefault(w => w.Id == s.CurrentSiteId);
        if (cur == null) return Math.Max(6.5f, site.DistanceAu);
        float dx = site.SystemX - cur.SystemX;
        float dz = site.SystemZ - cur.SystemZ;
        float d = MathF.Sqrt(dx * dx + dz * dz);
        return Math.Max(6.5f, d);
    }

    public void Tick(float dt)
    {
        if (dt <= 0f) return;
        dt = Math.Min(dt, 0.1f);
        lock (_lock)
        {
            var s = State;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            if (s.StatusToastTtl > 0f)
            {
                s.StatusToastTtl -= dt;
                if (s.StatusToastTtl <= 0f) s.StatusToast = null;
            }

            if (s.TrophyToastTtl > 0f)
            {
                s.TrophyToastTtl -= dt;
                if (s.TrophyToastTtl <= 0f)
                {
                    s.TrophyToastTitle = null;
                    if (_trophyToastQueue.Count > 0)
                    {
                        var next = _trophyToastQueue.Dequeue();
                        s.TrophyToastTitle = next.Title;
                        s.TrophyToastDifficulty = next.Difficulty;
                        s.TrophyToastTtl = 4.5f;
                    }
                }
            }
            else if (_trophyToastQueue.Count > 0)
            {
                var next = _trophyToastQueue.Dequeue();
                s.TrophyToastTitle = next.Title;
                s.TrophyToastDifficulty = next.Difficulty;
                s.TrophyToastTtl = 4.5f;
            }

            _trophyEvalTimer += dt;
            if (_trophyEvalTimer >= 2.0f)
            {
                _trophyEvalTimer = 0f;
                EvaluateTrophiesLocked(s);
            }

            if (_gameJolt.IsAuthenticated)
            {
                _gameJoltPingTimer += dt;
                if (_gameJoltPingTimer >= 30.0f)
                {
                    _gameJoltPingTimer = 0f;
                    _ = Task.Run(() => _gameJolt.PingSessionAsync());
                }
                _gameJoltScoreSyncTimer += dt;
                if (_gameJoltScoreSyncTimer >= 60.0f)
                {
                    _gameJoltScoreSyncTimer = 0f;
                    SyncGameJoltScores(force: false);
                }
            }

            if (s.ShieldHitFlash > 0f) s.ShieldHitFlash = Math.Max(0f, s.ShieldHitFlash - dt * 2.4f);
            if (s.CameraShakeIntensity > 0f) s.CameraShakeIntensity = Math.Max(0f, s.CameraShakeIntensity - dt * 2.8f);

            if (s.ShowLoginScreen) return;

            // Deliver delayed NPC chat replies (~1.9s realistic response time)
            if (_pendingChatReplies.Count > 0)
            {
                for (int i = 0; i < _pendingChatReplies.Count; )
                {
                    if (now >= _pendingChatReplies[i].DeliverAtMs)
                    {
                        var act = _pendingChatReplies[i].Action;
                        _pendingChatReplies.RemoveAt(i);
                        act(s);
                    }
                    else i++;
                }
            }

            // Passive timers (skills, manufacturing, moons, sov tax) every 1.0s
            _passiveTickTimer += dt;
            if (_passiveTickTimer >= 1.0f)
            {
                _passiveTickTimer = 0f;
                ProcessOfflineProgress(s, isResumeFromOffline: false);
            }

            // Auto-save every 15s & debounced cloud push
            _autoSaveTimer += dt;
            if (_dirty) _syncDirty = true;
            if (_autoSaveTimer >= 15f && _dirty)
            {
                _autoSaveTimer = 0f;
                s.SaveUpdatedAtMs = now;
                _saveManager.Save(s);
                _dirty = false;
            }

            if (_persistToDisk && _initialSyncDone && _syncDirty &&
                s.Settings.AutoSyncEnabled && !string.IsNullOrWhiteSpace(s.Settings.SyncServerUrl))
            {
                _syncDebounceTimer += dt;
                if (_syncDebounceTimer >= 8f)
                {
                    _syncDebounceTimer = 0f;
                    _syncDirty = false;
                    _ = Task.Run(() => PushCurrentSaveAsync(force: false));
                }
            }
            else
            {
                _syncDebounceTimer = 0f;
            }

            // Update VFX lifetimes
            for (int i = s.Beams.Count - 1; i >= 0; i--)
            {
                s.Beams[i].Ttl -= dt;
                if (s.Beams[i].Ttl <= 0f) s.Beams.RemoveAt(i);
            }
            for (int i = s.Explosions.Count - 1; i >= 0; i--)
            {
                s.Explosions[i].Age += dt;
                if (s.Explosions[i].Age >= s.Explosions[i].MaxAge) s.Explosions.RemoveAt(i);
            }
            for (int i = s.FloatingTexts.Count - 1; i >= 0; i--)
            {
                s.FloatingTexts[i].Age += dt;
                if (s.FloatingTexts[i].Age >= s.FloatingTexts[i].MaxAge) s.FloatingTexts.RemoveAt(i);
            }
            for (int i = s.Missiles.Count - 1; i >= 0; i--)
            {
                var ms = s.Missiles[i];
                ms.Age += dt;
                if (ms.TargetEntityId != null)
                {
                    var tgt = s.Entities.Find(e => e.Id == ms.TargetEntityId);
                    if (tgt != null)
                    {
                        ms.EndX = tgt.X; ms.EndY = tgt.Y; ms.EndZ = tgt.Z;
                    }
                }
                if (ms.Age >= ms.FlightDuration)
                {
                    s.Explosions.Add(new ExplosionVfx
                    {
                        X = ms.EndX, Y = ms.EndY, Z = ms.EndZ,
                        Radius = 0.85f, R = ms.R, G = ms.G, B = ms.B,
                        Age = 0f, MaxAge = 0.34f
                    });
                    s.Missiles.RemoveAt(i);
                }
            }
            foreach (var e in s.Entities)
            {
                if (e.HitFlash > 0f) e.HitFlash = Math.Max(0f, e.HitFlash - dt * 3.0f);
            }

            // Scan wave expansion
            if (s.ScanWaveProgress >= 0f)
            {
                float scanSpeed = 0.52f * (1f + s.ActiveShip.ScanBonusPct / 100f) *
                                  (1f + (s.SkillLevels.GetValueOrDefault(SkillType.Exploration, 1) - 1) * 0.12f);
                s.ScanWaveProgress += dt * scanSpeed;
                if (s.ScanWaveProgress >= 1f)
                {
                    s.ScanWaveProgress = -1f;
                    RevealHiddenStashes(s);
                }
            }

            if (s.FlightMode == FlightMode.Docked)
            {
                s.ShipSpeedMs = 0f;
                s.Shield = s.MaxShield;
                s.Armor = s.MaxArmor;
                s.Hull = s.MaxHull;
                s.Capacitor = s.MaxCapacitor;
                s.IsInCitadelTether = false;
                return;
            }

            // Gate cloak countdown
            if (s.GateCloakRemainingSec > 0f)
                s.GateCloakRemainingSec = Math.Max(0f, s.GateCloakRemainingSec - dt);

            // Check Citadel Safe Tether (never active while warping/jumping)
            var citadel = (s.FlightMode is FlightMode.Warping or FlightMode.Jumping)
                ? null
                : s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
            s.IsInCitadelTether = citadel != null &&
                                  Dist(s.ShipX, s.ShipY, s.ShipZ, citadel.X, citadel.Y, citadel.Z) <= citadel.Radius + 62f;

            // Check Warp Bubbles & Scramblers (ignored once already in warp/jump or inside Citadel Safe Tether)
            if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping || s.IsInCitadelTether)
            {
                s.InWarpBubble = false;
                s.WarpScrambleStrength = 0;
                s.FinalBossWebbed = false;
            }
            else
            {
                s.InWarpBubble = s.Entities.Any(e => e.Type == EntityType.WarpBubble &&
                    Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= e.BubbleRadius);
                s.WarpScrambleStrength = s.Entities
                    .Where(e => e.Type == EntityType.PirateRat && e.ScramStrength > 0 &&
                                !(e.IsGanker && !string.IsNullOrEmpty(e.NpcTargetEntityId)) &&
                                Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= e.AttackRangeKm + 4f)
                    .Sum(e => e.ScramStrength);
                s.FinalBossWebbed = false;
            }

            // Final Boss Arena: Stationary structure + 5-min wave spawner + inescapable massive forcefield + bubble/tackle/web
            TickFinalBossArena(s, dt);

            bool warpBlocked = IsWarpDisrupted(s);
            if (s.FinalBossArenaActive)
            {
                int mins = (int)(s.FinalBossWaveTimer / 60f);
                int secs = (int)(s.FinalBossWaveTimer % 60f);
                s.DangerAlertText = s.FinalBossWaveTimer > 0f
                    ? $"FINAL BOSS ARENA LOCKED • BUBBLED/TACKLED/WEBBED • WAVES: {mins:D2}:{secs:D2} • DESTROY THE OBSIDIAN SOVEREIGN!"
                    : "FINAL BOSS ARENA LOCKED • BUBBLED/TACKLED/WEBBED • HANGARS EXHAUSTED — FINISH THE STRUCTURE!";
                if (s.AutopilotActive)
                {
                    s.AutopilotActive = false;
                }
            }
            else if (warpBlocked)
            {
                s.DangerAlertText = s.InWarpBubble
                    ? "INTERDICTION BUBBLE ACTIVE — BURN OUT WITH AB/MWD OR CRASH GATE!"
                    : $"WARP SCRAMBLED (STR {s.WarpScrambleStrength} vs STAB {s.PlayerWarpStability()}) — CLEAR TACKLERS!";
                if (s.AutopilotActive)
                {
                    s.AutopilotActive = false;
                    AppendLog("Autopilot disengaged: hostile interdiction detected!", 0xFFEF4444);
                }
            }
            else
            {
                s.DangerAlertText = null;
            }

            // Passive capacitor & shield regeneration (faster CAP refill during 30s gate-entry invuln)
            float capSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Capacitor, 1) - 1) * 0.08f;
            float invulnCapBoost = s.GateCloakRemainingSec > 0f ? 1.45f : 1.0f;
            float capPerSec = (s.MaxCapacitor / Math.Max(10f, s.ActiveShip.CapRechargeSec)) * capSkill * invulnCapBoost;
            s.Capacitor = Math.Min(s.MaxCapacitor, s.Capacitor + capPerSec * dt);
            s.Shield = Math.Min(s.MaxShield, s.Shield + s.MaxShield * 0.012f * dt);

            if (s.IsInCitadelTether)
            {
                s.Shield = Math.Min(s.MaxShield, s.Shield + s.MaxShield * 0.18f * dt);
                s.Armor = Math.Min(s.MaxArmor, s.Armor + s.MaxArmor * 0.18f * dt);
                s.Capacitor = Math.Min(s.MaxCapacitor, s.Capacitor + s.MaxCapacitor * 0.18f * dt);
            }

            // Flight & Propulsion
            if (s.MovePingAge >= 0f)
            {
                s.MovePingAge += dt;
                if (s.MovePingAge >= 1.25f) s.MovePingAge = -1f;
            }
            TickFlight(s, dt, warpBlocked);

            // Modules
            TickModules(s, dt);

            // Drones
            TickDrones(s, dt);

            // Pirate Rats & Sentry Turrets
            TickNpcCombat(s, dt);

            // Autopilot progression
            TickAutopilot(s, warpBlocked);
        }
    }

    private void TickFlight(GameState s, float dt, bool warpBlocked)
    {
        float speedMult = 1f;
        foreach (var m in s.Modules)
        {
            if (!m.Active || !GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d)) continue;
            if (d.Category == ModuleCategory.Afterburner || d.Category == ModuleCategory.Microwarpdrive)
                speedMult += d.PowerValue;
        }
        float maxSpeedMs = s.ActiveShip.MaxSpeedMs * speedMult;
        if (s.FinalBossWebbed) maxSpeedMs *= 0.45f; // Final Boss Stasis Webifier slows ship by 55%
        float worldSpeedScale = 0.024f; // visual world units per m/s

        if (s.FlightMode == FlightMode.Jumping)
        {
            s.JumpProgress += dt / 3.6f;
            s.ShipPitch = 0f;
            s.ShipRoll = Lerp(s.ShipRoll, 0f, dt * 6f);

            if (s.JumpProgress < 0.42f)
            {
                // Phase 1: Smoothly align and fly directly into the Stargate portal center
                float u = Math.Clamp(s.JumpProgress / 0.42f, 0f, 1f);
                float ease = u * u * (2f - u);
                float dx = s.JumpGateX - s.JumpStartX;
                float dz = s.JumpGateZ - s.JumpStartZ;
                if (MathF.Abs(dx) + MathF.Abs(dz) > 0.05f)
                {
                    float targetYaw = MathF.Atan2(dx, dz);
                    s.ShipYaw = LerpAngle(s.ShipYaw, targetYaw, dt * 8f);
                }
                s.ShipX = Lerp(s.JumpStartX, s.JumpGateX, ease);
                s.ShipY = Lerp(s.JumpStartY, s.JumpGateY, ease);
                s.ShipZ = Lerp(s.JumpStartZ, s.JumpGateZ, ease);
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs * 2.4f, dt * 3.5f);
                s.JumpGateOffset = 0f;
            }
            else if (s.JumpProgress < 0.78f)
            {
                // Phase 2: Inside hyperspace tunnel between systems (entities hidden cleanly)
                s.JumpGateOffset = 1000f;
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs * 4.0f, dt * 4f);
            }
            else
            {
                // Phase 3: Load destination system and emerge smoothly out of the destination Stargate portal
                if (!s.JumpDestinationLoaded)
                    LoadJumpDestinationGrid(s, s.JumpTargetSystemId);

                float u = Math.Clamp((s.JumpProgress - 0.78f) / 0.22f, 0f, 1f);
                float inv = 1f - u;
                float easeOut = 1f - inv * inv * inv;
                s.ShipX = 0f;
                s.ShipY = 0f;
                s.ShipZ = Lerp(-15f, 2f, easeOut);
                s.ShipYaw = 0f;
                s.ShipSpeedMs = maxSpeedMs * 1.3f * inv * inv;
                s.JumpGateOffset = 0f;
            }

            if (s.JumpProgress >= 1f)
                CompleteStargateJump(s);
            return;
        }

        if (s.FlightMode == FlightMode.Aligning)
        {
            if (warpBlocked)
            {
                s.FlightMode = FlightMode.Idle;
                s.AlignProgress = 0f;
                ShowToast("Warp disrupted by hostile interdiction!");
                return;
            }
            float prevAlignYaw = s.ShipYaw;
            s.ShipYaw = LerpAngle(s.ShipYaw, s.WarpHeadingYaw, dt * 5.0f);
            float alignYawDelta = NormalizeAngle(s.ShipYaw - prevAlignYaw);
            s.ShipRoll = Lerp(s.ShipRoll, Math.Clamp(-alignYawDelta * 12f, -0.45f, 0.45f), dt * 5f);
            s.ShipPitch = Lerp(s.ShipPitch, 0f, dt * 5f);

            s.AlignProgress += dt / Math.Max(1.4f, s.ActiveShip.AlignTimeSec);
            s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs * 0.78f, dt * 2.2f);
            s.ShipX += MathF.Sin(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            s.ShipZ += MathF.Cos(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            if (s.AlignProgress >= 1f)
            {
                s.FlightMode = FlightMode.Warping;
                s.WarpProgress = 0f;
                s.WarpElapsedSec = 0f;
                s.WarpDepartureOffset = 0f;
                s.WarpArrivalOffset = 0f;
                s.WarpDestinationLoaded = false;
                s.WarpCurrentSpeedAu = 0.05f;
                s.ShipYaw = s.WarpHeadingYaw;
                s.ShipPitch = 0f;
                s.ShipRoll = 0f;
                s.GateCloakRemainingSec = 0f;
                s.Beams.Clear();
                foreach (var m in s.Modules)
                {
                    bool keepActive = GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var md) &&
                        md.Category is ModuleCategory.ShieldBooster or ModuleCategory.ArmorRepairer
                            or ModuleCategory.CapBattery or ModuleCategory.AutoLoot
                            or ModuleCategory.SectorClaimLink or ModuleCategory.EccmArray;
                    if (!keepActive)
                    {
                        m.Active = false;
                        m.CycleProgress = 0f;
                    }
                    m.TargetEntityId = null;
                }
            }
            return;
        }

        if (s.FlightMode == FlightMode.Warping)
        {
            s.WarpElapsedSec += dt;
            float totalSec = Math.Max(4.8f, s.WarpTotalSec);
            float t = Math.Clamp(s.WarpElapsedSec / totalSec, 0f, 1f);
            s.WarpProgress = t;
            s.ShipYaw = s.WarpHeadingYaw;
            s.ShipPitch = 0f;
            s.ShipRoll = 0f;

            float accelFrac = Math.Min(0.35f, 2.0f / totalSec);
            float decelStart = Math.Max(accelFrac + 0.15f, 1f - 2.3f / totalSec);
            float cruiseAu = Math.Max(1.5f, s.ActiveShip.WarpSpeedAu);

            if (t < accelFrac)
            {
                // Phase 1: Exponential warp acceleration — departure grid rockets behind the ship
                float u = t / accelFrac;
                float speedFrac = u * u * u;
                s.WarpCurrentSpeedAu = Math.Max(0.04f, cruiseAu * speedFrac);
                s.WarpDepartureOffset += (28f + speedFrac * 820f) * dt;
            }
            else if (t < decelStart)
            {
                // Phase 2: Full-speed hyperspace cruise — departure grid completely left behind
                s.WarpCurrentSpeedAu = cruiseAu;
                s.WarpDepartureOffset = 2500f;
            }
            else
            {
                // Phase 3: Smooth EVE deceleration — destination grid rushes in from ahead and brakes
                var dest = s.WarpSites.FirstOrDefault(w => w.Id == s.WarpTargetSiteId);
                if (!s.WarpDestinationLoaded)
                {
                    PreloadDestinationGrid(s, dest);
                    s.WarpDestinationLoaded = true;
                }
                float u = Math.Clamp((t - decelStart) / Math.Max(0.05f, 1f - decelStart), 0f, 1f);
                float inv = 1f - u;
                float curve = inv * inv * inv;
                s.WarpCurrentSpeedAu = Math.Max(0.02f, cruiseAu * curve);
                s.WarpArrivalOffset = 520f * curve;
            }

            // Smoothly update remaining AU distance
            s.WarpDistanceRemainingAu = Math.Max(0f, s.WarpDistanceTotalAu * (1f - t));
            s.ShipSpeedMs = s.WarpCurrentSpeedAu * 1_495_978f;

            if (t >= 1f)
            {
                var dest = s.WarpSites.FirstOrDefault(w => w.Id == s.WarpTargetSiteId);
                CompleteWarpArrival(s, dest);
            }
            return;
        }

        bool bastionActive = s.Modules.Any(m => m.Active && m.ModuleId == "bastion_mk1");
        if (bastionActive)
        {
            s.ShipSpeedMs = 0f;
            s.ShipRoll = Lerp(s.ShipRoll, 0f, dt * 5f);
            return;
        }

        var target = s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId);
        float prevYaw = s.ShipYaw;

        if ((s.FlightMode == FlightMode.Approach || s.FlightMode == FlightMode.Orbit || s.FlightMode == FlightMode.KeepAtRange) && target != null)
        {
            float dx = target.X - s.ShipX;
            float dy = target.Y - s.ShipY;
            float dz = target.Z - s.ShipZ;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float desiredDist = s.FlightMode == FlightMode.Approach
                ? target.Radius + 2.5f
                : Math.Max(target.Radius + 3.2f, s.Settings.OrbitRangeKm);

            // Mining autopilot holds the ship at a practical laser range instead of
            // flying all the way into the asteroid's surface.
            if (s.FlightMode == FlightMode.Approach && target.Type == EntityType.Asteroid)
            {
                var activeMiner = s.Modules
                    .Where(m => m.Active && m.TargetEntityId == target.Id &&
                                GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var md) &&
                                md.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner)
                    .Select(m => GameCatalog.ModuleById[m.ModuleId].RangeKm)
                    .DefaultIfEmpty(0f)
                    .Max();
                if (activeMiner > 0f)
                    desiredDist = target.Radius + Math.Max(2.0f, activeMiner - 1.5f);
            }

            if (s.FlightMode == FlightMode.Orbit)
            {
                float radialErr = dist - desiredDist;
                float tx = -dz / Math.Max(0.01f, dist);
                float tz = dx / Math.Max(0.01f, dist);
                float rx = dx / Math.Max(0.01f, dist);
                float rz = dz / Math.Max(0.01f, dist);
                float pull = Math.Clamp(radialErr * 0.25f, -0.7f, 0.7f);
                float dirX = tx + rx * pull;
                float dirZ = tz + rz * pull;
                float targetYaw = MathF.Atan2(dirX, dirZ);
                s.ShipYaw = LerpAngle(s.ShipYaw, targetYaw, dt * 2.6f);
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs * 0.82f, dt * 2.0f);
                s.ShipY = Lerp(s.ShipY, target.Y, dt * 0.7f);
            }
            else if (s.FlightMode == FlightMode.KeepAtRange && dist < desiredDist - 2.0f)
            {
                // Back off / kite away from target to maintain optimal range
                float targetYaw = MathF.Atan2(-dx, -dz);
                s.ShipYaw = LerpAngle(s.ShipYaw, targetYaw, dt * 3.0f);
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs * 0.88f, dt * 2.2f);
                s.ShipY = Lerp(s.ShipY, target.Y, dt * 0.7f);
            }
            else if (dist > desiredDist + 0.6f)
            {
                float targetYaw = MathF.Atan2(dx, dz);
                s.ShipYaw = LerpAngle(s.ShipYaw, targetYaw, dt * 3.0f);
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs, dt * 2.2f);
                s.ShipY = Lerp(s.ShipY, target.Y, dt * 0.9f);
            }
            else
            {
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, 0f, dt * 3.0f);
            }

            s.ShipX += MathF.Sin(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            s.ShipZ += MathF.Cos(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            if (s.ShipSpeedMs > 15f) s.GateCloakRemainingSec = 0f;

            // Auto-complete pending Dock, Stargate Jump, Wreck Salvage, or Relic Vault Crack when Approach brings us into range
            if (s.FlightMode == FlightMode.Approach && s.PendingInteractEntityId == target.Id)
            {
                float newDist = Dist(s.ShipX, s.ShipY, s.ShipZ, target.X, target.Y, target.Z);
                if (target.Type == EntityType.Stargate && target.TargetSystemId != null && newDist <= target.Radius + 22f)
                {
                    s.PendingInteractEntityId = null;
                    InitiateGateJump(s, target.TargetSystemId);
                    return;
                }
                if (target.Type == EntityType.Station && newDist <= target.Radius + 62f)
                {
                    s.PendingInteractEntityId = null;
                    DockAtStationInternal(s);
                    return;
                }
                if (target.Type == EntityType.RiftExit && newDist <= 20f)
                {
                    s.PendingInteractEntityId = null;
                    ExitAlienSpaceInternal(s);
                    return;
                }
                if (target.Type == EntityType.Wreck && newDist <= 16f)
                {
                    s.PendingInteractEntityId = null;
                    LootWreckInternal(s, target);
                    s.FlightMode = FlightMode.Idle;
                    return;
                }
                if (target.Type == EntityType.Stash && newDist <= 18f)
                {
                    s.PendingInteractEntityId = null;
                    CrackStashInternal(s, target);
                    s.FlightMode = FlightMode.Idle;
                    return;
                }
            }
        }
        else if (s.FlightMode == FlightMode.MoveToPoint)
        {
            float dx = s.MoveTargetX - s.ShipX;
            float dz = s.MoveTargetZ - s.ShipZ;
            float dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 1.2f)
            {
                s.FlightMode = FlightMode.Idle;
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, 0f, dt * 3.0f);
            }
            else
            {
                float desiredYaw = MathF.Atan2(dx, dz);
                s.ShipYaw = NormalizeAngle(s.ShipYaw + NormalizeAngle(desiredYaw - s.ShipYaw) * Math.Clamp(dt * 3.8f, 0f, 1f));
                float targetSpd = dist < 4.0f ? maxSpeedMs * Math.Clamp(dist / 4.0f, 0.25f, 1f) : maxSpeedMs;
                s.ShipSpeedMs = Lerp(s.ShipSpeedMs, targetSpd, dt * 2.4f);
                s.ShipX += MathF.Sin(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
                s.ShipZ += MathF.Cos(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
                if (s.ShipSpeedMs > 15f) s.GateCloakRemainingSec = 0f;
            }
        }
        else if (s.FlightMode == FlightMode.ManualForward)
        {
            s.ShipSpeedMs = Lerp(s.ShipSpeedMs, maxSpeedMs, dt * 2.4f);
            s.ShipX += MathF.Sin(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            s.ShipZ += MathF.Cos(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            if (s.ShipSpeedMs > 15f) s.GateCloakRemainingSec = 0f;
        }
        else
        {
            s.ShipSpeedMs = Lerp(s.ShipSpeedMs, 0f, dt * 2.6f);
            s.ShipX += MathF.Sin(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
            s.ShipZ += MathF.Cos(s.ShipYaw) * s.ShipSpeedMs * worldSpeedScale * dt;
        }

        // Smooth banking roll into turns for PC cinematic feel
        float yawDelta = NormalizeAngle(s.ShipYaw - prevYaw);
        float targetRoll = Math.Clamp(-yawDelta * 14f, -0.55f, 0.55f);
        s.ShipRoll = Lerp(s.ShipRoll, targetRoll, dt * 5f);
    }

    private void TickModules(GameState s, float dt)
    {
        bool bastionActive = s.Modules.Any(m => m.Active && m.ModuleId == "bastion_mk1");
        // Tick player EWAR & ECCM timers
        if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping)
        {
            s.PlayerTargetPaintedTimer = 0f;
            s.PlayerSensorDisruptedTimer = 0f;
            s.PlayerEcmJammedTimer = 0f;
            s.PlayerEccmActiveTimer = 0f;
            s.Beams.Clear();
            bool isDocked = s.FlightMode == FlightMode.Docked;
            foreach (var m in s.Modules)
            {
                bool keepActive = !isDocked && GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var md) &&
                    md.Category is ModuleCategory.ShieldBooster or ModuleCategory.ArmorRepairer
                        or ModuleCategory.CapBattery or ModuleCategory.AutoLoot
                        or ModuleCategory.SectorClaimLink or ModuleCategory.EccmArray;
                if (keepActive)
                {
                    m.TargetEntityId = null;
                }
                else if (m.Active || m.CycleProgress > 0f || m.TargetEntityId != null)
                {
                    m.Active = false;
                    m.CycleProgress = 0f;
                    m.TargetEntityId = null;
                }
            }
            return;
        }
        else
        {
            if (s.PlayerTargetPaintedTimer > 0f) s.PlayerTargetPaintedTimer = Math.Max(0f, s.PlayerTargetPaintedTimer - dt);
            if (s.PlayerSensorDisruptedTimer > 0f) s.PlayerSensorDisruptedTimer = Math.Max(0f, s.PlayerSensorDisruptedTimer - dt);
            if (s.PlayerEcmJammedTimer > 0f) s.PlayerEcmJammedTimer = Math.Max(0f, s.PlayerEcmJammedTimer - dt);
            if (s.PlayerEcmImmunityTimer > 0f) s.PlayerEcmImmunityTimer = Math.Max(0f, s.PlayerEcmImmunityTimer - dt);
            if (s.PlayerEccmActiveTimer > 0f) s.PlayerEccmActiveTimer = Math.Max(0f, s.PlayerEccmActiveTimer - dt);
        }

        float miningSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Mining, 1) - 1) * 0.10f;
        float stripSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.StripMining, 1) - 1) * 0.12f;
        float gunnerySkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Gunnery, 1) - 1) * 0.08f;
        float shieldSkill = (1f + (s.SkillLevels.GetValueOrDefault(SkillType.ShieldOps, 1) - 1) * 0.08f) * (bastionActive ? 1.85f : 1f);
        float armorSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.ArmorOps, 1) - 1) * 0.08f;
        if (bastionActive && s.Shield < s.MaxShield)
            s.Shield = Math.Min(s.MaxShield, s.Shield + s.MaxShield * 0.025f * dt);

        float mluBonus = 1f + s.Modules.Sum(m =>
            GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.MiningUpgrade
                ? d.PowerValue : 0f);
        float dmgBonus = (1f + s.Modules.Sum(m =>
            GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.WeaponUpgrade
                ? d.PowerValue : 0f)) * (bastionActive ? 1.65f : 1f);

        foreach (var m in s.Modules)
        {
            if (!m.Active || !GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var def)) continue;
            if (def.Category == ModuleCategory.JumpPortalDrive)
            {
                if (s.ActiveShip.ShipClass != ShipClass.Hauler)
                {
                    ShowToast("Singularity Jump Portal requires a Titan Freighter.");
                    return;
                }
                s.JumpPortalMapMode = true;
                s.ActiveOverlay = ActiveOverlay.StarMap;
                ShowToast("SINGULARITY PORTAL ONLINE — Select any star system on the Star Map!");
                return;
            }
            if (def.CycleSeconds <= 0f) continue;

            // Continuous beam visual for active miners (Mining Lasers, Strip Miners & Ice Harvesters)
            if (def.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting)
            {
                var rock = m.TargetEntityId != null
                    ? s.Entities.FirstOrDefault(e => e.Id == m.TargetEntityId && e.Type == EntityType.Asteroid && e.RemainingUnits > 0)
                    : null;

                if (rock == null)
                {
                    // Previous rock exploded/depleted: advance to next LOCKED asteroid first!
                    var alreadyTargeted = new HashSet<string>(
                        s.Modules.Where(x => x.Active && x.SlotIndex != m.SlotIndex && x.TargetEntityId != null)
                                 .Select(x => x.TargetEntityId!));

                    var lockedRocks = s.LockedEntityIds
                        .Select(id => s.Entities.FirstOrDefault(e => e.Id == id && e.Type == EntityType.Asteroid && e.RemainingUnits > 0))
                        .Where(e => e != null)
                        .Cast<SpaceEntity>()
                        .ToList();

                    rock = lockedRocks.FirstOrDefault(r => !alreadyTargeted.Contains(r.Id))
                           ?? lockedRocks.FirstOrDefault();

                    if (rock == null)
                    {
                        rock = s.Entities
                            .Where(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0)
                            .OrderBy(e => Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) - e.Radius))
                            .FirstOrDefault();
                        if (rock != null && !s.LockedEntityIds.Contains(rock.Id) && s.LockedEntityIds.Count < s.ActiveShip.MaxTargets)
                            s.LockedEntityIds.Add(rock.Id);
                    }

                    if (rock != null)
                    {
                        m.TargetEntityId = rock.Id;
                    }
                    else
                    {
                        m.Active = false;
                        m.CycleProgress = 0f;
                        m.TargetEntityId = null;
                        s.Beams.RemoveAll(b => b.Id == $"mine_{m.SlotIndex}");
                        continue;
                    }
                }

                float dRock = Dist(s.ShipX, s.ShipY, s.ShipZ, rock.X, rock.Y, rock.Z) - rock.Radius;
                if (dRock > def.RangeKm + 1.0f)
                {
                    // Mining autopilot: only auto-approach when idle or already approaching,
                    // never hijack manual flight (MoveToPoint, ManualForward, Orbit, KeepAtRange).
                    if (s.FlightMode is FlightMode.Idle or FlightMode.Approach &&
                        s.PendingInteractEntityId == null)
                    {
                        s.SelectedEntityId = rock.Id;
                        s.FlightMode = FlightMode.Approach;
                    }
                    continue;
                }

                // Refresh live mining beam stream (yellow-orange main stream with pink swirls; cyan for Cryo Harvesters)
                bool isIceBeam = def.Category == ModuleCategory.IceHarvesting;
                float beamR = isIceBeam ? 0.20f : 1.00f;
                float beamG = isIceBeam ? 0.88f : 0.78f;
                float beamB = isIceBeam ? 1.00f : 0.12f;
                float beamW = isIceBeam ? 0.32f : (def.Category == ModuleCategory.StripMiner ? 0.30f : 0.22f);

                UpsertBeam(s, $"mine_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, rock.X, rock.Y, rock.Z,
                    beamR, beamG, beamB, beamW, true, 0.25f, isSwirl: true);
            }

            // Continuous beam visual & smooth multi-second capture for active Sector Claim Link
            if (def.Category == ModuleCategory.SectorClaimLink)
            {
                var beacon = s.Entities.FirstOrDefault(e => e.Type == EntityType.SovBeacon && e.CrackProgress < 1f);
                bool ratsAlive = s.Entities.Any(x => x.Type == EntityType.PirateRat);
                bool alreadyOwned = s.ConqueredSystems.ContainsKey(s.CurrentSystemId);
                if (beacon == null || ratsAlive || alreadyOwned)
                {
                    s.Beams.RemoveAll(b => b.Id == $"claim_{m.SlotIndex}");
                    m.CycleProgress = 0f;
                    continue;
                }

                float dBeacon = Dist(s.ShipX, s.ShipY, s.ShipZ, beacon.X, beacon.Y, beacon.Z) - beacon.Radius;
                float claimRange = Math.Max(25f, def.RangeKm);
                if (dBeacon > claimRange)
                {
                    s.Beams.RemoveAll(b => b.Id == $"claim_{m.SlotIndex}");
                    m.CycleProgress = 0f;
                    continue;
                }

                UpsertBeam(s, $"claim_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, beacon.X, beacon.Y, beacon.Z,
                    1.00f, 0.78f, 0.12f, 0.28f, true, 0.25f, isSwirl: true);

                float sovSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Sovereignty, 1) - 1) * 0.15f;
                beacon.CrackProgress = Math.Min(1f, beacon.CrackProgress + 0.25f * sovSkill * dt);
                m.CycleProgress = beacon.CrackProgress;

                if (beacon.CrackProgress >= 1f)
                {
                    beacon.Name = $"{s.CurrentSystem.Name} Sovereignty [CLAIMED]";
                    s.Beams.RemoveAll(b => b.Id == $"claim_{m.SlotIndex}");
                    m.CycleProgress = 0f;
                    if (!s.ConqueredSystems.ContainsKey(s.CurrentSystemId))
                    {
                        s.ConqueredSystems[s.CurrentSystemId] = new ConqueredSystemState { SystemId = s.CurrentSystemId };
                        bool isApex = s.CurrentSystemId == "apex_throne";
                        bool winTriggered = isApex && !s.HasWonGame;
                        if (winTriggered)
                        {
                            s.Credits += 500_000_000L;
                            s.HasWonGame = true;
                            s.ActiveOverlay = ActiveOverlay.Victory;
                            AppendLog("VICTORY! You conquered Apex Throne and now OWN VOIDFORGE! +500,000,000 CR!", 0xFFFFD700);
                            ShowToast("GALAXY CONQUERED! YOU OWN VOIDFORGE!");
                        }
                        else
                        {
                            AppendLog($"SOVEREIGNTY CLAIMED: {s.CurrentSystem.Name} is now under your banner!", 0xFFFAAD3F);
                            ShowToast($"Conquered {s.CurrentSystem.Name}!");
                        }
                        _dirty = true;
                    }
                }
                continue;
            }

            m.CycleProgress += dt / def.CycleSeconds;
            if (m.CycleProgress < 1f) continue;
            m.CycleProgress = 0f;

            // Don't waste capacitor cycling Shield Booster or Armor Repairer when already at 100%
            if (def.Category == ModuleCategory.ShieldBooster && s.Shield >= s.MaxShield - 0.1f)
                continue;
            if (def.Category == ModuleCategory.ArmorRepairer && s.Armor >= s.MaxArmor - 0.1f)
                continue;

            float baseCapSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Capacitor, 1) - 1) * 0.08f;
            float baseCapPerSec = (s.MaxCapacitor / Math.Max(10f, s.ActiveShip.CapRechargeSec)) * baseCapSkill;
            float effectiveCapCost = def.Category switch
            {
                ModuleCategory.ShieldBooster  => Math.Max(def.CapCost, baseCapPerSec * def.CycleSeconds * 0.48f),
                ModuleCategory.Afterburner    => Math.Max(def.CapCost, baseCapPerSec * def.CycleSeconds * 0.42f),
                ModuleCategory.Microwarpdrive => Math.Max(def.CapCost, baseCapPerSec * def.CycleSeconds * 0.68f),
                _                             => def.CapCost
            };

            if (effectiveCapCost > 0f)
            {
                if (s.Capacitor < effectiveCapCost)
                {
                    m.Active = false;
                    m.CycleProgress = 0f;
                    ShowToast($"{def.Name} shut down — capacitor depleted!");
                    continue;
                }
                s.Capacitor = Math.Max(0f, s.Capacitor - effectiveCapCost);
            }

            switch (def.Category)
            {
                case ModuleCategory.MiningLaser:
                case ModuleCategory.StripMiner:
                case ModuleCategory.IceHarvesting:
                {
                    var rock = ResolveTarget(s, m, EntityType.Asteroid);
                    if (rock == null || rock.OreType == null) break;
                    var oreInfo = ResourceCatalog.Ore(rock.OreType.Value);
                    float sk = def.Category == ModuleCategory.StripMiner ? stripSkill : miningSkill;
                    // Cryo Harvesters can still mine regular ore, but at reduced yield (55%) compared to Ice
                    bool isIceOre = rock.OreType.Value.ToString().StartsWith("Ice", StringComparison.OrdinalIgnoreCase);
                    double cryoOrePenalty = (def.Category == ModuleCategory.IceHarvesting && !isIceOre) ? 0.55 : 1.0;
                    double m3Yield = def.PowerValue * sk * (1f + s.ActiveShip.MiningBonusPct / 100f) * mluBonus * cryoOrePenalty;
                    double freeM3 = Math.Max(0.0, s.OreHoldCapacityM3() - s.OreHoldUsedM3());
                    if (freeM3 < oreInfo.VolumeM3)
                    {
                        m.Active = false;
                        ShowToast("Ore hold full! Dock at Starport to store & refine.");
                        AppendLog("Ore hold full — mining laser deactivated.", 0xFFFAAD3F);
                        break;
                    }
                    int units = (int)Math.Min(rock.RemainingUnits, Math.Max(1, Math.Min(m3Yield, freeM3) / oreInfo.VolumeM3));
                    rock.RemainingUnits -= units;
                    s.OreHold[oreInfo.Type] = s.OreHold.GetValueOrDefault(oreInfo.Type, 0) + units;
                    s.Wealth.TotalOreMinedM3 += units * oreInfo.VolumeM3;
                    AdvanceContracts(s, ContractType.MiningQuota, Math.Max(1, (int)Math.Round(units * oreInfo.VolumeM3)));
                    AddFloatingText(s, rock.X, rock.Y + rock.Radius * 0.6f, rock.Z, $"+{units} {oreInfo.DisplayName}",
                        Math.Min(1f, oreInfo.R + 0.25f), Math.Min(1f, oreInfo.G + 0.25f), Math.Min(1f, oreInfo.B + 0.25f), maxAge: 1.15f);
                    _dirty = true;

                    if (rock.RemainingUnits <= 0)
                    {
                        AddCameraShake(s, 0.16f);
                        s.Explosions.Add(new ExplosionVfx
                        {
                            X = rock.X, Y = rock.Y, Z = rock.Z,
                            Radius = Math.Max(3.2f, rock.Radius * 2.2f),
                            R = oreInfo.R, G = oreInfo.G, B = oreInfo.B,
                            MaxAge = 1.4f
                        });
                        s.Entities.Remove(rock);
                        s.LockedEntityIds.Remove(rock.Id);
                        if (s.SelectedEntityId == rock.Id) s.SelectedEntityId = s.LockedEntityIds.FirstOrDefault();
                        s.Beams.RemoveAll(b => b.Id == $"mine_{m.SlotIndex}");
                        m.TargetEntityId = null;
                        AppendLog($"Asteroid depleted: {oreInfo.DisplayName} rock shattered!", 0xFFFAAD3F);
                    }
                    break;
                }

                case ModuleCategory.Smartbomb:
                {
                    if (s.GateCloakRemainingSec > 0f) break;
                    float shipBonus = 1f + s.ActiveShip.CombatBonusPct / 100f;
                    float gunMult = 1f + s.SkillLevels.GetValueOrDefault(SkillType.Gunnery) * 0.12f;
                    float aoeDmg = def.PowerValue * shipBonus * gunMult;
                    float aoeRange = def.RangeKm;
                    var targets = s.Entities
                        .Where(e => (e.Type == EntityType.PirateRat || e.Type == EntityType.WarpBubble) &&
                                    Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= aoeRange)
                        .ToList();
                    s.Explosions.Add(new ExplosionVfx { X = s.ShipX, Y = s.ShipY, Z = s.ShipZ, Radius = aoeRange * 0.75f, R = 1.0f, G = 0.62f, B = 0.16f, MaxAge = 1.15f });
                    AddCameraShake(s, 0.28f);
                    foreach (var t in targets)
                    {
                        UpsertBeam(s, $"nova_{t.Id}", s.ShipX, s.ShipY, s.ShipZ, t.X, t.Y, t.Z, 1.0f, 0.58f, 0.16f, 0.42f, false, 0.45f);
                        ApplyDamageToRat(s, t, aoeDmg, DamageType.Explosive, def.ArmorPenetration, "NOVA");
                    }
                    if (targets.Count > 0)
                    {
                        AppendLog($"NOVA SMARTBOMB DETONATED! Blasted {targets.Count} ship(s) within {(int)aoeRange} km for ~{(int)aoeDmg} Explosive dmg!", 0xFFFAAD3F);
                    }
                    break;
                }

                case ModuleCategory.Turret:
                case ModuleCategory.Missile:
                {
                    if (s.PlayerEcmJammedTimer > 0f) break;
                    var rat = m.TargetEntityId != null
                        ? s.Entities.FirstOrDefault(e => e.Id == m.TargetEntityId && IsHostileTarget(e))
                        : null;
                    if (rat == null)
                    {
                        rat = ResolveHostileTarget(s, m);
                        if (rat != null)
                        {
                            m.TargetEntityId = rat.Id;
                            if (!s.LockedEntityIds.Contains(rat.Id) && s.LockedEntityIds.Count < s.ActiveShip.MaxTargets)
                                s.LockedEntityIds.Add(rat.Id);
                            if (s.SelectedEntityId == null)
                                s.SelectedEntityId = rat.Id;
                        }
                        else
                        {
                            m.Active = false;
                            m.CycleProgress = 0f;
                            m.TargetEntityId = null;
                            break;
                        }
                    }
                    float dist = Dist(s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z);
                    float effectiveDist = Math.Max(0f, dist - rat.Radius);
                    float rangeMult = s.PlayerSensorDisruptedTimer > 0f ? (1f - s.PlayerSensorDisruptStrength) : 1f;
                    float effectiveRange = def.RangeKm * rangeMult;
                    if (effectiveDist > effectiveRange + 6f) break;

                    float baseDmg = def.PowerValue * gunnerySkill * (1f + s.ActiveShip.CombatBonusPct / 100f) * dmgBonus;
                    var (hitMult, hitLabel) = ComputePlayerWeaponAccuracy(s, def, rat, effectiveDist, effectiveRange);
                    if (def.Category == ModuleCategory.Missile)
                    {
                        // Launch a 3-missile curving salvo with staggered arcs
                        float midX = (s.ShipX + rat.X) * 0.5f;
                        float midY = (s.ShipY + rat.Y) * 0.5f;
                        float midZ = (s.ShipZ + rat.Z) * 0.5f;
                        float dx = rat.X - s.ShipX, dz = rat.Z - s.ShipZ;
                        float len = MathF.Max(0.1f, MathF.Sqrt(dx * dx + dz * dz));
                        float perpX = -dz / len, perpZ = dx / len;
                        float spread = Math.Clamp(len * 0.24f, 1.8f, 6.5f);

                        for (int k = 0; k < 3; k++)
                        {
                            float side = k == 0 ? -1f : (k == 1 ? 1f : 0f);
                            float arcY = k == 2 ? spread * 0.72f : spread * 0.32f;
                            if (s.Missiles.Count >= 36) s.Missiles.RemoveAt(0);
                            s.Missiles.Add(new MissileVfx
                            {
                                StartX = s.ShipX + perpX * side * 0.45f,
                                StartY = s.ShipY + (k == 2 ? 0.35f : 0f),
                                StartZ = s.ShipZ + perpZ * side * 0.45f,
                                CtrlX = midX + perpX * side * spread,
                                CtrlY = midY + arcY,
                                CtrlZ = midZ + perpZ * side * spread,
                                EndX = rat.X, EndY = rat.Y, EndZ = rat.Z,
                                TargetEntityId = rat.Id,
                                Age = 0f,
                                FlightDuration = 0.54f + k * 0.09f,
                                R = 1.0f, G = 0.56f, B = 0.16f
                            });
                        }
                    }
                    else
                    {
                        // Distinct turret VFX per weapon class (Pulse Laser, Railgun, Tachyon, Capital Lance)
                        var (r, g, b, w, ttl) = def.Id switch
                        {
                            "rail_mk2" => (0.45f, 0.88f, 1.0f, 0.13f, 0.22f),
                            "tachyon_mk3" => (0.86f, 0.36f, 1.0f, 0.34f, 0.56f),
                            "capital_siege_mk1" => (1.0f, 0.40f, 0.08f, 0.62f, 0.72f),
                            _ => (1.0f, 0.28f, 0.18f, 0.20f, 0.28f) // Pulse laser default
                        };
                        UpsertBeam(s, $"wpn_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z, r, g, b, w, false, ttl);
                        if (def.Id == "rail_mk2" && hitMult > 0f)
                        {
                            s.Explosions.Add(new ExplosionVfx { X = rat.X, Y = rat.Y, Z = rat.Z, Radius = 0.55f, R = 0.55f, G = 0.92f, B = 1.0f, Age = 0f, MaxAge = 0.20f });
                        }
                        else if (def.Id == "capital_siege_mk1")
                        {
                            AddCameraShake(s, 0.12f);
                        }
                    }
                    if (hitMult <= 0f)
                    {
                        AddFloatingText(s, rat.X, rat.Y + rat.Radius * 0.7f, rat.Z, "MISS", 0.65f, 0.68f, 0.74f, maxAge: 0.75f);
                    }
                    else
                    {
                        ApplyDamageToRat(s, rat, baseDmg * hitMult, def.DamageType, def.ArmorPenetration, hitLabel);
                    }
                    break;
                }

                case ModuleCategory.TargetPainter:
                case ModuleCategory.SensorDisruptor:
                case ModuleCategory.EcmJammer:
                {
                    if (s.PlayerEcmJammedTimer > 0f) break;
                    var rat = ResolveHostileTarget(s, m);
                    if (rat == null || rat.Type != EntityType.PirateRat) break;
                    float dist = Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z) - rat.Radius);
                    if (dist > def.RangeKm + 4f) break;

                    if (def.Category == ModuleCategory.TargetPainter)
                    {
                        rat.TargetPaintedTimer = def.CycleSeconds + 2.0f;
                        rat.TargetPaintStrength = Math.Max(rat.TargetPaintStrength, def.PowerValue);
                        UpsertBeam(s, $"ewar_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z,
                            1.0f, 0.25f, 0.82f, 0.18f, true, 0.65f);
                        AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, $"PAINTED +{(int)(def.PowerValue * 100)}%", 1.0f, 0.35f, 0.85f, maxAge: 1.05f);
                    }
                    else if (def.Category == ModuleCategory.SensorDisruptor)
                    {
                        rat.SensorDisruptedTimer = def.CycleSeconds + 2.0f;
                        rat.SensorDisruptStrength = Math.Max(rat.SensorDisruptStrength, def.PowerValue);
                        UpsertBeam(s, $"ewar_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z,
                            0.55f, 0.35f, 1.0f, 0.18f, true, 0.65f);
                        AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, "DISRUPTED", 0.62f, 0.48f, 1.0f, maxAge: 1.05f);
                    }
                    else if (def.Category == ModuleCategory.EcmJammer)
                    {
                        UpsertBeam(s, $"ewar_{m.SlotIndex}", s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z,
                            0.20f, 0.92f, 0.98f, 0.22f, true, 0.55f);
                        float resistChance = rat.IsDreadnought ? 0.75f : (rat.Role == EnemyRole.Commander ? 0.40f : 0.10f);
                        if (rat.EcmImmunityTimer > 0f || _rng.NextDouble() < resistChance)
                        {
                            AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, "ECM RESIST", 0.65f, 0.72f, 0.80f, maxAge: 0.95f);
                        }
                        else
                        {
                            rat.EcmJammedTimer = def.PowerValue;
                            rat.EcmImmunityTimer = def.PowerValue + 5.5f;
                            AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, "JAMMED!", 0.22f, 0.95f, 1.0f, isCrit: true, maxAge: 1.15f);
                            AppendLog($"ECM Jammer locked out {rat.Name} sensors for {def.PowerValue:F1}s!", 0xFF38BDF8);
                        }
                    }
                    break;
                }

                case ModuleCategory.ShieldSiphon:
                {
                    if (s.PlayerEcmJammedTimer > 0f) break;
                    var rat = ResolveHostileTarget(s, m);
                    if (rat == null || rat.Type != EntityType.PirateRat) break;
                    float dist = Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z) - rat.Radius);
                    if (dist > def.RangeKm + 4f) break;
                    if (rat.Shield > 0.5f)
                    {
                        float drainRate = Math.Max(def.PowerValue, rat.MaxShield * 0.22f);
                        float drained = Math.Min(rat.Shield, drainRate * Math.Max(0.5f, def.CycleSeconds));
                        rat.Shield = Math.Max(0f, rat.Shield - drained);
                        s.Shield = Math.Min(s.MaxShield, s.Shield + drained);
                        UpsertBeam(s, $"siphon_{m.SlotIndex}", rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ,
                            0.22f, 0.88f, 1.0f, 0.26f, false, def.CycleSeconds + 0.35f, isElectric: true);
                        AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, $"-{drained:F0} SHD", 0.25f, 0.88f, 1.0f, maxAge: 0.95f);
                        AddFloatingText(s, s.ShipX, s.ShipY + 1.4f, s.ShipZ, $"+{drained:F0} SHD", 0.35f, 0.96f, 1.0f, maxAge: 0.95f);
                    }
                    else
                    {
                        AddFloatingText(s, rat.X, rat.Y + rat.Radius + 0.8f, rat.Z, "SHIELDS DEPLETED", 0.65f, 0.75f, 0.85f, maxAge: 0.85f);
                    }
                    break;
                }

                case ModuleCategory.EccmArray:
                {
                    bool purged = s.PlayerTargetPaintedTimer > 0f || s.PlayerSensorDisruptedTimer > 0f || s.PlayerEcmJammedTimer > 0f;
                    s.PlayerTargetPaintedTimer = 0f;
                    s.PlayerSensorDisruptedTimer = 0f;
                    s.PlayerEcmJammedTimer = 0f;
                    s.PlayerEccmActiveTimer = def.CycleSeconds + 1.5f;
                    if (purged)
                    {
                        AddFloatingText(s, s.ShipX, s.ShipY + 1.8f, s.ShipZ, "ECCM PURGE", 0.25f, 0.95f, 0.75f, maxAge: 1.1f);
                        AppendLog("ECCM Countermeasures purged hostile EWAR locks!", 0xFF22C55E);
                    }
                    break;
                }

                case ModuleCategory.AutoLoot:
                {
                    var wrecks = s.Entities.Where(e => e.Type == EntityType.Wreck).ToList();
                    if (wrecks.Count > 0)
                    {
                        long totalCr = 0L;
                        int count = 0;
                        int totalOres = 0;
                        foreach (var w in wrecks)
                        {
                            count++;
                            totalCr += w.LootCredits;
                            foreach (var (item, qty) in w.LootItems)
                            {
                                s.LootHold[item] = s.LootHold.GetValueOrDefault(item, 0) + qty;
                            }
                            foreach (var (ore, qty) in w.LootOres)
                            {
                                s.OreHold[ore] = s.OreHold.GetValueOrDefault(ore, 0) + qty;
                                totalOres += qty;
                            }
                            UpsertBeam(s, $"trac_{w.Id}", s.ShipX, s.ShipY, s.ShipZ, w.X, w.Y, w.Z,
                                0.22f, 0.85f, 1.0f, 0.35f, true, 0.45f);
                            s.Entities.Remove(w);
                            s.LockedEntityIds.Remove(w.Id);
                            if (s.SelectedEntityId == w.Id) s.SelectedEntityId = null;
                            TryRollRareJackpot(s, isStash: false);
                        }
                        s.Credits += totalCr;
                        s.Wealth.LifetimeRattingCr += totalCr;
                        s.Wealth.SessionEarnedCr += totalCr;
                        string oreSuffix = totalOres > 0 ? $", +{totalOres:N0} mined ore" : "";
                        AppendLog($"Area Tractor Beam: Auto-looted {count} wreck(s) (+{totalCr:N0} Cr{oreSuffix}).", 0xFF38BDF8);
                        _dirty = true;
                    }
                    break;
                }

                case ModuleCategory.ShieldBooster:
                    if (s.Shield < s.MaxShield)
                        s.Shield = Math.Min(s.MaxShield, s.Shield + def.PowerValue * shieldSkill);
                    break;

                case ModuleCategory.ArmorRepairer:
                    if (s.Armor < s.MaxArmor)
                        s.Armor = Math.Min(s.MaxArmor, s.Armor + def.PowerValue * armorSkill);
                    break;

                case ModuleCategory.CapBattery:
                    s.Capacitor = Math.Min(s.MaxCapacitor, s.Capacitor + def.PowerValue);
                    break;
            }
        }
    }

    private void TickDrones(GameState s, float dt)
    {
        if (!s.DronesDeployed || s.ActiveShip.DroneBandwidth <= 0 || s.GateCloakRemainingSec > 0f) return;
        if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping) return;
        _droneFireTimer += dt;
        if (_droneFireTimer < 2.0f) return;
        _droneFireTimer = 0f;

        float droneSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.DroneOps, 1) - 1) * 0.10f;
        int count = s.ActiveShip.DroneBandwidth;

        // Priority 1: Defend against selected hostile or Warp Bubble (or nearest hostile within 55 km)
        var selRat = s.SelectedEntityId != null
            ? s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId && IsHostileTarget(e))
            : null;
        var rat = (selRat != null && Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, selRat.X, selRat.Y, selRat.Z) - selRat.Radius) <= 55f)
            ? selRat
            : s.Entities
                .Where(e => IsHostileTarget(e))
                .OrderBy(e => Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) - e.Radius))
                .FirstOrDefault();

        if (rat != null && Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z) - rat.Radius) <= 55f)
        {
            float dmg = 28f * count * droneSkill;
            for (int di = 0; di < count; di++)
            {
                UpsertBeam(s, $"drone_atk_{di}", s.ShipX, s.ShipY, s.ShipZ, rat.X, rat.Y, rat.Z,
                    0.35f, 0.85f, 1.0f, 0.11f, false, 0.40f);
            }
            ApplyDamageToRat(s, rat, dmg);
            return;
        }

        // Priority 2: Assist mining selected asteroid, locked asteroid, or nearest asteroid in range
        var rock = (s.SelectedEntityId != null
            ? s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId && e.Type == EntityType.Asteroid)
            : null)
            ?? s.Entities.FirstOrDefault(e => e.Type == EntityType.Asteroid && s.LockedEntityIds.Contains(e.Id))
            ?? s.Entities
                .Where(e => e.Type == EntityType.Asteroid && Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= 34f)
                .OrderBy(e => Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z))
                .FirstOrDefault();
        if (rock != null && rock.OreType != null && Dist(s.ShipX, s.ShipY, s.ShipZ, rock.X, rock.Y, rock.Z) <= 34f)
        {
            var oreInfo = ResourceCatalog.Ore(rock.OreType.Value);
            double freeM3 = Math.Max(0.0, s.OreHoldCapacityM3() - s.OreHoldUsedM3());
            double yieldM3 = 5.0 * count * droneSkill;
            if (freeM3 >= oreInfo.VolumeM3)
            {
                int units = (int)Math.Min(rock.RemainingUnits, Math.Max(1, Math.Min(yieldM3, freeM3) / oreInfo.VolumeM3));
                rock.RemainingUnits -= units;
                s.OreHold[oreInfo.Type] = s.OreHold.GetValueOrDefault(oreInfo.Type, 0) + units;
                s.Wealth.TotalOreMinedM3 += units * oreInfo.VolumeM3;
                for (int di = 0; di < count; di++)
                {
                    UpsertBeam(s, $"drone_mine_{di}", s.ShipX, s.ShipY, s.ShipZ, rock.X, rock.Y, rock.Z,
                        0.22f, 0.95f, 0.65f, 0.10f, true, 0.55f);
                }
                _dirty = true;
                if (rock.RemainingUnits <= 0)
                {
                    s.Explosions.Add(new ExplosionVfx
                    {
                        X = rock.X, Y = rock.Y, Z = rock.Z,
                        Radius = Math.Max(3.2f, rock.Radius * 2.2f),
                        R = oreInfo.R, G = oreInfo.G, B = oreInfo.B,
                        MaxAge = 1.4f
                    });
                    s.Entities.Remove(rock);
                    s.LockedEntityIds.Remove(rock.Id);
                    if (s.SelectedEntityId == rock.Id) s.SelectedEntityId = s.LockedEntityIds.FirstOrDefault();
                    AppendLog($"Asteroid depleted: {oreInfo.DisplayName} rock shattered!", 0xFFFAAD3F);
                }
            }
        }
    }

    private void TickNpcCombat(GameState s, float dt)
    {
        if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping) return;

        bool canFireAtPlayer = s.GateCloakRemainingSec <= 0f && !s.IsInCitadelTether &&
                               s.FlightMode != FlightMode.Warping && s.FlightMode != FlightMode.Jumping;

        var allRats = s.Entities.Where(e => e.Type == EntityType.PirateRat).ToList();
        bool hasCommander = allRats.Any(e => e.Role == EnemyRole.Commander && e.EcmJammedTimer <= 0f);

        foreach (var rat in allRats)
        {
            // Smooth warp-in deceleration for any warping-in enemy or police ship
            if (rat.AiState == 4)
            {
                rat.AiTimer += dt;
                float u = Math.Clamp(rat.AiTimer / Math.Max(0.2f, rat.WarpDuration), 0f, 1f);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                rat.X = rat.WarpStartX + (rat.TrafficGoalX - rat.WarpStartX) * ease;
                rat.Y = rat.WarpStartY + (rat.TrafficGoalY - rat.WarpStartY) * ease;
                rat.Z = rat.WarpStartZ + (rat.TrafficGoalZ - rat.WarpStartZ) * ease;
                rat.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    rat.X = rat.TrafficGoalX;
                    rat.Y = rat.TrafficGoalY;
                    rat.Z = rat.TrafficGoalZ;
                    rat.AiState = 0;
                    rat.AiTimer = 0f;
                    rat.WarpVisualProgress = 0f;
                }
                continue;
            }

            // AEGIS Police behavior: actively hunt any non-police pirates on grid first;
            // against player: passive at +1..+5, warn at 0, escalate & engage at -1..-5 (at -5 kill-on-sight everywhere unless tethered)
            if (rat.IsPolice)
            {
                int regStanding = s.GetRegionStanding();
                if (s.CurrentSystem.Security <= 0.0 && regStanding > -5) continue;

                if (regStanding >= 0)
                {
                    var pirateTarget = allRats
                        .Where(p => !p.IsPolice && p.Hull > 0f && p.AiState != 4)
                        .OrderBy(p => Dist(rat.X, rat.Y, rat.Z, p.X, p.Y, p.Z))
                        .FirstOrDefault();
                    if (pirateTarget != null)
                    {
                        float pdx = pirateTarget.X - rat.X;
                        float pdy = pirateTarget.Y - rat.Y;
                        float pdz = pirateTarget.Z - rat.Z;
                        float pdist = MathF.Sqrt(pdx * pdx + pdy * pdy + pdz * pdz);
                        float polOrbitDist = rat.IsDreadnought ? 82f : (pirateTarget.IsDreadnought ? 26f : (rat.PoliceRole == "INTERCEPTOR" ? 13f : rat.PoliceRole == "BATTLECRUISER" ? 22f : 16f));
                        float polFireRange = rat.IsDreadnought ? 95f : 42f;
                        if (!rat.IsDreadnought)
                        {
                            float pspd = (Math.Max(180f, rat.SpeedMs) / 50f) * dt;
                            float pDirX = pdx / pdist, pDirY = pdy / pdist, pDirZ = pdz / pdist;
                            float pOrbitSign = (rat.Id.GetHashCode() & 1) == 0 ? 1f : -1f;
                            float pTanX = -pDirZ * pOrbitSign;
                            float pTanZ = pDirX * pOrbitSign;
                            float pRadial = pdist > polOrbitDist + 3f ? 0.85f : (pdist < polOrbitDist - 2.5f ? -0.45f : 0.0f);
                            float pTanWeight = pdist <= polOrbitDist + 10f ? 0.90f : 0.25f;
                            float pVx = (pDirX * pRadial + pTanX * pTanWeight);
                            float pVz = (pDirZ * pRadial + pTanZ * pTanWeight);
                            float pVLen = MathF.Sqrt(pVx * pVx + pVz * pVz);
                            if (pVLen > 0.01f) { pVx /= pVLen; pVz /= pVLen; }
                            rat.X += pVx * pspd;
                            rat.Y += pDirY * pspd * 0.35f;
                            rat.Z += pVz * pspd;
                            float pDesiredYaw = MathF.Atan2(pVx, pVz);
                            float pYawDiff = pDesiredYaw - rat.HeadingYaw;
                            while (pYawDiff > MathF.PI) pYawDiff -= MathF.Tau;
                            while (pYawDiff < -MathF.PI) pYawDiff += MathF.Tau;
                            rat.HeadingYaw += pYawDiff * Math.Min(1f, dt * 3.5f);
                        }
                        rat.AiFireCooldown -= dt;
                        if (rat.AiFireCooldown <= 0f && pdist <= polFireRange)
                        {
                            rat.AiFireCooldown = rat.IsDreadnought ? 1.15f : 0.9f;
                            float siegeMult = rat.IsDreadnought ? 1.60f : 1.40f;
                            UpsertBeam(s, $"pol_{rat.Id}", rat.X, rat.Y, rat.Z, pirateTarget.X, pirateTarget.Y, pirateTarget.Z,
                                0.22f, 0.72f, 1.0f, rat.IsDreadnought ? 0.55f : 0.24f, false, 0.42f);
                            ApplyDamageToRat(s, pirateTarget, Math.Max(85f, rat.Dps * siegeMult), DamageType.EM, 0.35f, "ALLY");
                        }
                        continue;
                    }
                }

                if (regStanding >= 1) continue;
                if (regStanding == 0)
                {
                    if (_warnedPoliceRegion != s.CurrentSystem.Region)
                    {
                        _warnedPoliceRegion = s.CurrentSystem.Region;
                        AppendLog($"[LOCAL] AEGIS Police: WARNING! Your standing in {s.CurrentSystem.Region} is 0. Any further infraction will be met with lethal force!", 0xFFFAAD3F);
                    }
                    continue;
                }
                if (s.IsInCitadelTether) continue;
                if (_escalatedPoliceSiteId != s.CurrentSiteId)
                {
                    _escalatedPoliceSiteId = s.CurrentSiteId;
                    SpawnPoliceResponse(s);
                }

                // Anti-kite & anti-lure: prevent player from luring police far away or staying out of firing range
                float pDistToPlayer = Dist(rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ);
                float pDistFromCenter = MathF.Sqrt(rat.X * rat.X + rat.Z * rat.Z);
                if (pDistFromCenter > 75f)
                {
                    // Leash back toward nearest friendly NPC miner or site center if lured far out
                    var guardTarget = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcMiner);
                    float gx = guardTarget != null ? guardTarget.X + 8f : 10f;
                    float gy = guardTarget != null ? guardTarget.Y : 0f;
                    float gz = guardTarget != null ? guardTarget.Z - 8f : -10f;
                    ConfigureWarpIn(s, rat, gx, gy, gz, 0.9f);
                    continue;
                }
                else if (pDistToPlayer > 38f && s.GateCloakRemainingSec <= 0f)
                {
                    // Micro-warp onto criminal player so they cannot kite police out of firing range
                    float angle = MathF.Atan2(rat.Z - s.ShipZ, rat.X - s.ShipX);
                    float wx = s.ShipX + MathF.Cos(angle) * 11f;
                    float wz = s.ShipZ + MathF.Sin(angle) * 11f;
                    ConfigureWarpIn(s, rat, wx, s.ShipY, wz, 0.85f);
                    continue;
                }
            }

            // In an active Station Undock Fleet War, Cartel gankers fight AEGIS Police exclusively via TickStationWar
            if (_stationWarActive && rat.IsGanker) continue;

            // Tick enemy EWAR timers
            if (rat.TargetPaintedTimer > 0f) rat.TargetPaintedTimer = Math.Max(0f, rat.TargetPaintedTimer - dt);
            if (rat.SensorDisruptedTimer > 0f) rat.SensorDisruptedTimer = Math.Max(0f, rat.SensorDisruptedTimer - dt);
            if (rat.EcmJammedTimer > 0f) rat.EcmJammedTimer = Math.Max(0f, rat.EcmJammedTimer - dt);
            if (rat.EcmImmunityTimer > 0f) rat.EcmImmunityTimer = Math.Max(0f, rat.EcmImmunityTimer - dt);

            // ECM Full 5-Second Stun: completely disables enemy movement, firing, and warping
            if (rat.EcmJammedTimer > 0f && !rat.IsFinalBossStructure)
            {
                rat.LastVx = 0f; rat.LastVz = 0f;
                continue;
            }
            // Final Boss Structure is completely stationary (anchored in the arena)
            if (rat.IsFinalBossStructure)
            {
                rat.LastVx = 0f; rat.LastVz = 0f;
            }

            // Heavily tanked gankers regenerate shields/armor steadily
            if (rat.IsGanker)
            {
                rat.Shield = Math.Min(rat.MaxShield, rat.Shield + rat.MaxShield * 0.012f * dt);
                rat.Armor = Math.Min(rat.MaxArmor, rat.Armor + rat.MaxArmor * 0.008f * dt);
                // Bubbler refreshes warp bubble if none nearby
                if (rat.GankerRole == "BUBBLER")
                {
                    rat.BubbleCooldown -= dt;
                    if (rat.BubbleCooldown <= 0f)
                    {
                        rat.BubbleCooldown = 18f;
                        var tgtMiner = !string.IsNullOrEmpty(rat.NpcTargetEntityId)
                            ? s.Entities.FirstOrDefault(e => e.Id == rat.NpcTargetEntityId && e.Type == EntityType.NpcMiner && e.AiState != 3 && MathF.Abs(e.X) < 500f)
                            : null;
                        float bx = tgtMiner?.X ?? s.ShipX;
                        float by = tgtMiner?.Y ?? s.ShipY;
                        float bz = tgtMiner?.Z ?? s.ShipZ;
                        bool hasBubble = s.Entities.Any(e => e.Type == EntityType.WarpBubble && Dist(bx, by, bz, e.X, e.Y, e.Z) < 16f);
                        if (!hasBubble && Dist(rat.X, rat.Y, rat.Z, bx, by, bz) <= 32f)
                        {
                            s.Entities.Add(new SpaceEntity
                            {
                                Id = $"gank_bubble_{Guid.NewGuid():N}",
                                Name = "Gank Interdiction Bubble",
                                Type = EntityType.WarpBubble,
                                X = bx, Y = by, Z = bz,
                                Radius = 2.2f,
                                BubbleRadius = 22f,
                                Shield = 12_000f, MaxShield = 12_000f,
                                Armor = 10_000f, MaxArmor = 10_000f,
                                Hull = 10_000f, MaxHull = 10_000f,
                                IsGanker = true
                            });
                        }
                    }
                }
            }

            // If ganker is currently attacking an NPC miner, steer & fire at that miner instead of the player
            if (rat.IsGanker && !string.IsNullOrEmpty(rat.NpcTargetEntityId))
            {
                var targetMiner = s.Entities.FirstOrDefault(e => e.Id == rat.NpcTargetEntityId && e.Type == EntityType.NpcMiner);
                if (targetMiner != null)
                {
                    float mdx = targetMiner.X - rat.X;
                    float mdy = targetMiner.Y - rat.Y;
                    float mdz = targetMiner.Z - rat.Z;
                    float mdist = MathF.Sqrt(mdx * mdx + mdy * mdy + mdz * mdz);
                    float orbitR = 7.5f;
                    if (mdist > 0.1f)
                    {
                        float spd = (rat.SpeedMs / 55f) * dt;
                        float tx = (mdist > orbitR + 2f) ? (mdx / mdist) : (-mdz / mdist);
                        float tz = (mdist > orbitR + 2f) ? (mdz / mdist) : (mdx / mdist);
                        rat.X += tx * spd;
                        rat.Y += Math.Clamp(mdy, -1f, 1f) * spd * 0.4f;
                        rat.Z += tz * spd;
                        rat.HeadingYaw = MathF.Atan2(tx, tz);
                    }
                    rat.AiFireCooldown -= dt;
                    if (rat.AiFireCooldown <= 0f && mdist <= rat.AttackRangeKm + 6f)
                    {
                        rat.AiFireCooldown = 1.6f;
                        UpsertBeam(s, $"gank_m_{rat.Id}", rat.X, rat.Y, rat.Z, targetMiner.X, targetMiner.Y, targetMiner.Z,
                            1.0f, 0.18f, 0.18f, 0.22f, false, 0.40f);
                        float mDmg = rat.Dps * 0.55f;
                        if (targetMiner.Shield > 0f) { float a = Math.Min(targetMiner.Shield, mDmg); targetMiner.Shield -= a; mDmg -= a; }
                        if (mDmg > 0f && targetMiner.Armor > 0f) { float a = Math.Min(targetMiner.Armor, mDmg); targetMiner.Armor -= a; mDmg -= a; }
                        if (mDmg > 0f) targetMiner.Hull = Math.Max(0f, targetMiner.Hull - mDmg);
                        targetMiner.HitFlash = 0.8f;
                        if (targetMiner.Hull <= 0f)
                        {
                            s.Explosions.Add(new ExplosionVfx { X = targetMiner.X, Y = targetMiner.Y, Z = targetMiner.Z, Radius = 4.5f, R = 1f, G = 0.45f, B = 0.15f, MaxAge = 1.4f });
                            s.Entities.Remove(targetMiner);
                            AppendLog($"[LOCAL] Vex \"Reaper\" Kane: Hahaha, {targetMiner.Name} popped! Easy fucking scraps!", 0xFFEF4444);
                            var nextMiner = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcMiner);
                            if (nextMiner != null)
                            {
                                foreach (var g in allRats.Where(x => x.IsGanker && x.NpcTargetEntityId == targetMiner.Id))
                                    g.NpcTargetEntityId = nextMiner.Id;
                                AppendLog($"[LOCAL] {nextMiner.Name}: OH SHIT! They're coming for me next! Someone help!", 0xFFFAAD3F);
                            }
                            else
                            {
                                _minerUnderAttackRewardPending = false;
                                foreach (var g in allRats.Where(x => x.IsGanker && x.NpcTargetEntityId == targetMiner.Id))
                                    g.NpcTargetEntityId = "DESPAWN";
                            }
                        }
                    }
                    continue;
                }
                else if (rat.NpcTargetEntityId == "DESPAWN")
                {
                    // Ambient gankers warp off after finishing a miner if player didn't engage
                    rat.AiTimer += dt;
                    if (rat.AiTimer > 18f)
                        s.Entities.Remove(rat);
                    continue;
                }
            }

            float dx = s.ShipX - rat.X;
            float dy = s.ShipY - rat.Y;
            float dz = s.ShipZ - rat.Z;
            float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float invDist = 1f / Math.Max(0.01f, dist);
            float dirX = dx * invDist;
            float dirY = dy * invDist;
            float dirZ = dz * invDist;

            // Role-specific optimal engagement range & speed profile
            float optRange = rat.Role switch
            {
                EnemyRole.Interceptor => Math.Clamp(rat.AttackRangeKm * 0.42f, 6.5f, 10.5f),
                EnemyRole.Skirmisher => Math.Clamp(rat.AttackRangeKm * 0.65f, 12f, 19f),
                EnemyRole.Sniper => Math.Clamp(rat.AttackRangeKm * 0.86f, 22f, 34f),
                EnemyRole.Ewar => Math.Clamp(rat.AttackRangeKm * 0.80f, 18f, 27f),
                EnemyRole.Logistics => Math.Clamp(rat.AttackRangeKm * 0.78f, 17f, 25f),
                EnemyRole.Commander => Math.Clamp(rat.AttackRangeKm * 0.65f, 14f, 22f),
                _ => Math.Max(7f, rat.AttackRangeKm * 0.62f)
            };
            float roleSpdFactor = rat.Role switch
            {
                EnemyRole.Interceptor => 1.24f,
                EnemyRole.Skirmisher => 1.08f,
                EnemyRole.Sniper => 0.92f,
                EnemyRole.Logistics => 0.95f,
                _ => 1.0f
            };
            float baseSpd = rat.SpeedMs * 0.0068f * roleSpdFactor;

            float maxTotalHp = Math.Max(1f, rat.MaxShield + rat.MaxArmor + rat.MaxHull);
            float curHpRatio = (rat.Shield + rat.Armor + rat.Hull) / maxTotalHp;
            rat.AiLastHpRatio = curHpRatio;

            rat.AiTimer -= dt;
            if (rat.AiTimer <= 0f)
            {
                rat.AiState = dist > optRange + 5.0f ? 0 : (rat.Role is EnemyRole.Sniper or EnemyRole.Ewar or EnemyRole.Logistics && dist < optRange - 4.0f ? 4 : 1);
                if (rat.Role == EnemyRole.Skirmisher && _rng.NextDouble() < 0.45)
                    rat.AiStrafeDir = -rat.AiStrafeDir;
                if (rat.Role == EnemyRole.Interceptor && dist <= optRange + 4f && _rng.NextDouble() < 0.35)
                {
                    rat.AiState = 2; // Aggressive attack run burst
                    rat.AiBurstRemaining = 2;
                }
                rat.AiTimer = (rat.Role == EnemyRole.Interceptor ? 3.0f : 4.5f) + (float)_rng.NextDouble() * 3.0f;
                rat.AiVertOffset = ((float)_rng.NextDouble() - 0.5f) * (rat.Role == EnemyRole.Interceptor ? 5.0f : 3.2f);
            }

            float tanX = -dirZ * rat.AiStrafeDir;
            float tanZ = dirX * rat.AiStrafeDir;

            float vx = 0f, vy = 0f, vz = 0f;
            float targetBank = 0f;

            if (rat.IsDreadnought && !rat.IsPolice)
            {
                vx = 0f; vy = 0f; vz = 0f; targetBank = 0f;
                float desiredYaw = MathF.Atan2(dirX, dirZ);
                rat.HeadingYaw = NormalizeAngle(rat.HeadingYaw + NormalizeAngle(desiredYaw - rat.HeadingYaw) * Math.Clamp(dt * 0.45f, 0f, 1f));
                if (rat.Shield > 0f && rat.Shield < rat.MaxShield)
                    rat.Shield = Math.Min(rat.MaxShield, rat.Shield + rat.MaxShield * 0.012f * dt);
            }
            else if (rat.AiState == 4)
            {
                // Kite away to maintain sniper/EWAR/logistics standoff distance
                vx = (-dirX * 0.75f + tanX * 0.50f) * baseSpd;
                vy = Math.Clamp(((s.ShipY + rat.AiVertOffset) - rat.Y) * 0.14f, -0.35f, 0.35f) * baseSpd;
                vz = (-dirZ * 0.75f + tanZ * 0.50f) * baseSpd;
                targetBank = rat.AiStrafeDir * 0.16f;
            }
            else if (rat.AiState == 0)
            {
                vx = (dirX * 0.72f + tanX * 0.45f) * baseSpd;
                vy = (dirY * 0.25f) * baseSpd;
                vz = (dirZ * 0.72f + tanZ * 0.45f) * baseSpd;
                targetBank = rat.AiStrafeDir * 0.14f;
            }
            else
            {
                float radial = dist > optRange + 3.0f ? 0.30f : (dist < optRange - 2.5f ? -0.45f : 0.0f);
                float vertTarget = (s.ShipY + rat.AiVertOffset) - rat.Y;
                vx = (tanX * 0.85f + dirX * radial) * baseSpd;
                vy = Math.Clamp(vertTarget * 0.16f, -0.38f, 0.38f) * baseSpd;
                vz = (tanZ * 0.85f + dirZ * radial) * baseSpd;
                targetBank = rat.AiStrafeDir * (rat.Role == EnemyRole.Interceptor ? 0.28f : 0.18f);
            }

            rat.X += vx * dt;
            rat.Y += vy * dt;
            rat.Z += vz * dt;
            rat.LastVx = vx;
            rat.LastVz = vz;

            float horizSpdSq = vx * vx + vz * vz;
            if (horizSpdSq > 0.0001f)
            {
                float desiredYaw = MathF.Atan2(vx, vz);
                float diff = desiredYaw - rat.HeadingYaw;
                while (diff > MathF.PI) diff -= MathF.PI * 2f;
                while (diff < -MathF.PI) diff += MathF.PI * 2f;
                rat.HeadingYaw += diff * Math.Min(1f, dt * 4.5f);
            }
            rat.BankRoll += (targetBank - rat.BankRoll) * Math.Min(1f, dt * 4.0f);

            // If ECM-jammed, enemy cannot fire, use EWAR, or project logistics repairs!
            if (rat.EcmJammedTimer > 0f) continue;

            // Enemy Logistics & Repair Ship behavior
            if (rat.Role == EnemyRole.Logistics)
            {
                rat.RepairCooldown -= dt;
                if (rat.RepairCooldown <= 0f)
                {
                    rat.RepairCooldown = 2.2f;
                    var ally = allRats
                        .Where(a => a.Id != rat.Id && a.Hull > 0f &&
                                    ((a.Shield < a.MaxShield * 0.96f) || (a.Armor < a.MaxArmor * 0.96f)) &&
                                    Dist(rat.X, rat.Y, rat.Z, a.X, a.Y, a.Z) <= 38f)
                        .OrderByDescending(a => a.Role == EnemyRole.Commander ? 1 : 0)
                        .ThenBy(a => (a.Shield + a.Armor) / Math.Max(1f, a.MaxShield + a.MaxArmor))
                        .FirstOrDefault();
                    if (ally != null)
                    {
                        float repAmt = 65f + rat.Dps * 2.4f;
                        float shieldNeed = Math.Max(0f, ally.MaxShield - ally.Shield);
                        float sRep = Math.Min(shieldNeed, repAmt * 0.6f);
                        ally.Shield += sRep;
                        float rem = repAmt - sRep;
                        float aRep = Math.Min(Math.Max(0f, ally.MaxArmor - ally.Armor), rem);
                        ally.Armor += aRep;
                        int totalRep = Math.Max(1, (int)Math.Round(sRep + aRep));
                        UpsertBeam(s, $"logi_{rat.Id}", rat.X, rat.Y, rat.Z, ally.X, ally.Y, ally.Z,
                            0.16f, 0.96f, 0.56f, 0.20f, true, 0.75f);
                        AddFloatingText(s, ally.X, ally.Y + ally.Radius + 0.6f, ally.Z, $"+{totalRep} REP", 0.20f, 0.95f, 0.55f, maxAge: 0.95f);
                    }
                }
            }

            // Enemy EWAR Specialist behavior (Target Painting, Sensor Disruption, ECM)
            if (rat.Role == EnemyRole.Ewar && canFireAtPlayer)
            {
                rat.EwarCooldown -= dt;
                if (rat.EwarCooldown <= 0f && dist <= 34f)
                {
                    rat.EwarCooldown = 5.5f + (float)_rng.NextDouble() * 2.0f;
                    float eccmResist = s.PlayerEccmActiveTimer > 0f ? 0.65f : 0f;
                    if (_rng.NextDouble() < eccmResist)
                    {
                        AddFloatingText(s, s.ShipX, s.ShipY + 1.8f, s.ShipZ, "ECCM RESIST", 0.25f, 0.95f, 0.75f, maxAge: 0.95f);
                    }
                    else
                    {
                        double roll = _rng.NextDouble();
                        if (roll < 0.40)
                        {
                            s.PlayerTargetPaintedTimer = 7.0f;
                            s.PlayerTargetPaintStrength = 0.35f;
                            UpsertBeam(s, $"rewar_{rat.Id}", rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ,
                                1.0f, 0.25f, 0.82f, 0.16f, true, 0.65f);
                            AddFloatingText(s, s.ShipX, s.ShipY + 1.8f, s.ShipZ, "TARGET PAINTED!", 1.0f, 0.35f, 0.85f, isPlayerHit: true, maxAge: 1.05f);
                        }
                        else if (roll < 0.80 || s.PlayerEcmImmunityTimer > 0f)
                        {
                            s.PlayerSensorDisruptedTimer = 7.0f;
                            s.PlayerSensorDisruptStrength = 0.28f;
                            UpsertBeam(s, $"rewar_{rat.Id}", rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ,
                                0.55f, 0.35f, 1.0f, 0.16f, true, 0.65f);
                            AddFloatingText(s, s.ShipX, s.ShipY + 1.8f, s.ShipZ, "SENSORS DISRUPTED!", 0.62f, 0.48f, 1.0f, isPlayerHit: true, maxAge: 1.05f);
                        }
                        else
                        {
                            s.PlayerEcmJammedTimer = 3.0f;
                            s.PlayerEcmImmunityTimer = 11.0f;
                            UpsertBeam(s, $"rewar_{rat.Id}", rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ,
                                0.20f, 0.92f, 0.98f, 0.20f, true, 0.55f);
                            AddFloatingText(s, s.ShipX, s.ShipY + 1.8f, s.ShipZ, "ECM JAMMED!", 0.22f, 0.95f, 1.0f, isCrit: true, isPlayerHit: true, maxAge: 1.15f);
                            AppendLog($"WARNING: {rat.Name} jammed your targeting computers for 3.0s!", 0xFF38BDF8);
                        }
                    }
                }
            }

            // Independent per-rat weapon cadence (calibrated to rat.Dps)
            rat.AiFireCooldown -= dt;
            float ratRangeMult = rat.SensorDisruptedTimer > 0f ? (1f - rat.SensorDisruptStrength) : 1f;
            float ratEffRange = rat.AttackRangeKm * ratRangeMult;
            if (canFireAtPlayer && rat.AiFireCooldown <= 0f && dist <= ratEffRange + 6f)
            {
                float interval;
                if (rat.AiState == 2 && rat.AiBurstRemaining > 0)
                {
                    rat.AiBurstRemaining--;
                    interval = 0.75f;
                }
                else if (rat.Role == EnemyRole.Sniper)
                {
                    interval = 2.4f + (float)_rng.NextDouble() * 0.5f;
                }
                else
                {
                    interval = 1.35f + (float)_rng.NextDouble() * 0.5f;
                }

                rat.AiFireCooldown = interval;
                float dmg = rat.Dps * interval * (hasCommander ? 1.12f : 1.0f);

                // Enemy tracking & accuracy check against player speed/signature
                float playerSig = s.ActiveShip.BaseSignatureRadius * (s.PlayerTargetPaintedTimer > 0f ? (1f + s.PlayerTargetPaintStrength) : 1f);
                float enemyAcc = 1.0f;
                if (rat.SensorDisruptedTimer > 0f) enemyAcc *= (1f - rat.SensorDisruptStrength * 0.85f);
                if (hasCommander) enemyAcc *= 1.12f;
                float speedEvade = Math.Clamp((s.ShipSpeedMs / Math.Max(40f, playerSig * 2.4f)) * (rat.Role == EnemyRole.Sniper ? 0.30f : 0.14f), 0f, 0.25f);
                enemyAcc = Math.Clamp(enemyAcc - speedEvade, 0.55f, 1.15f);

                bool fireMissile = (rat.Radius >= 1.25f || rat.IsDreadnought) && _rng.NextDouble() < 0.42;
                if (fireMissile)
                {
                    float midX = (rat.X + s.ShipX) * 0.5f + ((float)_rng.NextDouble() - 0.5f) * 6f;
                    float midY = (rat.Y + s.ShipY) * 0.5f + 2.0f + (float)_rng.NextDouble() * 2.5f;
                    float midZ = (rat.Z + s.ShipZ) * 0.5f + ((float)_rng.NextDouble() - 0.5f) * 6f;
                    s.Missiles.Add(new MissileVfx
                    {
                        StartX = rat.X, StartY = rat.Y, StartZ = rat.Z,
                        CtrlX = midX, CtrlY = midY, CtrlZ = midZ,
                        EndX = s.ShipX, EndY = s.ShipY, EndZ = s.ShipZ,
                        R = 1.0f, G = 0.42f, B = 0.18f,
                        FlightDuration = 0.65f
                    });
                }
                else
                {
                    var (br, bg, bb) = rat.WeaponDamageType switch
                    {
                        DamageType.EM => (0.35f, 0.78f, 1.0f),
                        DamageType.Kinetic => (0.95f, 0.85f, 0.40f),
                        DamageType.Explosive => (1.0f, 0.48f, 0.16f),
                        _ => (1.0f, 0.24f, 0.20f)
                    };
                    UpsertBeam(s, $"rat_{rat.Id}", rat.X, rat.Y, rat.Z, s.ShipX, s.ShipY, s.ShipZ,
                        br, bg, bb, rat.IsDreadnought ? 0.34f : 0.16f, false, 0.32f);
                }

                if (s.ShipSpeedMs > 15f && _rng.NextDouble() > Math.Min(0.96, enemyAcc + 0.22))
                {
                    AddFloatingText(s, s.ShipX, s.ShipY + 1.4f, s.ShipZ, "EVADED", 0.55f, 0.85f, 0.95f, maxAge: 0.75f);
                }
                else
                {
                    float finalDmg = dmg * Math.Clamp(enemyAcc, 0.55f, 1.12f);
                    if (rat.IsGanker)
                    {
                        // Gankers chew through you slowly so you feel the bubble/scram and have time to call for help
                        float playerTotalEhp = s.MaxShield + s.MaxArmor + s.MaxHull;
                        finalDmg = Math.Min(finalDmg, Math.Max(35f, playerTotalEhp * 0.08f));
                    }
                    ApplyDamageToPlayer(s, finalDmg, rat.WeaponDamageType, rat.ArmorPenetration);
                    if (s.FlightMode == FlightMode.Docked) return;
                }
            }
        }

        // Citadel Defense Sentry Turrets protect players near Citadels
        TickNpcMinersAndAllies(s, dt);

        _sentryFireTimer += dt;
        if (_sentryFireTimer >= 1.2f)
        {
            _sentryFireTimer = 0f;
            var sentries = s.Entities.Where(e => e.Type == EntityType.SentryTurret).ToList();
            if (sentries.Count > 0)
            {
                if (s.GetRegionStanding() <= -5 && canFireAtPlayer)
                {
                    foreach (var turret in sentries)
                    {
                        if (Dist(turret.X, turret.Y, turret.Z, s.ShipX, s.ShipY, s.ShipZ) <= 55f)
                        {
                            UpsertBeam(s, $"sentry_{turret.Id}", turret.X, turret.Y, turret.Z, s.ShipX, s.ShipY, s.ShipZ,
                                1.0f, 0.22f, 0.22f, 0.24f, false, 0.38f);
                            ApplyDamageToPlayer(s, 140f, DamageType.EM, 0.25f);
                        }
                    }
                }
                else
                {
                    var rats = s.Entities.Where(e => e.Type == EntityType.PirateRat && !e.IsPolice).ToList();
                    if (rats.Count > 0)
                    {
                        var targetRat = rats[0];
                        foreach (var turret in sentries)
                        {
                            UpsertBeam(s, $"sentry_{turret.Id}", turret.X, turret.Y, turret.Z, targetRat.X, targetRat.Y, targetRat.Z,
                                0.22f, 0.95f, 0.45f, 0.22f, false, 0.38f);
                            ApplyDamageToRat(s, targetRat, 140f);
                        }
                    }
                }
            }
        }

        // Alien Space (Xenorift) paced wave survival with 15s loot breather between waves
        if (s.InAlienSpace)
        {
            _beltRatRespawnTimer -= dt;
            int aliveAliens = s.Entities.Count(e => e.Type == EntityType.PirateRat && e.IsAlien);
            if (aliveAliens == 0 && _beltRatRespawnTimer > 15f)
            {
                _beltRatRespawnTimer = 15f;
                ShowToast("Wave cleared! 15s to loot before next wave...");
            }
            if (_beltRatRespawnTimer <= 0f && aliveAliens <= 1)
            {
                s.AlienWaveNumber++;
                _beltRatRespawnTimer = 50f;
                SpawnAlienWave(s, s.AlienWaveNumber);
            }
        }
        else if (s.CurrentSiteId.StartsWith("belt_"))
        {
            _beltRatRespawnTimer -= dt;
            if (_beltRatRespawnTimer <= 0f)
            {
                _beltRatRespawnTimer = 150f + (float)_rng.NextDouble() * 120f;
                int existing = s.Entities.Count(e => e.Type == EntityType.PirateRat);
                if (existing < (s.CurrentSystem.Security >= 0.5 ? 1 : 2))
                {
                    int maxRats = s.CurrentSystem.Security >= 0.5 ? 1 : 2;
                    int spawnCount = (maxRats > 1 && _rng.NextDouble() < 0.45) ? 2 : 1;
                    for (int k = 0; k < spawnCount && (existing + k) < maxRats; k++)
                    {
                        float angle = (float)(_rng.NextDouble() * Math.PI * 2.0);
                        float dist = 24f + (float)_rng.NextDouble() * 10f;
                        var rat = CreatePirateRat(s.CurrentSystem, MathF.Cos(angle) * dist, ((float)_rng.NextDouble() - 0.5f) * 4f, MathF.Sin(angle) * dist, 1, false);
                        s.Entities.Add(rat);
                        var caller = s.Entities.FirstOrDefault(e => e.Type is EntityType.NpcMiner or EntityType.NpcAlly)?.Name ?? "Local Patrol";
                        string[] callouts =
                        {
                            $"CONTACT! Hostile {rat.Name} just landed on grid — weapons hot!",
                            $"HEADS UP! {rat.Name} just dropped out of warp right on top of us!",
                            $"RED ON GRID! {rat.Name} just landed in the belt — watch your shields!",
                            $"INCOMING! {rat.Name} warped in on grid! Engage or align out!"
                        };
                        AppendLog($"[LOCAL] {caller}: {callouts[_rng.Next(callouts.Length)]}", 0xFFEF4444);
                    }
                }
            }
        }
    }

    private void AddCameraShake(GameState s, float amount)
    {
        s.CameraShakeIntensity = Math.Min(0.45f, Math.Max(s.CameraShakeIntensity, amount));
    }

    private void AddFloatingText(GameState s, float x, float y, float z, string text, float r, float g, float b, bool isCrit = false, bool isPlayerHit = false, float maxAge = 1.05f)
    {
        if (s.FloatingTexts.Count >= 24)
            s.FloatingTexts.RemoveAt(0);
        float jx = (float)(_rng.NextDouble() - 0.5) * 1.1f;
        float jy = (float)(_rng.NextDouble() * 0.6);
        float jz = (float)(_rng.NextDouble() - 0.5) * 1.1f;
        s.FloatingTexts.Add(new FloatingTextVfx
        {
            X = x + jx, Y = y + jy, Z = z + jz,
            Text = text, R = r, G = g, B = b,
            Age = 0f, MaxAge = maxAge,
            IsCrit = isCrit, IsPlayerHit = isPlayerHit
        });
    }

    private (float hitMult, string? label) ComputePlayerWeaponAccuracy(
        GameState s, ModuleDef def, SpaceEntity rat, float effectiveDist, float effectiveRange)
    {
        float effectiveSig = rat.SignatureRadius * (rat.TargetPaintedTimer > 0f ? (1f + rat.TargetPaintStrength) : 1f);
        float disruptMult = s.PlayerSensorDisruptedTimer > 0f ? (1f - s.PlayerSensorDisruptStrength * 0.75f) : 1f;

        if (def.Category == ModuleCategory.Missile)
        {
            // Missiles always hit within range, but scale with target signature radius (Target Painting helps hugely!)
            float sigScale = Math.Clamp((effectiveSig / 85f) * 1.08f, 0.60f, 1.25f);
            float mult = sigScale * Math.Clamp(disruptMult + 0.15f, 0.70f, 1.0f);
            return (mult, sigScale < 0.78f ? "GRAZE" : null);
        }

        // Turret tracking & range falloff
        float rangeFactor = effectiveDist <= effectiveRange
            ? 1.0f
            : Math.Clamp(1.0f - (effectiveDist - effectiveRange) / 10f, 0.35f, 1.0f);

        float transversal = MathF.Sqrt(rat.LastVx * rat.LastVx + rat.LastVz * rat.LastVz);
        float angular = transversal / Math.Max(4.5f, effectiveDist);
        float trackingCap = Math.Max(0.15f, def.TrackingSpeed * (effectiveSig / 75f) * disruptMult);
        float trackRatio = angular / (trackingCap * 0.38f);
        float hitChance = Math.Clamp(rangeFactor * MathF.Exp(-0.35f * trackRatio * trackRatio), 0.22f, 0.99f);

        double roll = _rng.NextDouble();
        if (roll > hitChance)
            return (0f, "MISS");
        if (roll > hitChance * 0.72f && trackRatio > 0.65f)
            return (0.65f, "GRAZE");
        if (roll < 0.12f * rangeFactor)
            return (1.28f, "PEN");
        return (1.0f, null);
    }

    private void ApplyDamageToPlayer(GameState s, float dmg, DamageType damageType = DamageType.Thermal, float armorPen = 0.15f)
    {
        // Strict Citadel Safe Tether & Docked invulnerability: NO NPC can ever damage or kill a tethered ship
        if (s.IsInCitadelTether || s.FlightMode == FlightMode.Docked)
            return;

        float shieldMult = damageType switch
        {
            DamageType.EM => 1.15f,
            DamageType.Thermal => 1.04f,
            DamageType.Kinetic => 0.92f,
            DamageType.Explosive => 0.88f,
            _ => 1.0f
        };
        float armorMult = damageType switch
        {
            DamageType.EM => 0.88f,
            DamageType.Thermal => 1.04f,
            DamageType.Kinetic => 1.12f,
            DamageType.Explosive => 1.15f,
            _ => 1.0f
        };

        float remaining = dmg;
        float totalApplied = 0f;
        bool hitHullOrArmor = s.Shield <= 0f;

        if (s.Shield > 0f)
        {
            s.ShieldHitFlash = 1.0f;
            float shieldDmg = remaining * shieldMult;
            float absorbed = Math.Min(s.Shield, shieldDmg);
            s.Shield -= absorbed;
            totalApplied += absorbed;
            remaining = Math.Max(0f, (shieldDmg - absorbed) / shieldMult);
        }
        if (remaining > 0f && s.Armor > 0f)
        {
            float armorDmg = remaining * armorMult * (1f + armorPen * 0.25f);
            float absorbed = Math.Min(s.Armor, armorDmg);
            s.Armor -= absorbed;
            totalApplied += absorbed;
            remaining = Math.Max(0f, (armorDmg - absorbed) / armorMult);
        }
        if (remaining > 0f)
        {
            s.Hull = Math.Max(0f, s.Hull - remaining);
            totalApplied += remaining;
            if (s.Hull <= 0f)
                HandlePodEscape(s);
        }

        int shown = Math.Max(1, (int)Math.Round(totalApplied));
        AddCameraShake(s, hitHullOrArmor ? 0.16f : 0.08f);
        AddFloatingText(s, s.ShipX, s.ShipY + 1.4f, s.ShipZ, $"-{shown}",
            hitHullOrArmor ? 0.96f : 0.98f, hitHullOrArmor ? 0.30f : 0.55f, hitHullOrArmor ? 0.30f : 0.25f,
            isPlayerHit: true, maxAge: 0.95f);
    }

    private void ApplyDamageToRat(GameState s, SpaceEntity rat, float dmg, DamageType damageType = DamageType.Thermal, float armorPen = 0.15f, string? hitLabel = null)
    {
        bool isCrit = false;
        if (rat.IsDreadnought && s.ActiveShip.ShipClass != ShipClass.Dreadnought)
        {
            dmg *= 0.06f; // Sub-capital vessels cannot effectively pierce Dreadnought capital plating
            if (_rng.NextDouble() < 0.14)
                AppendLog("WARNING: Sub-capital fire barely scratches Dreadnought armor! Capital Dreadnought required.", 0xFFEF4444);
        }
        else if (rat.IsGanker && hitLabel != "ALLY" && s.ActiveShip.ShipClass is not (ShipClass.Battleship or ShipClass.Dreadnought))
        {
            dmg *= 0.14f; // Heavily tanked gank builds shrug off anything below late-game Battleship/Dreadnought
            if (_rng.NextDouble() < 0.12)
                AppendLog("WARNING: Ganker tank is too heavy! Only late-game Battleships or Dreadnoughts can break them!", 0xFFEF4444);
        }
        else if (_rng.NextDouble() < 0.12)
        {
            isCrit = true;
            dmg *= 1.55f;
        }

        // If player attacks a ganker that was ganking an NPC miner, the whole gank squad switches aggro to the player
        if (rat.IsGanker && hitLabel != "ALLY" && !string.IsNullOrEmpty(rat.NpcTargetEntityId))
        {
            foreach (var g in s.Entities.Where(e => e.Type == EntityType.PirateRat && e.IsGanker))
                g.NpcTargetEntityId = null;
            AppendLog("[LOCAL] Vex \"Reaper\" Kane: Trying to play hero? Fuck you! Boys, bubble and kill this asshole too!", 0xFFEF4444);
        }

        // Crime & Regional Standing check if player attacks a friendly NPC
        if (rat.Type is EntityType.NpcMiner or EntityType.NpcAlly && hitLabel != "ALLY")
        {
            if (_attackedFriendlyIds.Add(rat.Id))
                RecordFriendlyCrime(s, killed: false);
        }

        float remaining = dmg;
        float totalApplied = 0f;
        if (rat.Shield > 0f)
        {
            float sResist = rat.GetShieldResist(damageType);
            float effDmg = remaining * (1f - sResist);
            float a = Math.Min(rat.Shield, effDmg);
            rat.Shield -= a;
            totalApplied += a;
            remaining = Math.Max(0f, (effDmg - a) / Math.Max(0.1f, 1f - sResist));
        }
        if (remaining > 0f && rat.Armor > 0f)
        {
            float aResist = rat.GetArmorResist(damageType) * (1f - Math.Clamp(armorPen, 0f, 0.85f));
            float effDmg = remaining * (1f - aResist);
            float bleed = effDmg * Math.Clamp(armorPen, 0f, 0.65f) * 0.18f;
            float a = Math.Min(rat.Armor, effDmg - bleed);
            rat.Armor -= a;
            totalApplied += a;
            if (bleed > 0f)
            {
                rat.Hull = Math.Max(0f, rat.Hull - bleed);
                totalApplied += bleed;
            }
            remaining = Math.Max(0f, (effDmg - bleed - a) / Math.Max(0.1f, 1f - aResist));
        }
        if (remaining > 0f)
        {
            rat.Hull = Math.Max(0f, rat.Hull - remaining);
            totalApplied += remaining;
        }

        if (hitLabel == "ALLY") rat.NpcDamageDealt += totalApplied;
        else rat.PlayerDamageDealt += totalApplied;

        int shownDmg = Math.Max(1, (int)Math.Round(totalApplied));
        rat.HitFlash = isCrit ? 1.35f : 1.0f;
        string suffix = isCrit ? "!" : (hitLabel != null ? $" {hitLabel}" : "");
        AddFloatingText(s, rat.X, rat.Y + rat.Radius * 0.7f, rat.Z,
            $"-{shownDmg}{suffix}",
            isCrit ? 0.98f : 0.92f, isCrit ? 0.70f : 0.94f, isCrit ? 0.25f : 0.96f,
            isCrit: isCrit, maxAge: isCrit ? 1.15f : 0.92f);

        if (isCrit)
        {
            AddCameraShake(s, 0.07f);
        }

        if (rat.Shield <= 0f && rat.Armor <= 0f && rat.Hull <= 0f)
        {
                if (rat.Type == EntityType.WarpBubble)
                {
                    AddCameraShake(s, 0.22f);
                    s.Explosions.Add(new ExplosionVfx { X = rat.X, Y = rat.Y, Z = rat.Z, Radius = rat.Radius * 1.4f, R = 0.95f, G = 0.24f, B = 0.60f, MaxAge = 1.25f });
                    s.Entities.Remove(rat);
                    s.LockedEntityIds.Remove(rat.Id);
                    if (s.SelectedEntityId == rat.Id) s.SelectedEntityId = null;
                    s.InWarpBubble = s.Entities.Any(e => e.Type == EntityType.WarpBubble &&
                        Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= e.BubbleRadius);
                    long bcr0 = (long)(rat.BountyCr * s.IncomeMultiplier);
                    if (bcr0 > 0)
                    {
                        s.Credits += bcr0;
                        s.Wealth.LifetimeRattingCr += bcr0;
                        s.Wealth.SessionEarnedCr += bcr0;
                        AddFloatingText(s, rat.X, rat.Y + 1.2f, rat.Z, $"+{FormatCr(bcr0)}", 0.14f, 0.85f, 0.45f, maxAge: 1.25f);
                    }
                    AppendLog($"Destroyed {rat.Name}! Interdiction field collapsed (+{FormatCr(bcr0)}).", 0xFF22C55E);
                    ShowToast("Interdiction bubble destroyed!");
                    _dirty = true;
                    return;
                }

                bool isBossKill = rat.IsDreadnought || rat.Radius >= 2.4f || rat.ShipShapeId == 5 ||
                                  rat.Name.Contains("Overlord") || rat.Name.Contains("Dreadnought") ||
                                  rat.Name.Contains("Leviathan") || rat.Name.Contains("Boss");
                AddCameraShake(s, isBossKill ? 0.36f : 0.20f);
                s.Explosions.Add(new ExplosionVfx { X = rat.X, Y = rat.Y, Z = rat.Z, Radius = rat.Radius * 2.6f, R = 1.0f, G = 0.52f, B = 0.14f, MaxAge = 1.35f });
                s.Entities.Remove(rat);
                s.LockedEntityIds.Remove(rat.Id);
                if (s.SelectedEntityId == rat.Id) s.SelectedEntityId = null;
                if (rat.Type is EntityType.NpcMiner or EntityType.NpcAlly && hitLabel != "ALLY")
                {
                    RecordFriendlyCrime(s, killed: true);
                }

                bool playerHasLootRights = rat.PlayerDamageDealt > rat.NpcDamageDealt;
                if (playerHasLootRights)
                {
                    long ratBounty = (long)(rat.BountyCr * s.IncomeMultiplier);
                    s.Credits += ratBounty;
                    s.Wealth.LifetimeRattingCr += ratBounty;
                    s.Wealth.SessionEarnedCr += ratBounty;
                    s.Wealth.TotalRatsDestroyed++;
                    AdvanceContracts(s, ContractType.BountyHunt, 1);
                    if (ratBounty > 0)
                        AddFloatingText(s, rat.X, rat.Y + 1.2f, rat.Z, $"+{FormatCr(ratBounty)}", 0.14f, 0.85f, 0.45f, maxAge: 1.25f);
                    AppendLog($"Destroyed {rat.Name} (+{FormatCr(ratBounty)} bounty)", 0xFF22C55E);

                    // Spawn salvageable wreck (only when player dealt more damage than allied NPCs)
                    bool isBoss = rat.IsDreadnought || rat.Radius >= 2.4f || rat.ShipShapeId == 5 ||
                                  rat.Name.Contains("Overlord") || rat.Name.Contains("Dreadnought") ||
                                  rat.Name.Contains("Leviathan") || rat.Name.Contains("Boss");
                    var loot = new Dictionary<LootItemType, int>();
                    long wreckCredits;
                    if (isBoss)
                    {
                        loot[LootItemType.SalvageAlloy] = 6 + _rng.Next(7);
                        loot[LootItemType.OpticalCircuit] = 4 + _rng.Next(5);
                        loot[LootItemType.FactionDatacore] = rat.IsDreadnought ? 6 + _rng.Next(5) : 3 + _rng.Next(4);
                        loot[LootItemType.CovertChip] = rat.IsDreadnought ? 6 + _rng.Next(5) : 3 + _rng.Next(4);
                        loot[LootItemType.XenoCore] = (rat.IsDreadnought || rat.IsAlien) ? 3 + _rng.Next(3) : 1 + _rng.Next(2);
                        wreckCredits = rat.IsDreadnought ? rat.BountyCr * 2 : rat.BountyCr;
                        AppendLog($"BOSS JACKPOT! {rat.Name} dropped capital salvage & {FormatCr(wreckCredits)}!", 0xFFFFD700);
                    }
                    else
                    {
                        loot[LootItemType.SalvageAlloy] = 1 + _rng.Next(2);
                        if (s.CurrentSystem.Security <= 0.4 && _rng.NextDouble() < 0.45)
                            loot[LootItemType.OpticalCircuit] = 1;
                        if (s.CurrentSystem.Security <= 0.0 && _rng.NextDouble() < 0.30)
                            loot[LootItemType.FactionDatacore] = 1;
                        if (rat.IsAlien)
                            loot[LootItemType.XenoCore] = 1 + (s.AlienWaveNumber >= 3 ? 1 : 0);
                        wreckCredits = rat.BountyCr / 3;
                    }

                    var lootOres = new Dictionary<OreType, int>();
                    if (rat.Type == EntityType.NpcMiner)
                    {
                        var beltOres = s.Entities
                            .Where(e => e.Type == EntityType.Asteroid && e.OreType.HasValue)
                            .Select(e => e.OreType!.Value)
                            .Distinct()
                            .ToList();
                        if (beltOres.Count == 0) beltOres.Add(default(OreType));
                        foreach (var ot in beltOres.Take(3))
                        {
                            int qty = 140 + _rng.Next(180);
                            lootOres[ot] = lootOres.GetValueOrDefault(ot, 0) + qty;
                        }
                    }

                    s.Entities.Add(new SpaceEntity
                    {
                        Id = $"wreck_{Guid.NewGuid():N}"[..14],
                        Name = isBoss ? $"★ {rat.Name} Capital Wreck" : (rat.Type == EntityType.NpcMiner ? $"{rat.Name} Mining Wreck" : $"{rat.Name} Wreck"),
                        Type = EntityType.Wreck,
                        X = rat.X, Y = rat.Y, Z = rat.Z,
                        Radius = isBoss ? 1.8f : 1.2f,
                        LootItems = loot,
                        LootOres = lootOres,
                        LootCredits = wreckCredits
                    });
                }
                else
                {
                    AppendLog($"Allied NPCs claimed kill & salvage rights on {rat.Name} (NPCs dealt more damage).", 0xFFA1A1AA);
                }

                // Multi-wave PvE Anomaly reinforcements: coordinated multi-role NPC fleets!
                if (s.CurrentSiteId.StartsWith("anom_"))
                {
                    int remainingRats = s.Entities.Count(e => e.Type == EntityType.PirateRat);
                    if (remainingRats <= 1 && s.AnomalyWaveNumber < s.AnomalyMaxWaves)
                    {
                        s.AnomalyWaveNumber++;
                        var site = s.WarpSites.FirstOrDefault(w => w.Id == s.CurrentSiteId);
                        int siteTier = site?.DifficultyTier ?? 2;
                        int wTier = s.CurrentSystem.Security >= 0.7 ? 1 : Math.Max(1, Math.Min(5, siteTier + (s.AnomalyWaveNumber - 2)));
                        bool isFinal = s.AnomalyWaveNumber == s.AnomalyMaxWaves;
                        List<EnemyRole> waveRoles;
                        if (s.CurrentSystem.Security >= 0.7)
                        {
                            // Core-Sec (+0.7 to +1.0): Beginner-friendly 2-ship waves for starter combat frigates
                            waveRoles = isFinal
                                ? new List<EnemyRole> { EnemyRole.Commander, EnemyRole.Interceptor }
                                : new List<EnemyRole> { EnemyRole.Skirmisher, EnemyRole.Brawler };
                        }
                        else if (s.CurrentSystem.Security > 0.0)
                        {
                            // Border-Sec (+0.1 to +0.6): Moderate 3-4 ship waves
                            waveRoles = isFinal
                                ? new List<EnemyRole> { EnemyRole.Commander, EnemyRole.Brawler, EnemyRole.Sniper, EnemyRole.Interceptor }
                                : new List<EnemyRole> { EnemyRole.Brawler, EnemyRole.Skirmisher, EnemyRole.Interceptor };
                        }
                        else
                        {
                            // Void-Sec (0.0 and below): Full coordinated fleet waves
                            waveRoles = isFinal
                                ? new List<EnemyRole> { EnemyRole.Commander, EnemyRole.Logistics, EnemyRole.Ewar, EnemyRole.Sniper, EnemyRole.Brawler, EnemyRole.Interceptor }
                                : new List<EnemyRole> { EnemyRole.Brawler, EnemyRole.Skirmisher, EnemyRole.Interceptor, EnemyRole.Ewar, EnemyRole.Logistics };
                            if (isFinal && siteTier >= 3)
                            {
                                waveRoles.Add(EnemyRole.Sniper);
                                waveRoles.Add(EnemyRole.Interceptor);
                            }
                        }
                        for (int wi = 0; wi < waveRoles.Count; wi++)
                        {
                            float a = (wi / (float)waveRoles.Count) * MathF.PI * 2f + (float)_rng.NextDouble() * 0.35f;
                            float spawnDist = waveRoles[wi] is EnemyRole.Sniper or EnemyRole.Ewar or EnemyRole.Logistics ? 27f : 20f;
                            var waveRat = CreatePirateRatWithRole(s.CurrentSystem,
                                MathF.Cos(a) * spawnDist, ((float)_rng.NextDouble() - 0.5f) * 3f, MathF.Sin(a) * spawnDist - 12f,
                                wTier, waveRoles[wi]);
                            if (s.CurrentSystem.Security >= 0.7) { waveRat.Dps *= 0.52f; waveRat.Shield *= 0.65f; waveRat.MaxShield *= 0.65f; waveRat.Armor *= 0.65f; waveRat.MaxArmor *= 0.65f; waveRat.Hull *= 0.65f; waveRat.MaxHull *= 0.65f; }
                            s.Entities.Add(waveRat);
                            SpawnWormholeVfx(s, waveRat.X, waveRat.Y, waveRat.Z, isHostile: true, scale: waveRat.Radius * 3.8f);
                        }
                        string msg = isFinal
                            ? $"FINAL WAVE ({s.AnomalyWaveNumber}/{s.AnomalyMaxWaves}) — COORDINATED FLEET & COMMANDER ON GRID!"
                            : $"WAVE {s.AnomalyWaveNumber}/{s.AnomalyMaxWaves} — EWAR & LOGISTICS WING WARPING IN!";
                        AppendLog(msg, 0xFFFAAD3F);
                        ShowToast(msg);
                    }
                    else if (remainingRats == 0 && s.AnomalyWaveNumber >= s.AnomalyMaxWaves)
                    {
                        var site = s.WarpSites.FirstOrDefault(w => w.Id == s.CurrentSiteId);
                        int siteTier = site?.DifficultyTier ?? 2;
                        var sysOres = s.CurrentSystem.AvailableOres();
                        double avgOreCrPerM3 = sysOres.Count > 0
                            ? sysOres.Average(o => { var oi = ResourceCatalog.Ore(o); return (oi.BasePrice / Math.Max(0.1, oi.VolumeM3)) * s.CurrentSystem.MarketPriceMultiplier; })
                            : 85.0;
                        long oneLoadValueCr = (long)Math.Round(avgOreCrPerM3 * s.ActiveShip.EquivalentMiningHoldM3 * s.IncomeMultiplier);
                        long clearBonus = Math.Max(oneLoadValueCr, (long)(55_000L * siteTier * siteTier * s.IncomeMultiplier));
                        s.Credits += clearBonus;
                        s.Wealth.LifetimeRattingCr += clearBonus;
                        s.Wealth.SessionEarnedCr += clearBonus;
                        AppendLog($"ANOMALY CLEARED! All {s.AnomalyMaxWaves} waves defeated (+{FormatCr(clearBonus)} bonus)!", 0xFF22C55E);
                        ShowToast($"ANOMALY CLEARED! +{FormatCr(clearBonus)}");
                    }
                }

                // Collapse any remaining gatecamp warp bubbles if all hostile pirates were eliminated
                if (!s.Entities.Any(e => e.Type == EntityType.PirateRat))
                {
                    var bubbles = s.Entities.Where(e => e.Type == EntityType.WarpBubble).ToList();
                    if (bubbles.Count > 0)
                    {
                        foreach (var b in bubbles)
                        {
                            s.Explosions.Add(new ExplosionVfx { X = b.X, Y = b.Y, Z = b.Z, Radius = b.Radius * 1.1f, R = 0.95f, G = 0.24f, B = 0.60f, MaxAge = 1.0f });
                            s.Entities.Remove(b);
                            s.LockedEntityIds.Remove(b.Id);
                            if (s.SelectedEntityId == b.Id) s.SelectedEntityId = null;
                        }
                        s.InWarpBubble = false;
                        AppendLog("Hostiles cleared — Warp Disruption Bubble collapsed!", 0xFF22C55E);
                    }
                }
                _dirty = true;
        }
    }

    private void HandlePodEscape(GameState s)
    {
        if (s.GameplayMode == GameplayMode.Easy)
        {
            // Easy Mode AFK Protection: Emergency warp field saves pilot, ship, fittings, and cargo!
            s.CurrentSystemId = s.HomeCitadelSystemId;
            var sovEasy = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
            s.WarpSites = GenerateSitesForSystem(s.CurrentSystem, sovEasy, s.DiscoveredSiteIds);
            var hubStation = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites[0];
            s.CurrentSiteId = hubStation.Id;
            s.CurrentSiteName = hubStation.Name;
            s.Entities = GenerateEntitiesForSite(s.CurrentSystem, hubStation, sovEasy);
            s.Shield = s.MaxShield;
            s.Armor = s.MaxArmor;
            s.Hull = s.MaxHull;
            s.Capacitor = s.MaxCapacitor;
            DockAtStationInternal(s);
            AppendLog($"EASY MODE SAFETY: Emergency Warp tether activated! Ship & cargo safely towed to {s.CurrentSystem.Name} Hub.", 0xFF38BDF8);
            ShowToast("Easy Mode AFK Protection: Ship & Cargo Preserved!");
            return;
        }

        s.Explosions.Add(new ExplosionVfx { X = s.ShipX, Y = s.ShipY, Z = s.ShipZ, Radius = 5f, R = 1f, G = 0.35f, B = 0.15f, MaxAge = 1.6f });
        s.OreHold.Clear();
        s.MoonHold.Clear();
        s.LootHold.Clear();
        s.InAlienSpace = false;
        s.AlienWaveNumber = 0;
        s.ReturnSystemId = null;
        s.ReturnSiteId = null;
        s.ShowAlienWarningModal = false;

        string lostShipId = s.ActiveShipId;
        string lostShipName = s.ActiveShip.Name;
        bool isStarter = lostShipId == "corvette_drifter" || lostShipId == "barge_frostbite";
        bool insured = isStarter || s.InsuredShipIds.Remove(lostShipId);

        if (!insured)
        {
            s.OwnedShipIds.Remove(lostShipId);
            s.ShipFittings.Remove(lostShipId);
            s.OwnedShipIds.Add("corvette_drifter");
            s.ActiveShipId = "corvette_drifter";
            SwitchShipInternal(s, "corvette_drifter");
        }

        s.CurrentSystemId = s.HomeCitadelSystemId;
        var sov = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
        s.WarpSites = GenerateSitesForSystem(s.CurrentSystem, sov, s.DiscoveredSiteIds);
        var station = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites[0];
        s.CurrentSiteId = station.Id;
        s.CurrentSiteName = station.Name;
        s.Entities = GenerateEntitiesForSite(s.CurrentSystem, station, sov);
        DockAtStationInternal(s);

        if (isStarter)
        {
            AppendLog($"SHIP DESTROYED! Cargo lost. Starter Drifter Mk I replaced at {s.CurrentSystem.Name} Home Hub.", 0xFFEF4444);
            ShowToast("Ship destroyed! Cargo lost -> Home Hub.");
        }
        else if (insured)
        {
            AppendLog($"INSURANCE CLAIM PAID: Cargo lost, {lostShipName} hull replaced at {s.CurrentSystem.Name} Home Hub!", 0xFFFAAD3F);
            ShowToast($"Insurance replaced {lostShipName}! Cargo lost.");
        }
        else
        {
            AppendLog($"UNINSURED SHIP LOST! {lostShipName} and cargo destroyed forever. Returned in Drifter Mk I to Home Hub.", 0xFFEF4444);
            ShowToast($"{lostShipName} LOST FOREVER (uninsured)! Returned in Drifter Mk I.");
        }
        _dirty = true;
    }

    private void TickAutopilot(GameState s, bool warpBlocked)
    {
        if (!s.AutopilotActive || s.AutopilotRoute.Count == 0 || warpBlocked) return;
        if (s.FlightMode == FlightMode.Aligning || s.FlightMode == FlightMode.Warping || s.FlightMode == FlightMode.Jumping) return;

        var nextSysId = s.AutopilotRoute[0];
        var gateEntity = s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate && e.TargetSystemId == nextSysId);
        if (gateEntity != null)
        {
            float d = Dist(s.ShipX, s.ShipY, s.ShipZ, gateEntity.X, gateEntity.Y, gateEntity.Z);
            if (d <= gateEntity.Radius + 14f)
            {
                InitiateGateJump(s, nextSysId);
            }
            else
            {
                s.SelectedEntityId = gateEntity.Id;
                s.FlightMode = FlightMode.Approach;
            }
        }
        else
        {
            var gateSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Stargate && w.TargetSystemId == nextSysId);
            if (gateSite != null)
                WarpToSiteInternal(s, gateSite);
            else
                s.AutopilotActive = false;
        }
    }

    // ===================== PUBLIC PLAYER ACTIONS =====================

    public void FocusAllModulesAndDronesOnEntity(string entityId)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping) return;
            var ent = s.Entities.Find(e => e.Id == entityId);
            if (ent == null) return;

            s.SelectedEntityId = ent.Id;
            if (!s.LockedEntityIds.Contains(ent.Id))
            {
                if (s.LockedEntityIds.Count >= 4)
                    s.LockedEntityIds.RemoveAt(0);
                s.LockedEntityIds.Add(ent.Id);
            }
            s.GateCloakRemainingSec = 0f;

            bool isOre = ent.Type == EntityType.Asteroid;
            bool isEnemy = IsHostileTarget(ent) || ent.Type == EntityType.PirateRat;

            if (isOre || isEnemy)
            {
                foreach (var m in s.Modules)
                {
                    if (!GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var def)) continue;
                    bool match = isOre
                        ? def.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting
                        : def.Category is ModuleCategory.Turret or ModuleCategory.Missile or ModuleCategory.TargetPainter or ModuleCategory.SensorDisruptor or ModuleCategory.EcmJammer or ModuleCategory.ShieldSiphon;
                    if (match)
                    {
                        m.TargetEntityId = ent.Id;
                        m.Active = true;
                    }
                }
                if (s.ActiveShip.DroneBandwidth > 0)
                {
                    s.DronesDeployed = true;
                    _droneFireTimer = 2.0f; // Drones immediately switch and engage on next tick
                }
                ShowToast(isOre ? $"All mining modules & drones focused on {ent.Name}" : $"All weapons & drones focused on {ent.Name}");
            }
            _dirty = true;
        }
    }

    public void SelectEntity(string? entityId)
    {
        lock (_lock)
        {
            State.SelectedEntityId = entityId;
        }
    }

    public void ToggleLockEntity(string entityId)
    {
        lock (_lock)
        {
            var s = State;
            if (s.LockedEntityIds.Contains(entityId))
            {
                s.LockedEntityIds.Remove(entityId);
            }
            else
            {
                if (s.LockedEntityIds.Count >= s.ActiveShip.MaxTargets)
                {
                    ShowToast($"Max targets locked ({s.ActiveShip.MaxTargets}). Unlock one first.");
                    return;
                }
                s.LockedEntityIds.Add(entityId);
                s.SelectedEntityId = entityId;
            }
        }
    }

    public void SetFlightMode(FlightMode mode)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode == FlightMode.Docked || s.FlightMode == FlightMode.Warping || s.FlightMode == FlightMode.Jumping)
                return;
            if (s.ActiveShip.ShipClass == ShipClass.Hauler && mode != FlightMode.Idle)
            {
                ShowToast("Titan Freighter has no sublight engines. Use Singularity Jump Portal!");
                return;
            }
            if (mode == FlightMode.Idle)
            {
                s.FlightMode = FlightMode.Idle;
                s.AlignProgress = 0f;
                s.PendingInteractEntityId = null;
            }
            else if (s.SelectedEntityId != null)
            {
                s.FlightMode = mode;
                s.PendingInteractEntityId = null;
            }
            else
            {
                ShowToast("Select a target first.");
            }
        }
    }

    public void FlyToPoint(float x, float z)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping)
                return;
            if (s.ActiveShip.ShipClass == ShipClass.Hauler)
            {
                ShowToast("Titan Freighter has no sublight engines. Use Singularity Jump Portal!");
                return;
            }
            s.MoveTargetX = x;
            s.MoveTargetZ = z;
            s.MovePingAge = 0f;
            s.FlightMode = FlightMode.MoveToPoint;
            s.AlignProgress = 0f;
            s.PendingInteractEntityId = null;
            s.GateCloakRemainingSec = 0f;
        }
    }

    public void BurnForward(float? cameraYaw = null)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping) return;
            if (cameraYaw.HasValue)
                s.ShipYaw = NormalizeAngle(cameraYaw.Value + MathF.PI);
            s.FlightMode = FlightMode.ManualForward;
            s.AlignProgress = 0f;
            s.PendingInteractEntityId = null;
            s.GateCloakRemainingSec = 0f;
        }
    }

    public void BurnOutOfBubble()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping) return;

            var bubble = s.Entities
                .Where(e => e.Type == EntityType.WarpBubble)
                .OrderBy(e => Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z))
                .FirstOrDefault();
            if (bubble != null)
            {
                float dx = s.ShipX - bubble.X;
                float dz = s.ShipZ - bubble.Z;
                if (dx * dx + dz * dz < 0.25f)
                {
                    dx = 0f;
                    dz = 1f;
                }
                s.ShipYaw = MathF.Atan2(dx, dz);
            }

            s.FlightMode = FlightMode.ManualForward;
            s.AlignProgress = 0f;
            s.PendingInteractEntityId = null;
            s.GateCloakRemainingSec = 0f;

            // Activate fitted Surge Drive / Afterburner if inactive
            foreach (var m in s.Modules)
            {
                if (!m.Active && GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var md) &&
                    md.Category is ModuleCategory.Microwarpdrive or ModuleCategory.Afterburner)
                {
                    m.Active = true;
                    break;
                }
            }

            ShowToast("Burning out of interdiction bubble!");
            AppendLog("Emergency Burn-Out engaged -> Steering clear of Warp Disruption Bubble!", 0xFFFAAD3F);
        }
    }

    public static readonly float[] OrbitRangePresetsKm = { 5f, 10f, 15f, 25f, 35f, 50f };

    public void SetOrbitRange(float rangeKm)
    {
        lock (_lock)
        {
            float clamped = Math.Clamp(rangeKm, 5f, 60f);
            State.Settings.OrbitRangeKm = clamped;
            _dirty = true;
            SaveSettings();
        }
    }

    public void StepOrbitRange(int direction)
    {
        lock (_lock)
        {
            float cur = State.Settings.OrbitRangeKm;
            float next = cur;
            if (direction > 0)
            {
                foreach (float p in OrbitRangePresetsKm)
                {
                    if (p > cur + 0.01f) { next = p; break; }
                }
            }
            else if (direction < 0)
            {
                for (int i = OrbitRangePresetsKm.Length - 1; i >= 0; i--)
                {
                    if (OrbitRangePresetsKm[i] < cur - 0.01f) { next = OrbitRangePresetsKm[i]; break; }
                }
            }
            State.Settings.OrbitRangeKm = next;
            _dirty = true;
            SaveSettings();
            ShowToast($"Orbit range: {next:0} km");
        }
    }

    public void OrbitEntityAtRange(string entityId, float rangeKm)
    {
        lock (_lock)
        {
            SelectEntity(entityId);
            State.Settings.OrbitRangeKm = Math.Clamp(rangeKm, 5f, 60f);
            _dirty = true;
            SaveSettings();
            SetFlightMode(FlightMode.Orbit);
            ShowToast($"Orbiting at {State.Settings.OrbitRangeKm:0} km");
        }
    }

    public void ReorderModule(int fromSlotIndex, int toSlotIndex)
    {
        if (fromSlotIndex == toSlotIndex) return;
        lock (_lock)
        {
            var s = State;
            int fromIdx = s.Modules.FindIndex(m => m.SlotIndex == fromSlotIndex);
            int toIdx = s.Modules.FindIndex(m => m.SlotIndex == toSlotIndex);
            if (fromIdx < 0 || toIdx < 0 || fromIdx == toIdx) return;

            var moved = s.Modules[fromIdx];
            s.Modules.RemoveAt(fromIdx);
            s.Modules.Insert(toIdx, moved);
            for (int i = 0; i < s.Modules.Count; i++)
                s.Modules[i].SlotIndex = i;

            s.ShipFittings[s.ActiveShipId] = s.Modules.Select(m => m.ModuleId).ToList();
            s.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _saveManager.Save(s);
        }
    }

    public void ToggleModule(int slotIndex)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping) return;
            var m = s.Modules.FirstOrDefault(x => x.SlotIndex == slotIndex);
            if (m == null || !GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var def)) return;
            if (def.Category == ModuleCategory.JumpPortalDrive)
            {
                if (s.ActiveShip.ShipClass != ShipClass.Hauler)
                {
                    ShowToast("Singularity Jump Portal requires a Titan Freighter.");
                    return;
                }
                s.JumpPortalMapMode = true;
                s.ActiveOverlay = ActiveOverlay.StarMap;
                ShowToast("SINGULARITY PORTAL ONLINE — Select any star system on the Star Map!");
                return;
            }
            if (def.CycleSeconds <= 0f)
            {
                ShowToast($"{def.Name} is a passive upgrade.");
                return;
            }
            if (m.Active)
            {
                m.Active = false;
                m.CycleProgress = 0f;
                m.TargetEntityId = null;
                s.Beams.RemoveAll(b => b.Id == $"mine_{m.SlotIndex}" || b.Id == $"wpn_{m.SlotIndex}" || b.Id == $"claim_{m.SlotIndex}");
                return;
            }

            if (def.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting or ModuleCategory.Turret or ModuleCategory.Missile)
            {
                bool isMining = def.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting;
                m.TargetEntityId = null;

                if (!isMining && s.SelectedEntityId != null)
                {
                    var selectedFriendly = s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId && IsFriendlyTarget(e));
                    if (selectedFriendly != null)
                    {
                        if (!s.FriendlyFireWarningAccepted)
                        {
                            s.ShowFriendlyFireWarningModal = true;
                            s.PendingFriendlyFireSlotIndex = slotIndex;
                            s.PendingFriendlyFireTargetId = selectedFriendly.Id;
                            s.PendingFriendlyFireTargetName = selectedFriendly.Name;
                            return;
                        }
                        m.TargetEntityId = selectedFriendly.Id;
                        if (!s.LockedEntityIds.Contains(selectedFriendly.Id) && s.LockedEntityIds.Count < s.ActiveShip.MaxTargets)
                            s.LockedEntityIds.Add(selectedFriendly.Id);
                        m.Active = true;
                        return;
                    }
                }

                var target = isMining
                    ? ResolveTarget(s, m, EntityType.Asteroid)
                    : ResolveHostileTarget(s, m);
                if (target == null)
                {
                    ShowToast(isMining ? "No asteroid on grid. Warp to an Asteroid Belt!" : "No hostile or bubble target on grid.");
                    return;
                }
                m.TargetEntityId = target.Id;
                s.SelectedEntityId = target.Id;
                if (!s.LockedEntityIds.Contains(target.Id) && s.LockedEntityIds.Count < s.ActiveShip.MaxTargets)
                    s.LockedEntityIds.Add(target.Id);
            }
            m.Active = true;
        }
    }

    public void ConfirmFriendlyFireWarning()
    {
        lock (_lock)
        {
            var s = State;
            s.FriendlyFireWarningAccepted = true;
            s.ShowFriendlyFireWarningModal = false;
            int slotIdx = s.PendingFriendlyFireSlotIndex;
            string? targetId = s.PendingFriendlyFireTargetId;
            s.PendingFriendlyFireSlotIndex = -1;
            s.PendingFriendlyFireTargetId = null;
            s.PendingFriendlyFireTargetName = null;

            if (slotIdx >= 0 && targetId != null &&
                s.FlightMode is not (FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping))
            {
                var m = s.Modules.FirstOrDefault(x => x.SlotIndex == slotIdx);
                var target = s.Entities.FirstOrDefault(e => e.Id == targetId && IsFriendlyTarget(e));
                if (m != null && target != null)
                {
                    m.TargetEntityId = target.Id;
                    s.SelectedEntityId = target.Id;
                    if (!s.LockedEntityIds.Contains(target.Id) && s.LockedEntityIds.Count < s.ActiveShip.MaxTargets)
                        s.LockedEntityIds.Add(target.Id);
                    m.Active = true;
                }
            }
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    public void CancelFriendlyFireWarning()
    {
        lock (_lock)
        {
            State.ShowFriendlyFireWarningModal = false;
            State.PendingFriendlyFireSlotIndex = -1;
            State.PendingFriendlyFireTargetId = null;
            State.PendingFriendlyFireTargetName = null;
        }
    }

    public void DeactivateAllModules()
    {
        lock (_lock)
        {
            var s = State;
            int turnedOff = 0;
            foreach (var m in s.Modules)
            {
                if (m.Active)
                {
                    m.Active = false;
                    m.CycleProgress = 0f;
                    turnedOff++;
                }
            }
            s.Beams.RemoveAll(b => b.Id.StartsWith("mine_") || b.Id.StartsWith("wpn_"));
            if (turnedOff > 0)
                ShowToast($"Deactivated {turnedOff} module(s).");
        }
    }

    public void ToggleDrones()
    {
        lock (_lock)
        {
            var s = State;
            if (s.ActiveShip.DroneBandwidth <= 0)
            {
                ShowToast("Current hull has no drone bay.");
                return;
            }
            s.DronesDeployed = !s.DronesDeployed;
        }
    }

    public void TriggerSystemScan()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode == FlightMode.Docked || s.ScanWaveProgress >= 0f) return;
            s.ScanWaveProgress = 0.01f;
            AdvanceContracts(s, ContractType.SystemSurvey, 1);
        }
    }

    private void RevealHiddenStashes(GameState s)
    {
        bool isExplorer = s.ActiveShip.ShipClass == ShipClass.Explorer;
        int newStashes = 0;
        int hiddenRemaining = 0;
        foreach (var site in s.WarpSites)
        {
            if (!site.Discovered)
            {
                if (isExplorer)
                {
                    site.Discovered = true;
                    s.DiscoveredSiteIds.Add(site.Id);
                    newStashes++;
                }
                else
                {
                    hiddenRemaining++;
                }
            }
        }
        int newMoons = 0;
        foreach (var m in s.CurrentSystem.Moons)
        {
            if (s.ScannedMoonIds.Add(m.Id)) newMoons++;
        }
        if (newStashes > 0 || newMoons > 0)
        {
            AppendLog($"Scan complete: revealed {newStashes} hidden site(s), surveyed {newMoons} moon(s)!", 0xFF22C55E);
            ShowToast($"Scan found {newStashes} hidden site(s), {newMoons} moon(s)!");
            _dirty = true;
        }
        else if (hiddenRemaining > 0)
        {
            AppendLog($"System scan detected {hiddenRemaining} unresolved deep-space signature(s). Pilot an Explorer ship (Specter) to reveal them!", 0xFFFAAD3F);
            ShowToast("Hidden signatures require an Explorer ship (Specter) to scan!");
        }
        else
        {
            ShowToast("System scan complete — all signatures known.");
        }
    }

    private void TryRollRareJackpot(GameState s, bool isStash)
    {
        s.Wealth.TotalLootDrops++;
        // 1 in 100 rare jackpot drop scaled by system security (Void-Sec = 10M, Border-Sec = 750K, Core-Sec = 150K)
        if (s.Wealth.TotalLootDrops >= 10 && _rng.Next(100) == 0)
        {
            long jackpot = s.CurrentSystem.Security <= 0.0 ? 10_000_000L
                : (s.CurrentSystem.Security <= 0.4 ? 750_000L : 150_000L);
            s.Credits += jackpot;
            s.Wealth.SessionEarnedCr += jackpot;
            if (isStash) s.Wealth.LifetimeStashCr += jackpot;
            else s.Wealth.LifetimeRattingCr += jackpot;
            AppendLog($"RARE JACKPOT DROP! Recovered {FormatCr(jackpot)} Encrypted Vault Key!", 0xFFFFD700);
            ShowToast($"RARE {FormatCr(jackpot)} JACKPOT DROP!");
            _dirty = true;
        }
    }

    private void LootWreckInternal(GameState s, SpaceEntity e)
    {
        foreach (var kv in e.LootItems)
            s.LootHold[kv.Key] = s.LootHold.GetValueOrDefault(kv.Key, 0) + kv.Value;
        var oreParts = new List<string>();
        foreach (var kv in e.LootOres)
        {
            s.OreHold[kv.Key] = s.OreHold.GetValueOrDefault(kv.Key, 0) + kv.Value;
            oreParts.Add($"+{kv.Value:N0} {kv.Key}");
        }
        if (e.LootCredits > 0)
        {
            s.Credits += e.LootCredits;
            s.Wealth.LifetimeRattingCr += e.LootCredits;
            s.Wealth.SessionEarnedCr += e.LootCredits;
        }
        s.Entities.Remove(e);
        string oreText = oreParts.Count > 0 ? $" & {string.Join(", ", oreParts)}" : "";
        AppendLog($"Salvaged {e.Name} (+{FormatCr(e.LootCredits)}{oreText}).", 0xFF22C55E);
        TryRollRareJackpot(s, isStash: false);
        _dirty = true;
    }

    private void CrackStashInternal(GameState s, SpaceEntity e)
    {
        bool hasAnalyzer = s.Modules.Any(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.StashAnalyzer);
        float step = hasAnalyzer ? 0.55f : 0.34f;
        e.CrackProgress = Math.Min(1f, e.CrackProgress + step);
        UpsertBeam(s, "crack_beam", s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z, 0.72f, 0.45f, 1.0f, 0.22f, true, 0.8f);
        if (e.CrackProgress >= 1f)
        {
            double mult = (1.0 + s.ActiveShip.ScanBonusPct / 100.0) *
                          (1.0 + (s.SkillLevels.GetValueOrDefault(SkillType.Exploration, 1) - 1) * 0.12);
            long cr = (long)((e.LootCredits > 0 ? e.LootCredits : 25_000L) * mult);
            s.Credits += cr;
            s.Wealth.LifetimeStashCr += cr;
            s.Wealth.SessionEarnedCr += cr;
            s.Wealth.TotalStashesCracked++;
            AdvanceContracts(s, ContractType.RelicRecovery, 1);
            foreach (var kv in e.LootItems)
                s.LootHold[kv.Key] = s.LootHold.GetValueOrDefault(kv.Key, 0) + kv.Value;
            s.Entities.Remove(e);
            AppendLog($"Cracked {e.Name}! Recovered {FormatCr(cr)} & rare salvage.", 0xFFC084FC);
            ShowToast($"Vault cracked! +{FormatCr(cr)}");
            TryRollRareJackpot(s, isStash: true);
            _dirty = true;
        }
        else
        {
            ShowToast($"Decrypting vault: {(int)(e.CrackProgress * 100)}%");
        }
    }

    public void InteractWithEntity(string entityId)
    {
        lock (_lock)
        {
            var s = State;
            var e = s.Entities.FirstOrDefault(x => x.Id == entityId);
            if (e == null) return;
            float dist = Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z);

            switch (e.Type)
            {
                case EntityType.Station:
                    if (dist <= e.Radius + 62f)
                        DockAtStationInternal(s);
                    else
                    {
                        s.SelectedEntityId = e.Id;
                        s.PendingInteractEntityId = e.Id;
                        s.FlightMode = FlightMode.Approach;
                        ShowToast("Approaching Starport to dock...");
                    }
                    break;

                case EntityType.Stargate:
                    if (e.TargetSystemId != null)
                    {
                        // Crashing a gate works even while scrambled or bubbled!
                        if (dist <= e.Radius + 22f)
                            InitiateGateJump(s, e.TargetSystemId);
                        else
                        {
                            s.SelectedEntityId = e.Id;
                            s.PendingInteractEntityId = e.Id;
                            s.FlightMode = FlightMode.Approach;
                            ShowToast("Approaching Jump Gate to jump...");
                        }
                    }
                    break;

                case EntityType.Wreck:
                    if (dist <= 16f)
                        LootWreckInternal(s, e);
                    else
                    {
                        s.SelectedEntityId = e.Id;
                        s.PendingInteractEntityId = e.Id;
                        s.FlightMode = FlightMode.Approach;
                        ShowToast("Approaching wreck to salvage...");
                    }
                    break;

                case EntityType.Stash:
                    if (dist <= 18f)
                        CrackStashInternal(s, e);
                    else
                    {
                        s.SelectedEntityId = e.Id;
                        s.PendingInteractEntityId = e.Id;
                        s.FlightMode = FlightMode.Approach;
                        ShowToast("Approaching relic vault...");
                    }
                    break;

                case EntityType.SovBeacon:
                    if (s.Entities.Any(x => x.Type == EntityType.PirateRat))
                    {
                        ShowToast("Clear all hostile defenders before claiming Sovereignty!");
                        return;
                    }
                    if (dist <= 22f)
                    {
                        bool hasClaimLink = s.Modules.Any(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.SectorClaimLink);
                        float sovSkill = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Sovereignty, 1) - 1) * 0.15f;
                        e.CrackProgress = Math.Min(1f, e.CrackProgress + (hasClaimLink ? 0.50f : 0.25f) * sovSkill);
                        UpsertBeam(s, "sov_beam", s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z, 1.00f, 0.78f, 0.12f, 0.28f, true, 1.5f, isSwirl: true);
                        if (e.CrackProgress >= 1f)
                        {
                            if (!s.ConqueredSystems.ContainsKey(s.CurrentSystemId))
                            {
                                s.ConqueredSystems[s.CurrentSystemId] = new ConqueredSystemState { SystemId = s.CurrentSystemId };
                                bool isApex = s.CurrentSystemId == "apex_throne";
                                bool winTriggered = isApex && !s.HasWonGame;
                                if (winTriggered)
                                {
                                    s.Credits += 500_000_000L;
                                    s.HasWonGame = true;
                                    s.ActiveOverlay = ActiveOverlay.Victory;
                                    AppendLog("VICTORY! You conquered Apex Throne and now OWN VOIDFORGE! +500,000,000 CR!", 0xFFFFD700);
                                    ShowToast("GALAXY CONQUERED! YOU OWN VOIDFORGE!");
                                }
                                else
                                {
                                    AppendLog($"SOVEREIGNTY CLAIMED: {s.CurrentSystem.Name} is now under your banner!", 0xFFFAAD3F);
                                    ShowToast($"Conquered {s.CurrentSystem.Name}!");
                                }
                                _dirty = true;
                            }
                        }
                        else
                        {
                            ShowToast($"Capturing Sovereignty Beacon: {(int)(e.CrackProgress * 100)}%");
                        }
                    }
                    else
                    {
                        s.SelectedEntityId = e.Id;
                        s.FlightMode = FlightMode.Approach;
                    }
                    break;

                case EntityType.MoonNode:
                    s.ActiveOverlay = ActiveOverlay.Moons;
                    break;

                case EntityType.RiftExit:
                    if (dist <= 20f)
                        ExitAlienSpaceInternal(s);
                    else
                    {
                        s.SelectedEntityId = e.Id;
                        s.PendingInteractEntityId = e.Id;
                        s.FlightMode = FlightMode.Approach;
                        ShowToast("Approaching Xenorift Extraction Conduit...");
                    }
                    break;
            }
        }
    }

    public void WarpToSite(string siteId, float landingRangeKm = 0f)
    {
        lock (_lock)
        {
            var s = State;
            if (s.ActiveShip.ShipClass == ShipClass.Hauler)
            {
                ShowToast("Titan Freighter cannot warp! Activate Singularity Jump Portal outside the Starport.");
                return;
            }
            if (s.Modules.Any(m => m.Active && m.ModuleId == "bastion_mk1"))
            {
                ShowToast("Disengage Bastion Overdrive Core before warping!");
                return;
            }
            var site = s.WarpSites.FirstOrDefault(w => w.Id == siteId);
            if (site == null) return;
            WarpToSiteInternal(s, site, landingRangeKm);
        }
    }

    private void WarpToSiteInternal(GameState s, WarpSite site, float landingRangeKm = 0f, bool autoDock = false)
    {
        if (s.InAlienSpace)
        {
            ShowToast("Standard Warp locked inside Xenorift! Burn to the Extraction Conduit.");
            return;
        }
        if (s.FlightMode == FlightMode.Docked)
            UndockInternal(s);
        if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping)
        {
            ShowToast("Already in warp!");
            return;
        }
        if (IsWarpDisrupted(s))
        {
            ShowToast("Cannot warp: interdiction active! Burn out or clear tacklers.");
            return;
        }
        if (site.Id == s.CurrentSiteId)
        {
            ShowToast($"Already at {site.Name}.");
            return;
        }

        float distAu = GetSiteDistanceAu(s, site);
        float warpCapCost = s.MaxCapacitor * Math.Clamp(0.10f + (distAu / 45f) * 0.20f, 0.10f, 0.30f);
        if (s.Capacitor < warpCapCost)
        {
            ShowToast($"Insufficient CAP to warp! Need {(int)warpCapCost} CAP ({(int)s.Capacitor}/{(int)s.MaxCapacitor}).");
            return;
        }
        s.Capacitor = Math.Max(0f, s.Capacitor - warpCapCost);
        s.GateCloakRemainingSec = 0f;
        var curSite = s.WarpSites.FirstOrDefault(w => w.Id == s.CurrentSiteId);
        float dx = curSite != null ? (site.SystemX - curSite.SystemX) : site.SystemX;
        float dz = curSite != null ? (site.SystemZ - curSite.SystemZ) : site.SystemZ;
        if (MathF.Abs(dx) + MathF.Abs(dz) < 0.01f) { dx = 0.6f; dz = -0.8f; }
        s.WarpHeadingYaw = MathF.Atan2(dx, dz);

        float cruiseAu = Math.Max(1.5f, s.ActiveShip.WarpSpeedAu);
        float cruiseSec = Math.Clamp(distAu / cruiseAu, 2.0f, 9.5f);
        s.WarpTotalSec = 2.0f + cruiseSec + 2.3f; // 3-phase warp (accel + cruise + decel)

        s.WarpTargetSiteId = site.Id;
        s.WarpTargetSiteName = site.Name;
        s.WarpDistanceTotalAu = distAu;
        s.WarpDistanceRemainingAu = distAu;
        s.WarpLandingRangeKm = Math.Clamp(landingRangeKm, 0f, 50f);
        s.AlignProgress = 0f;
        s.WarpProgress = 0f;
        s.WarpElapsedSec = 0f;
        s.WarpDepartureOffset = 0f;
        s.WarpArrivalOffset = 0f;
        s.WarpDestinationLoaded = false;
        s.FlightMode = FlightMode.Aligning;
        s.AutoDockOnArrival = autoDock && site.Type == WarpSiteType.Station;
        s.LockedEntityIds.Clear();
        s.Beams.Clear();
        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) &&
                d.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.IceHarvesting or ModuleCategory.Turret or ModuleCategory.Missile)
                m.Active = false;
        }
    }

    public void CancelWarp()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode == FlightMode.Aligning)
            {
                s.FlightMode = FlightMode.Idle;
                s.AlignProgress = 0f;
                s.WarpTargetSiteId = null;
                s.WarpTargetSiteName = null;
                s.AutoDockOnArrival = false;
                bool wasAutopilot = s.AutopilotActive;
                if (wasAutopilot)
                {
                    s.AutopilotActive = false;
                    s.AutopilotRoute.Clear();
                }
                ShowToast(wasAutopilot ? "Autopilot & warp alignment aborted." : "Warp alignment aborted.");
            }
        }
    }

    private void PreloadDestinationGrid(GameState s, WarpSite? dest)
    {
        if (dest == null) return;
        s.CurrentSiteId = dest.Id;
        s.CurrentSiteName = dest.Name;
        s.SitePlanetOffsetX = dest.SystemX * 3.2f;
        s.SitePlanetOffsetZ = dest.SystemZ * 3.2f;

        s.LockedEntityIds.Clear();
        s.SelectedEntityId = null;
        s.Beams.Clear();

        var sov = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
        s.Entities = GenerateEntitiesForSite(s.CurrentSystem, dest, sov);
        if (dest.Type == WarpSiteType.AsteroidBelt)
            _beltRatRespawnTimer = s.CurrentSystem.Security >= 0.5 ? 180f : (s.CurrentSystem.Security >= 0.1 ? 120f : 90f);

        // Preserve warp heading so the ship flies completely straight through deceleration without snapping!
        float yaw = s.WarpHeadingYaw;
        float fwdX = MathF.Sin(yaw);
        float fwdZ = MathF.Cos(yaw);

        float centerZ = dest.Type switch
        {
            WarpSiteType.Station      => -18f,
            WarpSiteType.Stargate     => -16f,
            WarpSiteType.Moon         => -26f,
            WarpSiteType.SovConquest  => -16f,
            WarpSiteType.AsteroidBelt => -8f,
            WarpSiteType.IceField     => -6f,
            _ => -12f
        };
        float baseDist = dest.Type switch
        {
            WarpSiteType.Station      => 60f,
            WarpSiteType.Stargate     => 18f,
            WarpSiteType.Moon         => 20f,
            WarpSiteType.AsteroidBelt => 0f,
            WarpSiteType.IceField     => 0f,
            _ => 18f
        };
        float arrivalDist = baseDist + s.WarpLandingRangeKm;

        var bubble = s.Entities.FirstOrDefault(e => e.Type == EntityType.WarpBubble);
        if (bubble != null)
        {
            // Warp Disruption Bubble physically drags incoming ships out of warp right at the outer bubble rim!
            float edgeDist = Math.Max(3.5f, bubble.BubbleRadius - 1.2f);
            s.ShipX = bubble.X - fwdX * edgeDist;
            s.ShipY = bubble.Y;
            s.ShipZ = bubble.Z - fwdZ * edgeDist;
        }
        else
        {
            s.ShipX = -fwdX * arrivalDist;
            s.ShipY = 0f;
            s.ShipZ = centerZ - fwdZ * arrivalDist;
        }

        // Safety clearance: never land inside any asteroid / ice rock even when warping at custom ranges
        foreach (var rock in s.Entities)
        {
            if (rock.Type != EntityType.Asteroid) continue;
            float dx = s.ShipX - rock.X;
            float dy = s.ShipY - rock.Y;
            float dz = s.ShipZ - rock.Z;
            float d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            float minClear = rock.Radius + 4.5f;
            if (d < minClear)
            {
                if (d < 0.01f) { dx = 0f; dy = 0f; dz = 1f; d = 1f; }
                s.ShipX = rock.X + (dx / d) * minClear;
                s.ShipY = rock.Y + (dy / d) * minClear;
                s.ShipZ = rock.Z + (dz / d) * minClear;
            }
        }
        s.ShipYaw = yaw;
        s.ShipPitch = 0f;
        s.ShipRoll = 0f;
    }

    private void CompleteWarpArrival(GameState s, WarpSite? dest)
    {
        if (dest == null) { s.FlightMode = FlightMode.Idle; return; }
        if (!s.WarpDestinationLoaded)
            PreloadDestinationGrid(s, dest);

        s.WarpProgress = 0f;
        s.AlignProgress = 0f;
        s.WarpElapsedSec = 0f;
        s.WarpDepartureOffset = 0f;
        s.WarpArrivalOffset = 0f;
        s.WarpDestinationLoaded = false;
        s.ShipSpeedMs = 45f;
        s.FlightMode = FlightMode.Idle;
        s.InWarpBubble = s.Entities.Any(e => e.Type == EntityType.WarpBubble &&
            Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) <= e.BubbleRadius);
        if (dest.Type is WarpSiteType.AsteroidBelt or WarpSiteType.IceField)
        {
            var greeter = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcMiner);
            if (greeter != null)
            {
                string[] greetings =
                {
                    "o7 Welcome to the field, pilot! Watch your overview for red gankers—if they jump you, just type \"help\" in chat and defense fleet will warp in!",
                    "o7 Fly safe out here! Red gank squads drop on miners every now and then. Just say \"help\" in local if you need backup!",
                    "o7 Good to see another ship on grid. Keep an eye out for Vex's red gankers—type \"help\" in chat anytime if you get tackled!"
                };
                AppendLog($"[LOCAL] {greeter.Name}: {greetings[_rng.Next(greetings.Length)]}", 0xFFFAAD3F);
                ShowToast($"{greeter.Name} salutes you (o7) — Watch for pirates! Type \"help\" in chat for backup.");
            }
            // Randomize rare ganker pop-in timer on belt arrival (3 to 7 minutes)
            _ambientGankTimer = ComputeAmbientGankInterval(s.CurrentSystem.Security);
        }

        // Reset any previous spy ambush; arm a new one only in non-high-sec ore fields every 3-5 trips
        _spyAmbushPhase = 0;
        _spyAmbushTimer = 0f;
        _spyAmbushSiteId = null;
        _spyChatSent = false;
        if (dest.Type == WarpSiteType.AsteroidBelt && s.CurrentSystem.Security < 0.9)
        {
            _oreFieldsUntilSpyAmbush--;
            if (_oreFieldsUntilSpyAmbush <= 0)
            {
                _oreFieldsUntilSpyAmbush = _rng.Next(3, 6);
                _spyAmbushPhase = 1;
                _spyAmbushTimer = 10f + (float)_rng.NextDouble() * 8f;
                _spyAmbushSiteId = dest.Id;
                _spyChatSent = false;
            }
        }

        if (dest.Type == WarpSiteType.Station && s.AutoDockOnArrival)
        {
            s.AutoDockOnArrival = false;
            DockAtStationInternal(s);
        }
        else
        {
            if (s.Entities.Any(e => e.Type == EntityType.WarpBubble))
            {
                AppendLog($"INTERDICTED! Dropped at outer edge of Warp Disruption Bubble near {dest.Name}. Burn forward to gate or destroy bubble!", 0xFFEF4444);
                ShowToast("Caught at edge of Warp Bubble!");
            }

            // Mining belt trips no longer spawn random ambush Dreadnoughts (Dreadnoughts are final boss only)
            if (dest.Type == WarpSiteType.CombatAnomaly)
            {
                s.AnomalyWaveNumber = 1;
                s.AnomalyMaxWaves = 3;
            }
        }
        _dirty = true;
    }

    public void JumpCurrentStargate()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode is FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping) return;
            var gate = s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate && e.TargetSystemId != null);
            if (gate == null || gate.TargetSystemId == null)
            {
                ShowToast("No Jump Gate on grid.");
                return;
            }
            float dist = Dist(s.ShipX, s.ShipY, s.ShipZ, gate.X, gate.Y, gate.Z);
            if (dist <= gate.Radius + 22f)
            {
                InitiateGateJump(s, gate.TargetSystemId);
            }
            else
            {
                s.SelectedEntityId = gate.Id;
                s.PendingInteractEntityId = gate.Id;
                s.FlightMode = FlightMode.Approach;
                ShowToast("Approaching Jump Gate to jump...");
            }
        }
    }

    public void ConfirmPoliceWarningJump()
    {
        var s = State;
        string? targetId = s.PendingPoliceWarningSystemId;
        s.HasSeenPoliceStandingJumpWarning = true;
        s.PendingPoliceWarningSystemId = null;
        s.PendingPoliceWarningRegion = null;
        s.PendingPoliceWarningStanding = 0;
        _dirty = true;
        if (!string.IsNullOrEmpty(targetId))
        {
            InitiateGateJump(s, targetId);
        }
    }

    public void CancelPoliceWarningJump()
    {
        var s = State;
        s.PendingPoliceWarningSystemId = null;
        s.PendingPoliceWarningRegion = null;
        s.PendingPoliceWarningStanding = 0;
    }

    private void InitiateGateJump(GameState s, string targetSystemId)
    {
        if (s.InAlienSpace) { ShowToast("Exit Xenorift before using Jump Gates."); return; }
        if (s.FlightMode == FlightMode.Jumping) return;
        if (!GalaxyMap.SystemById.TryGetValue(targetSystemId, out var targetSys)) return;

        // One-time modal warning before jumping into a policed system where regional police score < 0
        int targetPoliceScore = s.GetRegionStanding(targetSys.Region);
        if (targetSys.Security >= 0.1 && targetPoliceScore < 0 && !s.HasSeenPoliceStandingJumpWarning)
        {
            s.PendingPoliceWarningSystemId = targetSystemId;
            s.PendingPoliceWarningRegion = targetSys.Region;
            s.PendingPoliceWarningStanding = targetPoliceScore;
            return;
        }

        // Ship-to-System Security Warning before jumping through Stargate
        if (targetSys.Security < s.ActiveShip.RecommendedMinSecurity)
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (_warnedGateTargetSystemId != targetSystemId || nowMs > _warnedGateExpiresAtMs)
            {
                _warnedGateTargetSystemId = targetSystemId;
                _warnedGateExpiresAtMs = nowMs + 12_000L;
                string warn = $"WARNING: Your {s.ActiveShip.Name} ({s.ActiveShip.ClassLabel}) is rated for {s.ActiveShip.RecommendedZoneLabel}. " +
                              $"{targetSys.Name} is {targetSys.Security:+0.0;-0.0;0.0} sec — your ship is outmatched there! Click Jump Gate again within 12s to jump anyway.";
                AppendLog(warn, 0xFFEF4444);
                ShowToast($"DANGER: {s.ActiveShip.Name} is outmatched in {targetSys.Name} ({targetSys.Security:+0.0;-0.0;0.0})! Click Jump again to confirm.");
                return;
            }
            _warnedGateTargetSystemId = null;
        }

        // Distance-based Stargate Jump CAP cost (12%..30% of max CAP -> at least 3 jumps before recovery)
        float sysMapDist = MathF.Sqrt(
            MathF.Pow(targetSys.MapX - s.CurrentSystem.MapX, 2f) +
            MathF.Pow(targetSys.MapY - s.CurrentSystem.MapY, 2f));
        float jumpCapCost = s.MaxCapacitor * Math.Clamp(0.12f + sysMapDist * 0.90f, 0.12f, 0.30f);
        if (s.Capacitor < jumpCapCost)
        {
            ShowToast($"Insufficient CAP to jump! Need {(int)jumpCapCost} CAP ({(int)s.Capacitor}/{(int)s.MaxCapacitor}).");
            return;
        }
        s.Capacitor = Math.Max(0f, s.Capacitor - jumpCapCost);
        s.GateCloakRemainingSec = 0f;

        var gate = s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate && e.TargetSystemId == targetSystemId)
                   ?? s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate);

        s.FlightMode = FlightMode.Jumping;
        s.JumpProgress = 0f;
        s.JumpGateOffset = 0f;
        s.JumpDestinationLoaded = false;
        s.JumpStartX = s.ShipX;
        s.JumpStartY = s.ShipY;
        s.JumpStartZ = s.ShipZ;
        s.JumpGateX = gate?.X ?? 0f;
        s.JumpGateY = gate?.Y ?? 0f;
        s.JumpGateZ = gate?.Z ?? -16f;
        s.JumpTargetSystemId = targetSystemId;
        s.JumpTargetSystemName = targetSys.Name;
        s.PendingInteractEntityId = null;
        s.SelectedEntityId = null;
        s.LockedEntityIds.Clear();
        s.Beams.Clear();
        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) &&
                d.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.Turret or ModuleCategory.Missile)
                m.Active = false;
        }
    }

    private void LoadJumpDestinationGrid(GameState s, string? targetSystemId)
    {
        if (targetSystemId == null || !GalaxyMap.SystemById.TryGetValue(targetSystemId, out var sys))
        {
            s.JumpDestinationLoaded = true;
            return;
        }
        string fromSystemId = s.CurrentSystemId;
        string prevSysId = s.CurrentSystemId;
        s.CurrentSystemId = sys.Id;
        SwitchActiveStationHangar(s, prevSysId, sys.Id);
        s.GateCloakRemainingSec = 30.0f;

        if (s.AutopilotRoute.Count > 0 && s.AutopilotRoute[0] == sys.Id)
            s.AutopilotRoute.RemoveAt(0);
        if (s.AutopilotRoute.Count == 0)
            s.AutopilotActive = false;

        var sov = s.ConqueredSystems.GetValueOrDefault(sys.Id);
        s.WarpSites = GenerateSitesForSystem(sys, sov, s.DiscoveredSiteIds);
        var entryGateSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Stargate && w.TargetSystemId == fromSystemId)
                            ?? s.WarpSites[0];
        s.CurrentSiteId = entryGateSite.Id;
        s.CurrentSiteName = entryGateSite.Name;
        s.SitePlanetOffsetX = entryGateSite.SystemX * 3.2f;
        s.SitePlanetOffsetZ = entryGateSite.SystemZ * 3.2f;
        s.Entities = GenerateEntitiesForSite(sys, entryGateSite, sov);
        s.SelectedEntityId = null;
        s.LockedEntityIds.Clear();
        s.Beams.Clear();
        s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = -15f;
        s.ShipYaw = 0f; s.ShipPitch = 0f; s.ShipRoll = 0f;
        s.JumpDestinationLoaded = true;
        EnsureContractsPopulated(s);

        _dirty = true;
    }

    private void CompleteStargateJump(GameState s)
    {
        if (!s.JumpDestinationLoaded)
            LoadJumpDestinationGrid(s, s.JumpTargetSystemId);

        s.JumpProgress = 0f;
        s.JumpGateOffset = 0f;
        s.JumpDestinationLoaded = false;
        s.FlightMode = FlightMode.Idle;
        s.ShipSpeedMs = 0f;
        s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = 2f;
        s.ShipYaw = 0f; s.ShipPitch = 0f; s.ShipRoll = 0f;
        _dirty = true;
    }

    public void DockAtCurrentStation()
    {
        lock (_lock)
        {
            var s = State;
            if (s.InAlienSpace)
        {
            ShowToast("Standard Warp locked inside Xenorift! Burn to the Extraction Conduit.");
            return;
        }
        if (s.FlightMode == FlightMode.Docked) { s.ActiveOverlay = ActiveOverlay.Station; return; }
        if (s.FlightMode is FlightMode.Aligning or FlightMode.Warping or FlightMode.Jumping) return;
            var stationSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station);
            if (stationSite == null)
            {
                ShowToast("No Starport in this system.");
                return;
            }
            if (s.CurrentSiteId == stationSite.Id)
            {
                s.AlignProgress = 0f;
                DockAtStationInternal(s);
            }
            else
            {
                WarpToSiteInternal(s, stationSite, 0f, autoDock: true);
            }
        }
    }

    private void DockAtStationInternal(GameState s)
    {
        var stationSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station);
        if (stationSite != null && (s.CurrentSiteId != stationSite.Id || !s.Entities.Any(e => e.Type == EntityType.Station)))
        {
            var sov = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
            s.CurrentSiteId = stationSite.Id;
            s.CurrentSiteName = stationSite.Name;
            s.SitePlanetOffsetX = stationSite.SystemX * 3.2f;
            s.SitePlanetOffsetZ = stationSite.SystemZ * 3.2f;
            s.Entities = GenerateEntitiesForSite(s.CurrentSystem, stationSite, sov);
        }

        s.FlightMode = FlightMode.Docked;
        s.IsInCitadelTether = false;
        s.ShipSpeedMs = 0f;
        s.AlignProgress = 0f;
        s.WarpProgress = 0f;
        s.Shield = s.MaxShield;
        s.Armor = s.MaxArmor;
        s.Hull = s.MaxHull;
        s.Capacitor = s.MaxCapacitor;
        s.LockedEntityIds.Clear();
        s.Beams.Clear();
        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) &&
                d.Category is ModuleCategory.MiningLaser or ModuleCategory.StripMiner or ModuleCategory.Turret or ModuleCategory.Missile)
            {
                m.Active = false;
                m.CycleProgress = 0f;
            }
        }
        s.ActiveOverlay = ActiveOverlay.Station;

        // Auto-transfer cargo hold to station hangar
        int transferred = 0;
        foreach (var kv in s.OreHold) { s.HangarOres[kv.Key] = s.HangarOres.GetValueOrDefault(kv.Key, 0) + kv.Value; transferred += kv.Value; }
        foreach (var kv in s.MoonHold) { s.HangarMoonOres[kv.Key] = s.HangarMoonOres.GetValueOrDefault(kv.Key, 0) + kv.Value; transferred += kv.Value; }
        foreach (var kv in s.LootHold) { s.HangarLoot[kv.Key] = s.HangarLoot.GetValueOrDefault(kv.Key, 0) + kv.Value; transferred += kv.Value; }
        foreach (var kv in s.MineralHold) { s.HangarMinerals[kv.Key] = s.HangarMinerals.GetValueOrDefault(kv.Key, 0) + kv.Value; transferred += kv.Value; }
        s.OreHold.Clear();
        s.MineralHold.Clear();
        SaveCurrentStationHangar(s);
        s.MoonHold.Clear();
        s.LootHold.Clear();

        AutoInsureOwnedShipsInternal(s);

        AppendLog(transferred > 0
            ? $"Docked at {s.CurrentSystem.StationName}. Stored {transferred:N0} items in Hangar."
            : $"Docked at {s.CurrentSystem.StationName}. Ship repaired.", 0xFF22C55E);
        _dirty = true;
        _saveManager.Save(s);
    }

    public void Undock()
    {
        lock (_lock) { UndockInternal(State); }
    }

    private void UndockInternal(GameState s)
    {
        if (s.FlightMode != FlightMode.Docked)
        {
            if (s.ActiveOverlay == ActiveOverlay.Station)
                s.ActiveOverlay = ActiveOverlay.None;
            return;
        }

        var stationSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station);
        if (stationSite != null && (s.CurrentSiteId != stationSite.Id || !s.Entities.Any(e => e.Type == EntityType.Station)))
        {
            var sov = s.ConqueredSystems.GetValueOrDefault(s.CurrentSystemId);
            s.CurrentSiteId = stationSite.Id;
            s.CurrentSiteName = stationSite.Name;
            s.SitePlanetOffsetX = stationSite.SystemX * 3.2f;
            s.SitePlanetOffsetZ = stationSite.SystemZ * 3.2f;
            s.Entities = GenerateEntitiesForSite(s.CurrentSystem, stationSite, sov);
        }

        var citadel = s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
        float spawnZ = citadel != null ? citadel.Z + 60f : 42f;

        s.FlightMode = FlightMode.Idle;
        s.ActiveOverlay = ActiveOverlay.None;
        s.ShipX = 0f;
        s.ShipY = 0f;
        s.ShipZ = spawnZ;
        s.ShipYaw = 0f;
        s.ShipPitch = 0f;
        s.ShipRoll = 0f;
        s.ShipSpeedMs = s.ActiveShip.ShipClass == ShipClass.Hauler ? 0f : 24f;
        s.IsInCitadelTether = citadel != null;
        s.SelectedEntityId = citadel?.Id;
        s.DronesDeployed = s.ActiveShip.DroneBandwidth > 0;
        s.WingmanRunStartCredits = s.Credits;
        if (s.WingmanHired)
        {
            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Undocked and synced on your wing. I've got your six — let's make some credits.", 0xFF22C55E);
        }

        foreach (var m in s.Modules)
        {
            if (GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var def) &&
                (def.Category is ModuleCategory.ShieldBooster or ModuleCategory.ArmorRepairer
                    or ModuleCategory.CapBattery or ModuleCategory.AutoLoot
                    or ModuleCategory.SectorClaimLink or ModuleCategory.EccmArray))
            {
                m.Active = true;
                m.CycleProgress = 0f;
            }
        }
    }

    public void SetHomeCitadel()
    {
        lock (_lock)
        {
            if (State.HomeCitadelSystemId == State.CurrentSystemId)
            {
                ShowToast($"{State.CurrentSystem.StationName} is already your Home Hub.");
                return;
            }
            State.HomeCitadelSystemId = State.CurrentSystemId;
            ShowToast($"Home Hub set to {State.CurrentSystem.StationName}");
            AppendLog($"Home Hub relocated to {State.CurrentSystem.StationName}.", 0xFF22C55E);
            _dirty = true;
            _saveManager.Save(State);
        }
    }

    // ===================== HULL INSURANCE, MODULE VAULT, LOGIN & PROFILES =====================

    public long GetInsuranceCost(string? shipId = null)
    {
        var id = shipId ?? State.ActiveShipId;
        if (State.GameplayMode == GameplayMode.Easy || id == "corvette_drifter" || !GameCatalog.ShipById.TryGetValue(id, out var ship)) return 0L;
        long baseCost = Math.Max(25_000L, (long)Math.Round(ship.Price * 0.18));
        return (long)(baseCost * State.ReplacementCostMultiplier);
    }

    public bool IsShipInsured(string? shipId = null)
    {
        var id = shipId ?? State.ActiveShipId;
        return id == "corvette_drifter" || State.InsuredShipIds.Contains(id);
    }

    public void ToggleAutoInsureShips()
    {
        lock (_lock)
        {
            State.AutoInsureShips = !State.AutoInsureShips;
            AppendLog(State.AutoInsureShips ? "Auto-Insurance enabled for all ships." : "Auto-Insurance disabled.", 0xFF22C55E);
            ShowToast(State.AutoInsureShips ? "Auto-Insure Ships: ON" : "Auto-Insure Ships: OFF");
            if (State.AutoInsureShips)
                AutoInsureOwnedShipsInternal(State);
            _dirty = true;
            _saveManager.Save(State);
        }
    }

    private void AutoInsureOwnedShipsInternal(GameState s)
    {
        if (!s.AutoInsureShips) return;
        int count = 0;
        long totalCost = 0L;
        var ordered = s.OwnedShipIds
            .OrderByDescending(id => id == s.ActiveShipId)
            .ToList();
        foreach (var id in ordered)
        {
            if (id == "corvette_drifter" || s.InsuredShipIds.Contains(id)) continue;
            if (!GameCatalog.ShipById.ContainsKey(id)) continue;
            long cost = GetInsuranceCost(id);
            if (s.Credits >= cost)
            {
                s.Credits -= cost;
                s.InsuredShipIds.Add(id);
                totalCost += cost;
                count++;
            }
        }
        if (count > 0)
        {
            AppendLog($"Auto-Insured {count} ship(s) for {FormatCr(totalCost)}.", 0xFF22C55E);
        }
    }

    public void InsureAllShips()
    {
        lock (_lock)
        {
            var s = State;
            int count = 0;
            long totalCost = 0L;
            foreach (var id in s.OwnedShipIds)
            {
                if (id == "corvette_drifter" || s.InsuredShipIds.Contains(id)) continue;
                if (GameCatalog.ShipById.TryGetValue(id, out var ship))
                {
                    long cost = GetInsuranceCost(id);
                    if (s.Credits >= cost)
                    {
                        s.Credits -= cost;
                        s.InsuredShipIds.Add(id);
                        totalCost += cost;
                        count++;
                    }
                }
            }
            if (count > 0)
            {
                AppendLog($"Insured {count} ship(s) for {FormatCr(totalCost)}.", 0xFF22C55E);
                ShowToast($"Insured {count} ship(s)!");
                _dirty = true;
                _saveManager.Save(s);
            }
            else
            {
                ShowToast("No uninsured ships could be insured.");
            }
        }
    }

    public void PayRegionalBounty()
    {
        lock (_lock)
        {
            var s = State;
            string reg = s.CurrentSystem.Region;
            int st = s.GetRegionStanding(reg);
            if (st >= 0) { ShowToast($"No active bounty in {reg} (Standing: {st:+0;-0;0})."); return; }
            long cost = s.GetRegionalBountyCost(reg);
            if (s.Credits < cost) { ShowToast($"Need {FormatCr(cost)} to clear your {reg} bounty."); return; }
            s.Credits -= cost;
            s.RegionStandings[reg] = 0;
            _warnedPoliceRegion = null;
            _escalatedPoliceSiteId = null;
            AppendLog($"[LOCAL] AEGIS Police: Bounty of {FormatCr(cost)} paid in {reg}. Your regional standing has been reset to 0.", 0xFF22C55E);
            ShowToast($"Bounty paid! {reg} standing reset to 0.");
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    private void ConfigureWarpIn(GameState s, SpaceEntity e, float goalX, float goalY, float goalZ, float duration = 2.0f)
    {
        float ang = (float)_rng.NextDouble() * MathF.PI * 2f;
        float dist = 165f + (float)_rng.NextDouble() * 35f;
        e.WarpStartX = goalX + MathF.Cos(ang) * dist;
        e.WarpStartY = goalY + ((float)_rng.NextDouble() - 0.5f) * 16f;
        e.WarpStartZ = goalZ + MathF.Sin(ang) * dist;
        e.X = e.WarpStartX;
        e.Y = e.WarpStartY;
        e.Z = e.WarpStartZ;
        e.TrafficGoalX = goalX;
        e.TrafficGoalY = goalY;
        e.TrafficGoalZ = goalZ;
        e.HeadingYaw = MathF.Atan2(goalX - e.WarpStartX, goalZ - e.WarpStartZ);
        e.AiState = 4; // WarpingIn
        e.AiTimer = 0f;
        e.WarpDuration = duration;
        e.WarpVisualProgress = 0.01f;
        s.NpcWarpInSfxCounter++;
    }

    private void RecordFriendlyCrime(GameState s, bool killed)
    {
        string reg = s.CurrentSystem.Region;
        int prev = s.GetRegionStanding(reg);
        int delta = killed ? -2 : -1;
        int next = Math.Clamp(prev + delta, -5, 5);
        // In any policed space (High-Sec or Low-Sec, >= 0.1), any criminal act immediately flags criminal standing (<= -1) for instant AEGIS response
        if (s.CurrentSystem.Security >= 0.1 && next >= 0)
            next = -1;
        s.RegionStandings[reg] = next;
        AppendLog($"[LOCAL] AEGIS Police: CRIMINAL ACT in {reg}! Standing {prev:+0;-0;0} -> {next:+0;-0;0}.", 0xFFEF4444);

        // Police respond anywhere in High-Sec or Low-Sec, NEVER in Void-Sec (<= 0.0)
        if (s.CurrentSystem.Security >= 0.1)
        {
            SpawnPoliceResponse(s, forceImmediate: true);
        }
        _dirty = true;
    }

    private SpaceEntity CreatePoliceShip(string id, string name, string role, float x, float y, float z)
    {
        return role switch
        {
            "INTERCEPTOR" => new SpaceEntity
            {
                Id = id, Name = name, Type = EntityType.PirateRat, IsPolice = true, PoliceRole = "INTERCEPTOR",
                X = x, Y = y, Z = z, Radius = 0.85f,
                Shield = 450f, MaxShield = 450f, Armor = 320f, MaxArmor = 320f, Hull = 250f, MaxHull = 250f,
                Dps = 28f, ScramStrength = 4
            },
            "BATTLECRUISER" => new SpaceEntity
            {
                Id = id, Name = name, Type = EntityType.PirateRat, IsPolice = true, PoliceRole = "BATTLECRUISER",
                X = x, Y = y, Z = z, Radius = 2.1f,
                Shield = 6500f, MaxShield = 6500f, Armor = 5200f, MaxArmor = 5200f, Hull = 4000f, MaxHull = 4000f,
                Dps = 140f, ScramStrength = 0
            },
            "DREADNOUGHT" => new SpaceEntity
            {
                Id = id, Name = name, Type = EntityType.PirateRat, IsPolice = true, PoliceRole = "DREADNOUGHT",
                IsDreadnought = true, X = x, Y = y, Z = z, Radius = 4.6f,
                Shield = 180_000f, MaxShield = 180_000f, Armor = 180_000f, MaxArmor = 180_000f, Hull = 140_000f, MaxHull = 140_000f,
                Dps = 999_999f, ScramStrength = 8
            },
            _ => new SpaceEntity // Slow GUNNER
            {
                Id = id, Name = name, Type = EntityType.PirateRat, IsPolice = true, PoliceRole = "GUNNER",
                X = x, Y = y, Z = z, Radius = 1.4f,
                Shield = 1800f, MaxShield = 1800f, Armor = 1400f, MaxArmor = 1400f, Hull = 1100f, MaxHull = 1100f,
                Dps = 65f, ScramStrength = 0
            }
        };
    }

    private void SpawnPoliceResponse(GameState s, bool forceImmediate = false)
    {
        // NO POLICE AT ALL EVER in Void-Sec (<= 0.0)
        if (s.CurrentSystem.Security <= 0.0) return;

        int st = s.GetRegionStanding();
        if (!forceImmediate)
        {
            if (st >= 1) return;
            if (st == 0)
            {
                AppendLog($"[LOCAL] AEGIS Police: Final warning, pilot. Your standing in {s.CurrentSystem.Region} is 0 — stand down!", 0xFFFAAD3F);
                return;
            }
        }

        string tag = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();
        if (st <= -5)
        {
            if (!s.Entities.Any(e => e.IsPolice && e.PoliceRole == "DREADNOUGHT"))
            {
                var dread = CreatePoliceShip($"pol_dread_{tag}", "AEGIS Executioner Dreadnought", "DREADNOUGHT", s.ShipX + 12f, 0f, s.ShipZ - 14f);
                ConfigureWarpIn(s, dread, s.ShipX + 12f, 0f, s.ShipZ - 14f, 1.8f);
                s.Entities.Add(dread);
                AppendLog("[LOCAL] AEGIS Executioner Dreadnought: Standing -5 KILL-ON-SIGHT warrant! Warping in — executing immediately!", 0xFFEF4444);
            }
            return;
        }

        // -2 and below: deploy Warp Disruption Bubble (can still burn out)
        if (st <= -2 && !s.Entities.Any(e => e.Type == EntityType.WarpBubble))
        {
            s.Entities.Add(new SpaceEntity
            {
                Id = $"pol_bubble_{tag}", Name = "AEGIS Interdiction Bubble", Type = EntityType.WarpBubble,
                X = s.ShipX, Y = s.ShipY, Z = s.ShipZ, Radius = 14f
            });
        }

        // Slow Police Gunners (all warp in!)
        int existingGunners = s.Entities.Count(e => e.IsPolice && e.PoliceRole == "GUNNER");
        for (int i = existingGunners; i < 2; i++)
        {
            float gx = s.ShipX + (i == 0 ? -10f : 10f);
            float gz = s.ShipZ - 12f;
            var gun = CreatePoliceShip($"pol_gun_{tag}_{i}", $"AEGIS Police Gunner {i + 1}", "GUNNER", gx, 1f, gz);
            ConfigureWarpIn(s, gun, gx, 1f, gz, 1.6f + i * 0.25f);
            s.Entities.Add(gun);
        }

        // High-Sec immediate response includes 1 fast Interceptor; -3: 1 fast Interceptor; -4: 2 fast Interceptors + Battlecruisers
        int wantInterceptors = st <= -4 ? 2 : ((st == -3 || forceImmediate) ? 1 : 0);
        int existingInt = s.Entities.Count(e => e.IsPolice && e.PoliceRole == "INTERCEPTOR");
        for (int i = existingInt; i < wantInterceptors; i++)
        {
            float ix = s.ShipX + (i == 0 ? -7f : 7f);
            float iz = s.ShipZ - 8f;
            var inter = CreatePoliceShip($"pol_int_{tag}_{i}", $"AEGIS Police Interceptor {i + 1}", "INTERCEPTOR", ix, -0.5f, iz);
            ConfigureWarpIn(s, inter, ix, -0.5f, iz, 1.3f + i * 0.2f);
            s.Entities.Add(inter);
        }

        if (st <= -4)
        {
            int existingBc = s.Entities.Count(e => e.IsPolice && e.PoliceRole == "BATTLECRUISER");
            for (int i = existingBc; i < 2; i++)
            {
                float bx = s.ShipX + (i == 0 ? -14f : 14f);
                float bz = s.ShipZ - 16f;
                var bc = CreatePoliceShip($"pol_bc_{tag}_{i}", $"AEGIS Police Battlecruiser {i + 1}", "BATTLECRUISER", bx, 1.5f, bz);
                ConfigureWarpIn(s, bc, bx, 1.5f, bz, 2.0f + i * 0.25f);
                s.Entities.Add(bc);
            }
        }

        AppendLog($"[LOCAL] AEGIS Police: Standing {st} in {s.CurrentSystem.Region} — Police response wing warping in NOW!", 0xFFEF4444);
    }

    public void BuyShipInsurance(string? shipId = null)
    {
        lock (_lock)
        {
            var s = State;
            var id = shipId ?? s.ActiveShipId;
            if (!s.OwnedShipIds.Contains(id) || !GameCatalog.ShipById.TryGetValue(id, out var ship)) return;
            if (id == "corvette_drifter") { ShowToast("Drifter Mk I is a free station ship — no insurance needed."); return; }
            if (s.InsuredShipIds.Contains(id)) { ShowToast($"{ship.Name} is already insured."); return; }
            long cost = GetInsuranceCost(id);
            if (s.Credits < cost) { ShowToast($"Need {FormatCr(cost)} for hull insurance."); return; }
            s.Credits -= cost;
            s.InsuredShipIds.Add(id);
            AppendLog($"Hull Insurance purchased for {ship.Name} ({FormatCr(cost)}).", 0xFF22C55E);
            ShowToast($"Insured {ship.Name}!");
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    public long EstimateSovIncomePerHour(GameState? state = null)
    {
        var s = state ?? State;
        double sovMult = 1.0 + (s.SkillLevels.GetValueOrDefault(SkillType.Sovereignty, 1) - 1) * 0.15;
        long totalPerHr = 0L;
        foreach (var conq in s.ConqueredSystems.Values)
        {
            long basePerMin = 3_000L + (conq.HasOutpost ? 4_500L : 0L) +
                              (conq.OreUpgradeLevel + conq.AnomalyUpgradeLevel + conq.DefenseLevel) * 2_000L;
            totalPerHr += (long)(basePerMin * 60.0 * sovMult);
        }
        return totalPerHr;
    }

    public List<SaveManager.LocalProfileSummary> GetLocalProfiles() => _saveManager.ListLocalProfiles();

    public void LaunchFromLoginScreen()
    {
        lock (_lock)
        {
            State.ShowLoginScreen = false;
            CheckDailyLoginBonusLocked(State);
            CheckReturningPlayerRewardsLocked(State);
        }
    }

    public void SelectAndLoadProfile(string profileId)
    {
        lock (_lock)
        {
            var clean = SaveManager.SanitizeProfileId(profileId);
            var settings = _saveManager.LoadSettings();
            settings.SyncProfileId = clean;
            _saveManager.SaveSettings(settings);

            var loaded = _saveManager.Load(clean);
            bool isFresh = loaded == null;
            var baseState = loaded ?? new GameState
            {
                Credits = 5_000L,
                CurrentSystemId = "helios_prime",
                HomeCitadelSystemId = "helios_prime",
                ActiveShipId = "corvette_drifter",
                Settings = settings
            };
            State = HydrateShipAndSystem(baseState, warpToBeltOnFreshStart: isFresh);
            State.Settings.SyncProfileId = clean;
            if (!isFresh)
                ProcessOfflineProgress(State, isResumeFromOffline: true);
            State.ShowLoginScreen = false;
            CheckDailyLoginBonusLocked(State);
            CheckReturningPlayerRewardsLocked(State);
            _saveManager.Save(State);
            ShowToast($"Loaded pilot profile '{clean}'");
        }
        if (_persistToDisk && State.Settings.AutoSyncEnabled && !string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl))
            SyncOnStartup();
    }

    public void CreateNewProfile(string rawProfileName)
    {
        var clean = SaveManager.SanitizeProfileId(rawProfileName);
        if (string.IsNullOrWhiteSpace(clean)) return;
        lock (_lock)
        {
            var settings = _saveManager.LoadSettings();
            settings.SyncProfileId = clean;
            _saveManager.SaveSettings(settings);
            var baseState = new GameState
            {
                Credits = 5_000L,
                CurrentSystemId = "helios_prime",
                HomeCitadelSystemId = "helios_prime",
                ActiveShipId = "corvette_drifter",
                Settings = settings
            };
            State = HydrateShipAndSystem(baseState, warpToBeltOnFreshStart: true);
            State.ShowLoginScreen = false;
            CheckDailyLoginBonusLocked(State);
            CheckReturningPlayerRewardsLocked(State);
            AppendLog($"Created new pilot profile '{clean}' in Helios Prime.", 0xFF38BDF8);
            _saveManager.Save(State);
            ShowToast($"Started new profile '{clean}'!");
        }
    }

    public bool DeleteProfile(string profileId)
    {
        var clean = SaveManager.SanitizeProfileId(profileId);
        lock (_lock)
        {
            bool wasActive = string.Equals(State.Settings.SyncProfileId, clean, StringComparison.OrdinalIgnoreCase);
            bool wasOnLogin = State.ShowLoginScreen;
            bool deleted = _saveManager.DeleteProfile(clean);
            if (!deleted) return false;

            if (wasActive)
            {
                var remaining = _saveManager.ListLocalProfiles();
                var next = remaining.FirstOrDefault(p => !string.Equals(p.ProfileId, clean, StringComparison.OrdinalIgnoreCase));
                var settings = _saveManager.LoadSettings();

                if (next != null)
                {
                    settings.SyncProfileId = next.ProfileId;
                    _saveManager.SaveSettings(settings);

                    var loaded = _saveManager.Load(next.ProfileId);
                    bool isFresh = loaded == null;
                    var baseState = loaded ?? new GameState
                    {
                        Credits = 5_000L,
                        CurrentSystemId = "helios_prime",
                        HomeCitadelSystemId = "helios_prime",
                        ActiveShipId = "corvette_drifter",
                        Settings = settings
                    };
                    State = HydrateShipAndSystem(baseState, warpToBeltOnFreshStart: isFresh);
                    State.Settings.SyncProfileId = next.ProfileId;
                    State.ShowLoginScreen = wasOnLogin;
                }
                else
                {
                    settings.SyncProfileId = "";
                    _saveManager.SaveSettings(settings);
                    State.Settings.SyncProfileId = "";
                    State.ShowLoginScreen = true;
                }
            }

            ShowToast($"Deleted pilot profile '{clean}'");
            return true;
        }
    }

    public void CheckDailyLoginBonus()
    {
        lock (_lock) { CheckDailyLoginBonusLocked(State); }
    }

    private void CheckDailyLoginBonusLocked(GameState s)
    {
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        if (s.LastLoginBonusDate == today || s.PendingLoginBonus != null) return;

        var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
        int nextDay = s.LastLoginBonusDate == yesterday ? (s.LoginStreakDays + 1) : 1;
        long creditsReward = nextDay == 1 ? 5_000_000L : (nextDay - 1) * 1_000_000L;
        int cycleDay = ((nextDay - 1) % 7) + 1;

        var offer = cycleDay switch
        {
            1 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Ferrite] = 8_000, [MineralType.Pyroclite] = 2_000 },
                LootReward = new() { [LootItemType.SalvageAlloy] = 2 },
                Summary = nextDay == 1
                    ? "FIRST LOGIN WELCOME BONUS: +5.00M Cr & fully insured starter ships! Log in tomorrow for +1.00M Cr — growing +1.00M Cr every consecutive day!"
                    : $"Day {nextDay} Supply Drop: +{FormatCr(creditsReward)} & core minerals (grows +1.00M Cr every consecutive day!)."
            },
            2 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Ferrite] = 15_000, [MineralType.Pyroclite] = 4_000 },
                LootReward = new() { [LootItemType.OpticalCircuit] = 2 },
                Summary = $"Day {nextDay} Supply Drop: +{FormatCr(creditsReward)} & Optical Circuits."
            },
            3 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Ferrite] = 25_000, [MineralType.Corundum] = 3_000 },
                LootReward = new() { [LootItemType.AncientCore] = 1 },
                Summary = $"Day {nextDay} Reserve Drop: +{FormatCr(creditsReward)} & Ancient Relic Core."
            },
            4 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Ferrite] = 40_000, [MineralType.Cryolite] = 1_200 },
                LootReward = new() { [LootItemType.AncientCore] = 2 },
                Summary = $"Day {nextDay} Heavy Cache: +{FormatCr(creditsReward)} & Cryolite stockpile."
            },
            5 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Nebulite] = 500 },
                LootReward = new() { [LootItemType.FactionDatacore] = 1 },
                Summary = $"Day {nextDay} Vanguard Crate: +{FormatCr(creditsReward)} & Faction Datacore."
            },
            6 => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Aetherium] = 250 },
                LootReward = new() { [LootItemType.CovertChip] = 1 },
                Summary = $"Day {nextDay} Apex Crate: +{FormatCr(creditsReward)} & Covert Nexus Chip."
            },
            _ => new LoginBonusOffer
            {
                DayStreak = nextDay, CreditsReward = creditsReward,
                MineralsReward = new() { [MineralType.Astralite] = 150 },
                LootReward = new() { [LootItemType.XenoCore] = 1 },
                GrantsFreeInsurance = true,
                Summary = $"Day {nextDay} Grand Supply Drop: +{FormatCr(creditsReward)}, XenoCore & FREE Hull Insurance!"
            }
        };
        s.PendingLoginBonus = offer;
    }

    public void ClaimDailyLoginBonus()
    {
        lock (_lock)
        {
            var s = State;
            var offer = s.PendingLoginBonus;
            if (offer == null) return;
            s.Credits += offer.CreditsReward;
            s.Wealth.SessionEarnedCr += offer.CreditsReward;
            foreach (var kv in offer.MineralsReward)
                s.HangarMinerals[kv.Key] = s.HangarMinerals.GetValueOrDefault(kv.Key, 0) + kv.Value;
            foreach (var kv in offer.LootReward)
                s.HangarLoot[kv.Key] = s.HangarLoot.GetValueOrDefault(kv.Key, 0) + kv.Value;
            if (offer.GrantsFreeInsurance && s.ActiveShipId != "corvette_drifter")
                s.InsuredShipIds.Add(s.ActiveShipId);

            var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
            var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
            s.LoginStreakDays = s.LastLoginBonusDate == yesterday ? (s.LoginStreakDays + 1) : offer.DayStreak;
            s.LastLoginBonusDate = today;
            s.PendingLoginBonus = null;
            AppendLog($"DAILY SUPPLY CLAIMED (Day {offer.DayStreak}): +{FormatCr(offer.CreditsReward)} & supplies deposited to Hangar!", 0xFF22C55E);
            ShowToast($"Claimed Day {offer.DayStreak} Login Bonus (+{FormatCr(offer.CreditsReward)})!");
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    private void CheckReturningPlayerRewardsLocked(GameState s)
    {
        if (!_persistToDisk) return;
        var grants = ReturningPlayerRewards.DetectUnclaimedRewards(s.ClaimedVeteranRewardIds);
        if (grants.Count == 0) return;

        var notice = s.PendingVeteranReward ?? new ReturningPlayerRewardNotice();
        foreach (var g in grants)
        {
            if (!s.ClaimedVeteranRewardIds.Add(g.SourceGameId)) continue;
            if (!notice.SourceGameNames.Contains(g.SourceGameName))
                notice.SourceGameNames.Add(g.SourceGameName);
            if (g.CreditsReward > 0L)
            {
                s.Credits += g.CreditsReward;
                s.Wealth.SessionEarnedCr += g.CreditsReward;
                notice.TotalCreditsReward += g.CreditsReward;
            }
            foreach (var modId in g.ModuleIds)
            {
                if (GameCatalog.ModuleById.ContainsKey(modId))
                {
                    s.OwnedModuleIds.Add(modId);
                    notice.ModuleIds.Add(modId);
                }
            }
            notice.Notes.Add($"{g.SourceGameName}: {g.Note}");
            var modSummary = g.ModuleIds
                .Select(id => GameCatalog.ModuleById.TryGetValue(id, out var d) ? d.Name : id)
                .ToList();
            string rewardText = string.Join(" + ", new[]
            {
                modSummary.Count > 0 ? string.Join(", ", modSummary) : "",
                g.CreditsReward > 0L ? $"+{FormatCr(g.CreditsReward)}" : ""
            }.Where(x => !string.IsNullOrEmpty(x)));
            AppendLog($"THANK YOU for playing {g.SourceGameName}! Returning player gift: {rewardText}.", 0xFFFAAD3F);
        }

        if (notice.SourceGameNames.Count > 0)
        {
            s.PendingVeteranReward = notice;
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    public void DismissVeteranReward()
    {
        lock (_lock)
        {
            State.PendingVeteranReward = null;
        }
    }

    // ===================== ALIEN SPACE (XENORIFT MODE) =====================

    public bool HasRiftDriveFitted(GameState? state = null) =>
        (state ?? State).Modules.Any(m => GameCatalog.ModuleById.TryGetValue(m.ModuleId, out var d) && d.Category == ModuleCategory.RiftDrive);

    public void RequestEnterAlienSpace()
    {
        lock (_lock)
        {
            var s = State;
            if (s.InAlienSpace) { ShowToast("Already inside Alien Xenorift!"); return; }
            if (!HasRiftDriveFitted(s)) { ShowToast("Fit a Xenorift Dimensional Drive in a Mid slot first."); return; }
            if (s.FlightMode is FlightMode.Warping or FlightMode.Jumping) { ShowToast("Finish warp/jump transit first."); return; }
            s.ShowAlienWarningModal = true;
        }
    }

    public void CancelEnterAlienSpace()
    {
        lock (_lock) { State.ShowAlienWarningModal = false; }
    }

    public void ConfirmEnterAlienSpace()
    {
        lock (_lock)
        {
            var s = State;
            if (!HasRiftDriveFitted(s)) { s.ShowAlienWarningModal = false; ShowToast("No Xenorift Drive fitted."); return; }
            if (s.FlightMode == FlightMode.Docked)
                UndockInternal(s);

            s.ReturnSystemId = s.CurrentSystemId;
            s.ReturnSiteId = s.CurrentSiteId;
            s.ShowAlienWarningModal = false;
            s.InAlienSpace = true;
            s.AlienWaveNumber = 1;
            s.IsInCitadelTether = false;
            s.GateCloakRemainingSec = 0f;
            s.AutopilotActive = false;
            s.LockedEntityIds.Clear();
            s.SelectedEntityId = null;
            s.Beams.Clear();

            var list = new List<SpaceEntity>();
            var r = new Random();
            for (int i = 0; i < 10; i++)
            {
                float arc = (i / 10f) * MathF.PI * 2f;
                float rad = 11f + (float)r.NextDouble() * 14f;
                var info = ResourceCatalog.Ore(OreType.Mercoxium);
                int units = 2200 + r.Next(1800);
                list.Add(new SpaceEntity
                {
                    Id = $"xeno_rock_{i}",
                    Name = "Xenocrystal Cluster",
                    Type = EntityType.Asteroid,
                    X = MathF.Cos(arc) * rad,
                    Y = ((float)r.NextDouble() - 0.5f) * 5f,
                    Z = MathF.Sin(arc) * rad - 8f,
                    Radius = 2.2f + (float)r.NextDouble() * 1.4f,
                    OreType = OreType.Mercoxium,
                    RemainingUnits = units,
                    MaxUnits = units,
                    Seed = (float)(r.NextDouble() * 100.0)
                });
            }
            list.Add(new SpaceEntity
            {
                Id = "rift_exit_conduit",
                Name = "Xenorift Extraction Conduit",
                Type = EntityType.RiftExit,
                X = 0f, Y = 0f, Z = -34f,
                Radius = 4.2f
            });
            s.Entities = list;
            s.CurrentSiteName = "UNSTABLE XENORIFT SECTOR";
            s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = 14f;
            s.ShipYaw = MathF.PI;
            s.FlightMode = FlightMode.Idle;
            s.ShipSpeedMs = 45f;
            _beltRatRespawnTimer = 24f;
            SpawnAlienWave(s, 1);
            DeduplicateFleetHullShapes(s.Entities);

            AppendLog("XENORIFT BREACHED! Massive rewards ahead — DO NOT GO AFK OR YOU WILL DIE!", 0xFFEF4444);
            ShowToast("Entered Alien Space! Keep moving & watch shields!");
        }
    }

    public void ExitAlienSpace()
    {
        lock (_lock)
        {
            if (State.InAlienSpace) ExitAlienSpaceInternal(State);
        }
    }

    private void ExitAlienSpaceInternal(GameState s)
    {
        string retSys = (!string.IsNullOrWhiteSpace(s.ReturnSystemId) && GalaxyMap.SystemById.ContainsKey(s.ReturnSystemId))
            ? s.ReturnSystemId! : s.CurrentSystemId;
        s.InAlienSpace = false;
        s.AlienWaveNumber = 0;
        s.CurrentSystemId = retSys;
        var sov = s.ConqueredSystems.GetValueOrDefault(retSys);
        s.WarpSites = GenerateSitesForSystem(s.CurrentSystem, sov, s.DiscoveredSiteIds);
        var site = (!string.IsNullOrWhiteSpace(s.ReturnSiteId) ? s.WarpSites.FirstOrDefault(w => w.Id == s.ReturnSiteId) : null)
                   ?? s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station)
                   ?? s.WarpSites[0];
        s.ReturnSystemId = null;
        s.ReturnSiteId = null;
        s.CurrentSiteId = site.Id;
        s.CurrentSiteName = site.Name;
        s.Entities = GenerateEntitiesForSite(s.CurrentSystem, site, sov);
        s.LockedEntityIds.Clear();
        s.SelectedEntityId = null;
        s.Beams.Clear();
        s.ShipX = 0f; s.ShipY = 0f; s.ShipZ = 6f;
        s.FlightMode = FlightMode.Idle;
        if (site.Type == WarpSiteType.Station)
            DockAtStationInternal(s);
        else
            AppendLog($"Extracted safely from Xenorift to {s.CurrentSystem.Name} ({site.Name}).", 0xFF22C55E);
        ShowToast("Extracted from Alien Space!");
        _dirty = true;
    }

    private void SpawnAlienWave(GameState s, int wave)
    {
        int count = Math.Min(5, 1 + (wave + 1) / 2);
        float scale = 1f + (wave - 1) * 0.30f;
        for (int i = 0; i < count; i++)
        {
            float ang = (i / (float)count) * MathF.PI * 2f + wave * 0.4f;
            float rad = 18f + (i % 2) * 5f;
            bool heavy = i == 0 && wave >= 2;
            s.Entities.Add(new SpaceEntity
            {
                Id = $"xeno_w{wave}_{i}_{Guid.NewGuid():N}"[..16],
                Name = heavy ? $"Xenorift Leviathan W{wave}" : $"Xeno Voidstalker W{wave}",
                Type = EntityType.PirateRat,
                IsAlien = true,
                ShipShapeId = 9,
                X = s.ShipX + MathF.Cos(ang) * rad,
                Y = ((float)_rng.NextDouble() - 0.5f) * 4f,
                Z = s.ShipZ + MathF.Sin(ang) * rad,
                Radius = heavy ? 2.6f : 1.7f,
                Shield = (heavy ? 2_200f : 950f) * scale,
                MaxShield = (heavy ? 2_200f : 950f) * scale,
                Armor = (heavy ? 1_900f : 800f) * scale,
                MaxArmor = (heavy ? 1_900f : 800f) * scale,
                Hull = (heavy ? 1_600f : 700f) * scale,
                MaxHull = (heavy ? 1_600f : 700f) * scale,
                Dps = (heavy ? 155f : 72f) * scale,
                AttackRangeKm = 32f,
                BountyCr = (long)((heavy ? 950_000L : 320_000L) * scale),
                SpeedMs = heavy ? 195f : 275f,
                ScramStrength = wave >= 3 && i == 0 ? 2 : 0
            });
        }
        AppendLog($"XENORIFT WAVE {wave}: {count} Alien hostiles converging!", 0xFFEF4444);
    }

    public void SetAutopilotDestination(string targetSystemId)
    {
        lock (_lock)
        {
            var s = State;
            var route = GalaxyMap.FindRoute(s.CurrentSystemId, targetSystemId);
            s.AutopilotRoute = route;
            s.AutopilotActive = route.Count > 0;
            if (route.Count > 0)
            {
                if (s.InAlienSpace)
        {
            ShowToast("Standard Warp locked inside Xenorift! Burn to the Extraction Conduit.");
            return;
        }
        if (s.FlightMode == FlightMode.Docked) UndockInternal(s);
                s.ActiveOverlay = ActiveOverlay.None;
            }
        }
    }

    public void CancelAutopilot()
    {
        lock (_lock)
        {
            State.AutopilotActive = false;
            State.AutopilotRoute.Clear();
            ShowToast("Autopilot cancelled.");
        }
    }

    public void RefineAllOres()
    {
        lock (_lock)
        {
            var s = State;
            if (s.HangarOres.Count == 0) { ShowToast("No raw ore in hangar to refine."); return; }
            double eff = 0.62 + (s.SkillLevels.GetValueOrDefault(SkillType.Reprocessing, 1) - 1) * 0.04;
            int batches = 0;
            foreach (var kv in s.HangarOres.ToList())
            {
                var info = ResourceCatalog.Ore(kv.Key);
                double factor = (kv.Value / 100.0) * eff;
                foreach (var y in info.RefineYieldPer100)
                {
                    int gained = (int)(y.Value * factor);
                    if (gained > 0)
                        s.HangarMinerals[y.Key] = s.HangarMinerals.GetValueOrDefault(y.Key, 0) + gained;
                }
                batches += kv.Value;
            }
            s.HangarOres.Clear();
            AdvanceContracts(s, ContractType.RefiningOrder, batches);
            AppendLog($"Refined {batches:N0} units of ore at {eff * 100:0}% efficiency.", 0xFFFAAD3F);
            ShowToast($"Refined {batches:N0} ore into minerals!");
            _dirty = true;
        }
    }

    public static long CalculateSellPayout(long basePrice, int quantity, double marketMultiplier)
    {
        if (quantity <= 0 || basePrice <= 0) return 0L;
        return Math.Max(1L, (long)(basePrice * quantity * marketMultiplier));
    }

    public long SellHangarOre(OreType type, int quantity)
    {
        lock (_lock)
        {
            var s = State;
            int available = s.HangarOres.GetValueOrDefault(type, 0);
            if (available <= 0 || quantity <= 0) return 0L;

            int toSell = Math.Min(quantity, available);
            var info = ResourceCatalog.Ore(type);
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long payout = CalculateSellPayout(info.BasePrice, toSell, mult);

            int remaining = available - toSell;
            if (remaining <= 0) s.HangarOres.Remove(type);
            else s.HangarOres[type] = remaining;

            s.Credits += payout;
            s.Wealth.LifetimeMiningCr += payout;
            s.Wealth.SessionEarnedCr += payout;
            AdvanceContracts(s, ContractType.MarketDelivery, (int)Math.Min(int.MaxValue, Math.Max(1L, payout / 1_000L)));

            AppendLog($"Sold {toSell:N0}x {info.DisplayName} at {mult:0.00}x for {FormatCr(payout)}.", 0xFF22C55E);
            ShowToast($"Sold {toSell:N0}x {info.DisplayName} for {FormatCr(payout)}!");
            _dirty = true;
            return payout;
        }
    }

    public long SellHangarMineral(MineralType type, int quantity)
    {
        lock (_lock)
        {
            var s = State;
            int available = s.HangarMinerals.GetValueOrDefault(type, 0);
            if (available <= 0 || quantity <= 0) return 0L;

            int toSell = Math.Min(quantity, available);
            var info = ResourceCatalog.Mineral(type);
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long payout = CalculateSellPayout(info.BasePrice, toSell, mult);

            int remaining = available - toSell;
            if (remaining <= 0) s.HangarMinerals.Remove(type);
            else s.HangarMinerals[type] = remaining;

            s.Credits += payout;
            s.Wealth.LifetimeMiningCr += payout;
            s.Wealth.SessionEarnedCr += payout;
            AdvanceContracts(s, ContractType.MarketDelivery, (int)Math.Min(int.MaxValue, Math.Max(1L, payout / 1_000L)));

            AppendLog($"Sold {toSell:N0}x {info.DisplayName} at {mult:0.00}x for {FormatCr(payout)}.", 0xFF22C55E);
            ShowToast($"Sold {toSell:N0}x {info.DisplayName} for {FormatCr(payout)}!");
            _dirty = true;
            return payout;
        }
    }

    public long SellHangarMoonOre(MoonOreType type, int quantity)
    {
        lock (_lock)
        {
            var s = State;
            int available = s.HangarMoonOres.GetValueOrDefault(type, 0);
            if (available <= 0 || quantity <= 0) return 0L;

            int toSell = Math.Min(quantity, available);
            var info = ResourceCatalog.MoonOre(type);
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long payout = CalculateSellPayout(info.BasePrice, toSell, mult);

            int remaining = available - toSell;
            if (remaining <= 0) s.HangarMoonOres.Remove(type);
            else s.HangarMoonOres[type] = remaining;

            s.Credits += payout;
            s.Wealth.LifetimeMoonCr += payout;
            s.Wealth.SessionEarnedCr += payout;

            AppendLog($"Sold {toSell:N0}x {info.DisplayName} (Moon) at {mult:0.00}x for {FormatCr(payout)}.", 0xFF22C55E);
            ShowToast($"Sold {toSell:N0}x {info.DisplayName} for {FormatCr(payout)}!");
            _dirty = true;
            return payout;
        }
    }

    public void SetGameplayMode(GameplayMode mode)
    {
        lock (_lock)
        {
            State.GameplayMode = mode;
            State.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _dirty = false;
            _syncDirty = true;
            _saveManager.Save(State);
        }
    }

    public long SellHangarLoot(LootItemType type, int quantity)
    {
        lock (_lock)
        {
            var s = State;
            int available = s.HangarLoot.GetValueOrDefault(type, 0);
            if (available <= 0 || quantity <= 0) return 0L;

            int toSell = Math.Min(quantity, available);
            var info = ResourceCatalog.Loot(type);
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long payout = CalculateSellPayout(info.BasePrice, toSell, mult);

            int remaining = available - toSell;
            if (remaining <= 0) s.HangarLoot.Remove(type);
            else s.HangarLoot[type] = remaining;

            s.Credits += payout;
            s.Wealth.LifetimeStashCr += payout;
            s.Wealth.SessionEarnedCr += payout;

            AppendLog($"Sold {toSell:N0}x {info.DisplayName} at {mult:0.00}x for {FormatCr(payout)}.", 0xFF22C55E);
            ShowToast($"Sold {toSell:N0}x {info.DisplayName} for {FormatCr(payout)}!");
            _dirty = true;
            return payout;
        }
    }

    public long SellAllHangarOres()
    {
        lock (_lock)
        {
            var s = State;
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long total = s.HangarOres.Where(kv => kv.Value > 0)
                .Sum(kv => CalculateSellPayout(ResourceCatalog.Ore(kv.Key).BasePrice, kv.Value, mult));
            if (total <= 0) { ShowToast("No raw ores in hangar to sell."); return 0L; }

            s.Credits += total;
            s.Wealth.LifetimeMiningCr += total;
            s.Wealth.SessionEarnedCr += total;
            s.HangarOres.Clear();

            AppendLog($"Sold all raw ores at {mult:0.00}x for {FormatCr(total)}.", 0xFF22C55E);
            ShowToast($"Sold all raw ores for {FormatCr(total)}!");
            _dirty = true;
            return total;
        }
    }

    public long SellAllHangarMoonOres()
    {
        lock (_lock)
        {
            var s = State;
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long total = s.HangarMoonOres.Where(kv => kv.Value > 0)
                .Sum(kv => CalculateSellPayout(ResourceCatalog.MoonOre(kv.Key).BasePrice, kv.Value, mult));
            if (total <= 0) { ShowToast("No moon ores in hangar to sell."); return 0L; }

            s.Credits += total;
            s.Wealth.LifetimeMoonCr += total;
            s.Wealth.SessionEarnedCr += total;
            s.HangarMoonOres.Clear();

            AppendLog($"Sold all moon ores at {mult:0.00}x for {FormatCr(total)}.", 0xFF22C55E);
            ShowToast($"Sold all moon ores for {FormatCr(total)}!");
            _dirty = true;
            return total;
        }
    }

    public long SellAllHangarLoot()
    {
        lock (_lock)
        {
            var s = State;
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long total = s.HangarLoot.Where(kv => kv.Value > 0)
                .Sum(kv => CalculateSellPayout(ResourceCatalog.Loot(kv.Key).BasePrice, kv.Value, mult));
            if (total <= 0) { ShowToast("No salvage or loot in hangar to sell."); return 0L; }

            s.Credits += total;
            s.Wealth.LifetimeStashCr += total;
            s.Wealth.SessionEarnedCr += total;
            s.HangarLoot.Clear();

            AppendLog($"Sold all salvage & loot at {mult:0.00}x for {FormatCr(total)}.", 0xFF22C55E);
            ShowToast($"Sold all loot for {FormatCr(total)}!");
            _dirty = true;
            return total;
        }
    }

    public long SellAllHangarMinerals()
    {
        lock (_lock)
        {
            var s = State;
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long total = s.HangarMinerals.Where(kv => kv.Value > 0)
                .Sum(kv => CalculateSellPayout(ResourceCatalog.Mineral(kv.Key).BasePrice, kv.Value, mult));
            if (total <= 0) { ShowToast("No refined minerals in hangar to sell."); return 0L; }

            s.Credits += total;
            s.Wealth.LifetimeMiningCr += total;
            s.Wealth.SessionEarnedCr += total;
            s.HangarMinerals.Clear();

            AppendLog($"Sold all refined minerals at {mult:0.00}x for {FormatCr(total)}.", 0xFF22C55E);
            ShowToast($"Sold all minerals for {FormatCr(total)}!");
            _dirty = true;
            return total;
        }
    }

    public void SellAllHangarItems()
    {
        lock (_lock)
        {
            var s = State;
            double mult = s.CurrentSystem.MarketPriceMultiplier;
            long oreCr = s.HangarOres.Where(kv => kv.Value > 0).Sum(kv => CalculateSellPayout(ResourceCatalog.Ore(kv.Key).BasePrice, kv.Value, mult));
            long minCr = s.HangarMinerals.Where(kv => kv.Value > 0).Sum(kv => CalculateSellPayout(ResourceCatalog.Mineral(kv.Key).BasePrice, kv.Value, mult));
            long moonCr = s.HangarMoonOres.Where(kv => kv.Value > 0).Sum(kv => CalculateSellPayout(ResourceCatalog.MoonOre(kv.Key).BasePrice, kv.Value, mult));
            long lootCr = s.HangarLoot.Where(kv => kv.Value > 0).Sum(kv => CalculateSellPayout(ResourceCatalog.Loot(kv.Key).BasePrice, kv.Value, mult));
            long total = oreCr + minCr + moonCr + lootCr;
            if (total <= 0) { ShowToast("Hangar is empty."); return; }

            s.Credits += total;
            s.Wealth.LifetimeMiningCr += oreCr + minCr;
            s.Wealth.LifetimeMoonCr += moonCr;
            s.Wealth.LifetimeStashCr += lootCr;
            s.Wealth.SessionEarnedCr += total;
            s.HangarOres.Clear();
            s.HangarMinerals.Clear();
            s.HangarMoonOres.Clear();
            s.HangarLoot.Clear();
            AdvanceContracts(s, ContractType.MarketDelivery, (int)Math.Min(int.MaxValue, Math.Max(1L, total / 1_000L)));

            AppendLog($"Sold hangar inventory at {mult:0.00}x regional rate for {FormatCr(total)}.", 0xFF22C55E);
            ShowToast($"Sold all for {FormatCr(total)}!");
            _dirty = true;
        }
    }

    public void BuyShip(string shipId)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ShipById.TryGetValue(shipId, out var ship)) return;
            if (s.OwnedShipIds.Contains(shipId)) { SwitchShipInternal(s, shipId); return; }
            if (shipId != "corvette_drifter" && shipId != "barge_frostbite")
            {
                int reqLvl = s.SkillLevels.GetValueOrDefault(ship.RequiredPilotingSkill, 0);
                if (reqLvl < 1)
                {
                    var skInfo = ResourceCatalog.Skill(ship.RequiredPilotingSkill);
                    ShowToast($"Requires {skInfo.DisplayName} (Level 1+). Train in SKILLS menu first!");
                    AppendLog($"Cannot buy {ship.Name}: Requires {skInfo.DisplayName} (Level 1+).", 0xFFEF4444);
                    return;
                }
            }
            if (s.Credits < ship.Price) { ShowToast($"Insufficient credits ({FormatCr(ship.Price)} needed)."); return; }
            s.Credits -= ship.Price;
            s.OwnedShipIds.Add(shipId);
            s.ShipFittings[shipId] = ship.DefaultModules.ToList();
            SwitchShipInternal(s, shipId);

            long insCost = Math.Max(25_000L, (long)Math.Round(ship.Price * 0.18));
            if (s.AutoInsureShips && shipId != "corvette_drifter" && !s.InsuredShipIds.Contains(shipId))
            {
                if (s.Credits >= insCost)
                {
                    s.Credits -= insCost;
                    s.InsuredShipIds.Add(shipId);
                    AppendLog($"Purchased and auto-insured {ship.Name} (Hull Coverage: {FormatCr(insCost)})!", 0xFF22C55E);
                    ShowToast($"Purchased & Auto-Insured {ship.Name}!");
                }
                else
                {
                    AppendLog($"Purchased {ship.Name}! (Insufficient credits for auto-insurance: need {FormatCr(insCost)}).", 0xFFFAAD3F);
                    ShowToast($"Purchased {ship.Name}! (Auto-Insure: Insufficient Cr)");
                }
            }
            else
            {
                AppendLog($"Purchased and boarded {ship.Name}!", 0xFFFAAD3F);
                ShowToast($"Boarded {ship.Name}!");
            }
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    public void ManufactureShip(string shipId)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ShipById.TryGetValue(shipId, out var ship) || ship.MineralBuildCost.Count == 0) return;
            foreach (var kv in ship.MineralBuildCost)
            {
                int have = s.HangarMinerals.GetValueOrDefault(kv.Key, 0);
                if (have < kv.Value)
                {
                    ShowToast($"Need {kv.Value - have:N0} more {ResourceCatalog.Mineral(kv.Key).DisplayName} ({have:N0} / {kv.Value:N0}) to build {ship.Name}.");
                    return;
                }
            }
            foreach (var kv in ship.MineralBuildCost)
                s.HangarMinerals[kv.Key] -= kv.Value;
            s.OwnedShipIds.Add(shipId);
            s.ShipFittings[shipId] = ship.DefaultModules.ToList();
            SwitchShipInternal(s, shipId);

            long insCost = Math.Max(25_000L, (long)Math.Round(ship.Price * 0.18));
            if (s.AutoInsureShips && shipId != "corvette_drifter" && !s.InsuredShipIds.Contains(shipId))
            {
                if (s.Credits >= insCost)
                {
                    s.Credits -= insCost;
                    s.InsuredShipIds.Add(shipId);
                    AppendLog($"Manufactured and auto-insured {ship.Name} (Hull Coverage: {FormatCr(insCost)})!", 0xFF22C55E);
                    ShowToast($"Manufactured & Auto-Insured {ship.Name}!");
                }
                else
                {
                    AppendLog($"Manufactured {ship.Name}! (Insufficient credits for auto-insurance: need {FormatCr(insCost)}).", 0xFFFAAD3F);
                    ShowToast($"Manufactured {ship.Name}! (Auto-Insure: Insufficient Cr)");
                }
            }
            else
            {
                AppendLog($"Manufactured {ship.Name} from refined minerals!", 0xFF22C55E);
                ShowToast($"Manufactured {ship.Name}!");
            }
            _dirty = true;
            _saveManager.Save(s);
        }
    }

    public void SwitchShip(string shipId)
    {
        lock (_lock) { SwitchShipInternal(State, shipId); }
    }

    private void SwitchShipInternal(GameState s, string shipId)
    {
        if (!s.OwnedShipIds.Contains(shipId) || !GameCatalog.ShipById.TryGetValue(shipId, out var ship)) return;
        if (s.LeasedShips.ContainsKey(shipId))
        {
            ShowToast($"{ship.Name} is currently leased out. Recall it in Dock Trade > Leasing first.");
            AppendLog($"Cannot board {ship.Name}: ship is currently on an active lease.", 0xFFFAAD3F);
            return;
        }
        if (ship.ShipClass == ShipClass.Hauler && s.ActiveFreighterHaul != null)
        {
            long remSec = Math.Max(1L, (s.ActiveFreighterHaul.EndsAtMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000L);
            ShowToast($"{ship.Name} is hauling cargo ({FormatDuration(remSec)} left).");
            AppendLog($"Cannot board {ship.Name}: freighter is currently in transit.", 0xFFFAAD3F);
            return;
        }
        if (shipId != "corvette_drifter" && shipId != "barge_frostbite")
        {
            int reqLvl = s.SkillLevels.GetValueOrDefault(ship.RequiredPilotingSkill, 0);
            if (reqLvl < 1)
            {
                var skInfo = ResourceCatalog.Skill(ship.RequiredPilotingSkill);
                ShowToast($"Requires {skInfo.DisplayName} (Level 1+). Train in SKILLS menu first!");
                AppendLog($"Boarding {ship.Name} failed: Requires {skInfo.DisplayName} (Level 1+).", 0xFFEF4444);
                return;
            }
        }
        s.ActiveShipId = shipId;
        if (!s.ShipFittings.TryGetValue(shipId, out var fitting))
        {
            fitting = ship.DefaultModules.ToList();
            s.ShipFittings[shipId] = fitting;
        }
        s.Modules = BuildInitialModules(fitting);
        float shieldBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.ShieldOps, 1) - 1) * 0.08f;
        float armorBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.ArmorOps, 1) - 1) * 0.08f;
        float capBonus = 1f + (s.SkillLevels.GetValueOrDefault(SkillType.Capacitor, 1) - 1) * 0.08f;
        s.MaxShield = ship.MaxShield * shieldBonus;
        s.MaxArmor = ship.MaxArmor * armorBonus;
        s.MaxHull = ship.MaxHull;
        s.MaxCapacitor = ship.MaxCap * capBonus;
        s.Shield = s.MaxShield;
        s.Armor = s.MaxArmor;
        s.Hull = s.MaxHull;
        s.Capacitor = s.MaxCapacitor;
        s.DronesDeployed = ship.DroneBandwidth > 0;
        ShowToast($"Boarded {ship.Name}");
        _dirty = true;
    }

    public void BuyAndFitModule(string moduleId) => BuyAndFitModuleToSlot(moduleId, -1);

    public void BuyAndFitModuleToSlot(string moduleId, int targetSlotIndex)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ModuleById.TryGetValue(moduleId, out var mod)) return;
            if (mod.RequiresBarge && s.ActiveShip.ShipClass is not (ShipClass.MiningBarge or ShipClass.Exhumer))
            {
                ShowToast($"{mod.Name} requires a Mining Barge or Exhumer.");
                return;
            }
            if (mod.RequiresDreadnought && s.ActiveShip.ShipClass != ShipClass.Dreadnought)
            {
                ShowToast($"{mod.Name} requires a Capital Dreadnought.");
                return;
            }
            if (s.Credits < mod.Price) { ShowToast($"Need {FormatCr(mod.Price)}."); return; }

            var fitting = s.ShipFittings.GetValueOrDefault(s.ActiveShipId)?.ToList() ?? s.ActiveShip.DefaultModules.ToList();
            int maxForSlot = mod.Slot switch
            {
                ModuleSlotType.High => s.ActiveShip.HighSlots,
                ModuleSlotType.Mid  => s.ActiveShip.MidSlots,
                _                   => s.ActiveShip.LowSlots
            };
            var sameSlotIndices = new List<int>();
            for (int i = 0; i < fitting.Count; i++)
                if (GameCatalog.ModuleById.TryGetValue(fitting[i], out var existing) && existing.Slot == mod.Slot)
                    sameSlotIndices.Add(i);

            s.Credits -= mod.Price;
            if (targetSlotIndex >= 0 && targetSlotIndex < fitting.Count &&
                GameCatalog.ModuleById.TryGetValue(fitting[targetSlotIndex], out var targetMod) &&
                targetMod.Slot == mod.Slot)
            {
                s.OwnedModuleIds.Add(fitting[targetSlotIndex]);
                fitting[targetSlotIndex] = moduleId;
            }
            else if (sameSlotIndices.Count < maxForSlot)
                fitting.Add(moduleId);
            else if (sameSlotIndices.Count > 0)
            {
                int replaceIdx = sameSlotIndices[^1];
                string oldMod = fitting[replaceIdx];
                s.OwnedModuleIds.Add(oldMod);
                fitting[replaceIdx] = moduleId;
            }

            s.ShipFittings[s.ActiveShipId] = fitting;
            s.Modules = BuildInitialModules(fitting);
            ShowToast($"Fitted {mod.Name}");
            _dirty = true;
        }
    }

    public void BuyModuleToVault(string moduleId)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ModuleById.TryGetValue(moduleId, out var mod)) return;
            if (s.Credits < mod.Price) { ShowToast($"Need {FormatCr(mod.Price)}."); return; }
            s.Credits -= mod.Price;
            s.OwnedModuleIds.Add(moduleId);
            ShowToast($"Stored {mod.Name} in Module Vault.");
            _dirty = true;
        }
    }

    public void FitModuleFromVault(string moduleId) => FitModuleFromVaultToSlot(moduleId, -1);

    public void FitModuleFromVaultToSlot(string moduleId, int targetSlotIndex)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ModuleById.TryGetValue(moduleId, out var mod)) return;
            if (mod.RequiresBarge && s.ActiveShip.ShipClass is not (ShipClass.MiningBarge or ShipClass.Exhumer))
            {
                ShowToast($"{mod.Name} requires a Mining Barge or Exhumer.");
                return;
            }
            if (mod.RequiresDreadnought && s.ActiveShip.ShipClass != ShipClass.Dreadnought)
            {
                ShowToast($"{mod.Name} requires a Capital Dreadnought.");
                return;
            }
            int idx = s.OwnedModuleIds.IndexOf(moduleId);
            if (idx < 0) { ShowToast($"No {mod.Name} in Module Vault."); return; }

            var fitting = s.ShipFittings.GetValueOrDefault(s.ActiveShipId)?.ToList() ?? s.ActiveShip.DefaultModules.ToList();
            int maxForSlot = mod.Slot switch
            {
                ModuleSlotType.High => s.ActiveShip.HighSlots,
                ModuleSlotType.Mid  => s.ActiveShip.MidSlots,
                _                   => s.ActiveShip.LowSlots
            };
            var sameSlotIndices = new List<int>();
            for (int i = 0; i < fitting.Count; i++)
                if (GameCatalog.ModuleById.TryGetValue(fitting[i], out var existing) && existing.Slot == mod.Slot)
                    sameSlotIndices.Add(i);

            s.OwnedModuleIds.RemoveAt(idx);
            if (targetSlotIndex >= 0 && targetSlotIndex < fitting.Count &&
                GameCatalog.ModuleById.TryGetValue(fitting[targetSlotIndex], out var targetMod) &&
                targetMod.Slot == mod.Slot)
            {
                s.OwnedModuleIds.Add(fitting[targetSlotIndex]);
                fitting[targetSlotIndex] = moduleId;
            }
            else if (sameSlotIndices.Count < maxForSlot)
                fitting.Add(moduleId);
            else if (sameSlotIndices.Count > 0)
            {
                int replaceIdx = sameSlotIndices[^1];
                s.OwnedModuleIds.Add(fitting[replaceIdx]);
                fitting[replaceIdx] = moduleId;
            }

            s.ShipFittings[s.ActiveShipId] = fitting;
            s.Modules = BuildInitialModules(fitting);
            ShowToast($"Fitted {mod.Name} from Vault");
            _dirty = true;
        }
    }

    public void UnfitModule(int slotIndex)
    {
        lock (_lock)
        {
            var s = State;
            var fitting = s.ShipFittings.GetValueOrDefault(s.ActiveShipId)?.ToList();
            if (fitting == null || slotIndex < 0 || slotIndex >= fitting.Count) return;
            string removedId = fitting[slotIndex];
            fitting.RemoveAt(slotIndex);
            s.OwnedModuleIds.Add(removedId);
            s.ShipFittings[s.ActiveShipId] = fitting;
            s.Modules = BuildInitialModules(fitting);
            string name = GameCatalog.ModuleById.TryGetValue(removedId, out var d) ? d.Name : removedId;
            ShowToast($"Moved {name} to Module Vault");
            _dirty = true;
        }
    }

    public void SellVaultModule(string moduleId)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ModuleById.TryGetValue(moduleId, out var mod)) return;
            int idx = s.OwnedModuleIds.IndexOf(moduleId);
            if (idx < 0) return;
            s.OwnedModuleIds.RemoveAt(idx);
            long payout = Math.Max(1_000L, (long)Math.Round(mod.Price * 0.70));
            s.Credits += payout;
            s.Wealth.SessionEarnedCr += payout;
            ShowToast($"Sold {mod.Name} for {FormatCr(payout)}");
            AppendLog($"Sold stored module {mod.Name} from Vault (+{FormatCr(payout)}).", 0xFF22C55E);
            _dirty = true;
        }
    }

    // ===================== AGENT CONTRACTS (SOLO EVE MISSIONS) =====================

    private int RollContractTier(GameState s, int salt)
    {
        int maxTier = s.AgentStanding >= 4.0f || s.CompletedContractsCount >= 8 ? 3
                    : s.AgentStanding >= 1.2f || s.CompletedContractsCount >= 3 ? 2
                    : 1;
        if (s.CurrentSystem.Security <= 0.15) maxTier = Math.Max(maxTier, 2);
        int roll = Math.Abs(HashCode.Combine(s.CompletedContractsCount, s.Contracts.Count, salt, Environment.TickCount / 1000)) % 100;
        if (maxTier >= 3 && roll < 35) return 3;
        if (maxTier >= 2 && roll < 70) return 2;
        return 1;
    }

    private static (MineralType Mineral, int Qty) PickContractBonusMineral(int tier, double sec)
    {
        if (tier >= 3 || sec <= 0.1)
            return (MineralType.Xenonite, tier >= 3 ? 45 : 25);
        if (tier == 2 || sec <= 0.45)
            return (MineralType.Aetherium, tier == 2 ? 80 : 45);
        return (MineralType.Cryolite, 140);
    }

    private void EnsureContractsPopulated(GameState s)
    {
        if (s.Contracts.Count >= 6) return;
        double secMult = Math.Max(1.0, 2.3 - s.CurrentSystem.Security) * s.CurrentSystem.MarketPriceMultiplier;
        double standMult = 1.0 + Math.Min(3.0, s.AgentStanding * 0.20);
        double shipScale = Math.Clamp(Math.Sqrt(Math.Max(1.0, s.ActiveShip.Price / 150_000.0)), 1.0, 12.0);
        double baseMult = secMult * standMult * shipScale;

        if (!s.Contracts.Any(c => c.Type == ContractType.MiningQuota))
        {
            int tier = RollContractTier(s, 11);
            double tierMult = tier == 3 ? 2.4 : (tier == 2 ? 1.55 : 1.0);
            int targetM3 = (int)(140 * tier * Math.Max(1.0, s.OreHoldCapacityM3() / 380.0));
            targetM3 = Math.Clamp(targetM3, 140, 40_000);
            var (min, qty) = PickContractBonusMineral(tier, s.CurrentSystem.Security);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_mine_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Elite Strip-Mining Charter" : (tier == 2 ? "Priority Ore Extraction" : "Ore Extraction Quota"),
                Description = $"Mine {targetM3:N0} m3 of asteroid ore in any belt.",
                Type = ContractType.MiningQuota,
                Tier = tier,
                TargetAmount = targetM3,
                RewardCr = (long)(85_000 * baseMult * tierMult * Math.Sqrt(targetM3 / 140.0)),
                BonusMineral = min,
                BonusMineralQty = qty * tier,
                SkillBoostSeconds = tier == 3 ? 90 : (tier == 2 ? 45 : 20),
                StandingGain = 0.25f * tier
            });
        }
        if (!s.Contracts.Any(c => c.Type == ContractType.BountyHunt))
        {
            int tier = RollContractTier(s, 23);
            double tierMult = tier == 3 ? 2.5 : (tier == 2 ? 1.6 : 1.0);
            int baseKills = s.CurrentSystem.Security >= 0.5 ? 3 : (s.CurrentSystem.Security >= 0.1 ? 5 : 7);
            int kills = baseKills + (tier - 1) * 2;
            var (min, qty) = PickContractBonusMineral(tier, s.CurrentSystem.Security);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_hunt_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Black-Ops Pirate Purge" : (tier == 2 ? "Syndicate Bounty Sweep" : "Pirate Patrol Clearance"),
                Description = $"Destroy {kills} hostile pirate ships in belts or anomalies.",
                Type = ContractType.BountyHunt,
                Tier = tier,
                TargetAmount = kills,
                RewardCr = (long)(95_000 * kills * baseMult * tierMult),
                BonusMineral = min,
                BonusMineralQty = (int)(qty * tier * 1.2),
                SkillBoostSeconds = tier == 3 ? 105 : (tier == 2 ? 50 : 25),
                StandingGain = 0.35f * tier
            });
        }
        if (!s.Contracts.Any(c => c.Type == ContractType.RelicRecovery))
        {
            int tier = RollContractTier(s, 37);
            double tierMult = tier == 3 ? 2.6 : (tier == 2 ? 1.65 : 1.0);
            int caches = tier == 3 ? 4 : (tier == 2 ? 3 : 2);
            var (min, qty) = PickContractBonusMineral(tier, s.CurrentSystem.Security);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_relic_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Precursor Vault Expedition" : (tier == 2 ? "Priority Relic Recovery" : "Deep Space Relic Sweep"),
                Description = $"Scan a system [S], warp to an Ancient Relic Vault, and crack {caches} caches.",
                Type = ContractType.RelicRecovery,
                Tier = tier,
                TargetAmount = caches,
                RewardCr = (long)(220_000 * baseMult * tierMult),
                BonusMineral = MineralType.Astralite,
                BonusMineralQty = 35 * tier,
                SkillBoostSeconds = tier == 3 ? 120 : (tier == 2 ? 60 : 30),
                StandingGain = 0.40f * tier
            });
        }
        if (!s.Contracts.Any(c => c.Type == ContractType.RefiningOrder))
        {
            int tier = RollContractTier(s, 51);
            double tierMult = tier == 3 ? 2.3 : (tier == 2 ? 1.5 : 1.0);
            int targetUnits = Math.Clamp((int)(350 * tier * Math.Max(1.0, s.OreHoldCapacityM3() / 500.0)), 350, 30_000);
            var (min, qty) = PickContractBonusMineral(tier, s.CurrentSystem.Security);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_ref_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Foundry Bulk Reprocessing" : (tier == 2 ? "Priority Refining Contract" : "Industrial Refining Order"),
                Description = $"Refine {targetUnits:N0} units of raw ore at any Starport Refinery.",
                Type = ContractType.RefiningOrder,
                Tier = tier,
                TargetAmount = targetUnits,
                RewardCr = (long)(90_000 * baseMult * tierMult),
                BonusMineral = min,
                BonusMineralQty = qty * tier,
                SkillBoostSeconds = tier == 3 ? 75 : (tier == 2 ? 40 : 20),
                StandingGain = 0.25f * tier
            });
        }
        if (!s.Contracts.Any(c => c.Type == ContractType.MarketDelivery))
        {
            int tier = RollContractTier(s, 67);
            double tierMult = tier == 3 ? 2.4 : (tier == 2 ? 1.55 : 1.0);
            int targetKCr = Math.Clamp((int)(75 * tier * shipScale), 75, 25_000);
            var (min, qty) = PickContractBonusMineral(tier, s.CurrentSystem.Security);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_mkt_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Syndicate Trade Manifesto" : (tier == 2 ? "Regional Market Delivery" : "Commodity Trade Run"),
                Description = $"Sell {targetKCr:N0}k Cr of ore, minerals, or loot at Starport markets.",
                Type = ContractType.MarketDelivery,
                Tier = tier,
                TargetAmount = targetKCr,
                RewardCr = (long)(110_000 * baseMult * tierMult),
                BonusMineral = min,
                BonusMineralQty = qty * tier,
                SkillBoostSeconds = tier == 3 ? 80 : (tier == 2 ? 45 : 20),
                StandingGain = 0.30f * tier
            });
        }
        if (!s.Contracts.Any(c => c.Type == ContractType.SystemSurvey))
        {
            int tier = RollContractTier(s, 83);
            double tierMult = tier == 3 ? 2.2 : (tier == 2 ? 1.5 : 1.0);
            int scans = tier == 3 ? 5 : (tier == 2 ? 3 : 2);
            s.Contracts.Add(new AgentContract
            {
                Id = $"cnt_scn_{Guid.NewGuid():N}"[..14],
                Title = tier == 3 ? "Deep-Space Cartography Sweep" : (tier == 2 ? "Sector Recon Survey" : "Frontier System Survey"),
                Description = $"Trigger {scans} deep-space system scans [S] while undocked.",
                Type = ContractType.SystemSurvey,
                Tier = tier,
                TargetAmount = scans,
                RewardCr = (long)(75_000 * baseMult * tierMult),
                BonusMineral = MineralType.Nebulite,
                BonusMineralQty = 60 * tier,
                SkillBoostSeconds = tier == 3 ? 60 : (tier == 2 ? 35 : 15),
                StandingGain = 0.20f * tier
            });
        }
    }

    private void AdvanceContracts(GameState s, ContractType type, int amount)
    {
        if (amount <= 0) return;
        foreach (var c in s.Contracts)
        {
            if (!c.Accepted || c.Type != type || c.Completed) continue;
            c.CurrentAmount = Math.Min(c.TargetAmount, c.CurrentAmount + amount);
            if (c.Completed)
            {
                AppendLog($"Contract complete: {c.Title}! Open CONTRACTS in the sidebar to claim {FormatCr(c.RewardCr)}.", 0xFF22C55E);
                ShowToast($"Contract complete: {c.Title} — Ready to claim!");
            }
        }
    }

    public void AcceptContract(string contractId)
    {
        lock (_lock)
        {
            var c = State.Contracts.FirstOrDefault(x => x.Id == contractId);
            if (c == null || c.Accepted) return;
            c.Accepted = true;
            AppendLog($"Accepted Tier {c.Tier} Contract: {c.Title} ({FormatCr(c.RewardCr)} + bonuses).", 0xFF38BDF8);
            ShowToast($"Contract accepted: {c.Title}");
            _dirty = true;
        }
    }

    public void AcceptAllContracts()
    {
        lock (_lock)
        {
            var open = State.Contracts.Where(x => !x.Accepted).ToList();
            if (open.Count == 0)
            {
                ShowToast("All open contracts are already accepted.");
                return;
            }
            foreach (var c in open)
                c.Accepted = true;
            AppendLog($"Accepted all {open.Count} open contracts.", 0xFF38BDF8);
            ShowToast($"Accepted {open.Count} contract{(open.Count == 1 ? "" : "s")}!");
            _dirty = true;
        }
    }

    public void AbandonContract(string contractId)
    {
        lock (_lock)
        {
            var s = State;
            var c = s.Contracts.FirstOrDefault(x => x.Id == contractId && x.Accepted && !x.Completed);
            if (c == null) return;
            s.Contracts.Remove(c);
            s.ContractStreak = 0;
            AppendLog($"Abandoned contract: {c.Title} (contract streak reset).", 0xFFEF4444);
            ShowToast($"Contract abandoned: {c.Title}");
            EnsureContractsPopulated(s);
            _dirty = true;
        }
    }

    public void RefreshContractBoard()
    {
        lock (_lock)
        {
            var s = State;
            int removed = s.Contracts.RemoveAll(c => !c.Accepted);
            EnsureContractsPopulated(s);
            if (removed > 0)
            {
                AppendLog($"Refreshed {removed} open agent contracts on the board.", 0xFF38BDF8);
                ShowToast("Contract board refreshed!");
                _dirty = true;
            }
        }
    }

    public void ClaimContractReward(string contractId)
    {
        lock (_lock)
        {
            var s = State;
            var c = s.Contracts.FirstOrDefault(x => x.Id == contractId && x.Accepted && x.Completed);
            if (c == null) return;
            double streakMult = s.ContractStreakMultiplier;
            long reward = (long)(c.RewardCr * s.IncomeMultiplier * streakMult);
            s.Credits += reward;
            s.Wealth.SessionEarnedCr += reward;
            s.AgentStanding += c.StandingGain;
            s.CompletedContractsCount++;
            s.ContractStreak++;

            string bonusNote = "";
            if (c.BonusMineral.HasValue && c.BonusMineralQty > 0)
            {
                s.HangarMinerals[c.BonusMineral.Value] = s.HangarMinerals.GetValueOrDefault(c.BonusMineral.Value, 0) + c.BonusMineralQty;
                bonusNote += $" +{c.BonusMineralQty:N0} {ResourceCatalog.Mineral(c.BonusMineral.Value).DisplayName}";
            }
            if (c.SkillBoostSeconds > 0 && s.ActiveTrainings.Count > 0)
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                foreach (var tr in s.ActiveTrainings)
                    tr.EndsAtMs = Math.Max(nowMs, tr.EndsAtMs - c.SkillBoostSeconds * 1000L);
                bonusNote += $" -{c.SkillBoostSeconds}s skill time";
            }

            s.Contracts.Remove(c);
            AppendLog($"Contract paid: +{FormatCr(reward)} (Streak x{streakMult:0.0}){bonusNote} (+{c.StandingGain:0.00} Standing).", 0xFF22C55E);
            ShowToast($"Contract claimed: +{FormatCr(reward)}!{bonusNote}");
            EnsureContractsPopulated(s);
            _dirty = true;
        }
    }

    public void SetAutoTrainSkills(bool enabled)
    {
        lock (_lock)
        {
            State.Settings.AutoTrainSkills = enabled;
            _dirty = true;
            ShowToast(enabled ? "Auto-Train Skill Plan: ON" : "Auto-Train Skill Plan: OFF");
        }
    }

    public void SetSkillReserveCredits(long reserve)
    {
        lock (_lock)
        {
            State.Settings.SkillReserveCredits = Math.Clamp(reserve, 0L, 9_000_000_000L);
            _dirty = true;
        }
    }

    public void StartSkillTraining(SkillType skill)
    {
        lock (_lock)
        {
            var s = State;
            int curLvl = s.SkillLevels.GetValueOrDefault(skill, 0);
            if (curLvl >= 5) { ShowToast("Skill already at max Level 5."); return; }
            if (s.ActiveTrainings.Any(t => t.Skill == skill)) return;
            if (s.ActiveTrainings.Count >= s.MaxConcurrentSkillTrainings())
            {
                ShowToast($"Max concurrent skill slots ({s.MaxConcurrentSkillTrainings()}) in use.");
                return;
            }
            var info = ResourceCatalog.Skill(skill);
            int targetLvl = curLvl + 1;
            long cost = ResourceCatalog.SkillTrainingCost(skill, targetLvl);
            if (s.Credits < cost)
            {
                ShowToast($"Need {FormatCr(cost)} to train {info.DisplayName} Lv.{targetLvl}.");
                return;
            }
            s.Credits -= cost;
            long durSec = ResourceCatalog.SkillTrainingDurationSec(skill, curLvl);
            long endsAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + durSec * 1000L;
            s.ActiveTrainings.Add(new SkillTrainingState { Skill = skill, TargetLevel = targetLvl, EndsAtMs = endsAt });
            AppendLog($"Training {info.DisplayName} Lv.{targetLvl} (-{FormatCr(cost)}, {FormatDuration(durSec)}).", 0xFF38BDF8);
            _dirty = true;
        }
    }

    public void CancelSkillTraining(SkillType skill)
    {
        lock (_lock) { State.ActiveTrainings.RemoveAll(t => t.Skill == skill); _dirty = true; }
    }

    public void DeployMoonExtractor(string systemId, MoonDef moon)
    {
        lock (_lock)
        {
            var s = State;
            if (s.MoonExtractors.ContainsKey(moon.Id)) return;
            int moonLvl = s.SkillLevels.GetValueOrDefault(SkillType.MoonHarvesting, 0);
            if (moonLvl < 1)
            {
                ShowToast("Requires Moon Harvesting Skill (Level 1+). Train in SKILLS menu first!");
                AppendLog("Deployment failed: Requires Moon Harvesting Skill (Level 1+).", 0xFFEF4444);
                return;
            }
            if (moonLvl < 5 && s.MoonExtractors.Count >= moonLvl)
            {
                ShowToast($"Moon Extractor limit reached ({s.MoonExtractors.Count}/{moonLvl}). Upgrade Moon Harvesting skill.");
                return;
            }
            const long cost = 500_000L;
            if (s.Credits < cost) { ShowToast($"Need {FormatCr(cost)} to deploy extractor."); return; }
            s.Credits -= cost;
            s.MoonExtractors[moon.Id] = new MoonExtractorState
            {
                MoonId = moon.Id,
                SystemId = systemId,
                MoonName = moon.Name,
                OreType = moon.OreType,
                Richness = moon.Richness,
                Level = 1,
                MaxStorageUnits = 250 + (moonLvl - 1) * 100
            };
            AppendLog($"Deployed Moon Extractor on {moon.Name}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public void UpgradeMoonExtractor(string moonId)
    {
        lock (_lock)
        {
            var s = State;
            if (!s.MoonExtractors.TryGetValue(moonId, out var ext) || ext.Level >= 5) return;
            long cost = 500_000L * (ext.Level + 1);
            if (s.Credits < cost) { ShowToast($"Need {FormatCr(cost)}."); return; }
            s.Credits -= cost;
            ext.Level++;
            ext.MaxStorageUnits = 250 * ext.Level;
            ShowToast($"Upgraded {ext.MoonName} Extractor to Lv.{ext.Level}");
            _dirty = true;
        }
    }

    public void CollectMoonExtractor(string moonId)
    {
        lock (_lock)
        {
            var s = State;
            if (!s.MoonExtractors.TryGetValue(moonId, out var ext) || ext.StoredUnits <= 0) return;
            s.HangarMoonOres[ext.OreType] = s.HangarMoonOres.GetValueOrDefault(ext.OreType, 0) + ext.StoredUnits;
            int amt = ext.StoredUnits;
            ext.StoredUnits = 0;
            ShowToast($"Collected {amt:N0} {ResourceCatalog.MoonOre(ext.OreType).DisplayName} to Hangar.");
            _dirty = true;
        }
    }

    public void CollectAllMoonExtractors()
    {
        lock (_lock)
        {
            var s = State;
            if (s.MoonExtractors.Count == 0) { ShowToast("No active Moon Extractors."); return; }
            int totalUnits = 0;
            int extractorsCollected = 0;
            foreach (var ext in s.MoonExtractors.Values)
            {
                if (ext.StoredUnits > 0)
                {
                    s.HangarMoonOres[ext.OreType] = s.HangarMoonOres.GetValueOrDefault(ext.OreType, 0) + ext.StoredUnits;
                    totalUnits += ext.StoredUnits;
                    ext.StoredUnits = 0;
                    extractorsCollected++;
                }
            }
            if (totalUnits > 0)
            {
                ShowToast($"Collected {totalUnits:N0} moon ore(s) from {extractorsCollected} extractor(s) to Hangar!");
                AppendLog($"Collected {totalUnits:N0} moon ore(s) from {extractorsCollected} extractor(s).", 0xFF22C55E);
                _dirty = true;
            }
            else
            {
                ShowToast("Extractors have no stored moon ore yet.");
            }
        }
    }

    public void TakeMoonExtractorOffline(string moonId)
    {
        lock (_lock)
        {
            var s = State;
            if (!s.MoonExtractors.TryGetValue(moonId, out var ext)) return;
            int collected = ext.StoredUnits;
            if (collected > 0)
                s.HangarMoonOres[ext.OreType] = s.HangarMoonOres.GetValueOrDefault(ext.OreType, 0) + collected;

            s.MoonExtractors.Remove(moonId);
            string oreMsg = collected > 0
                ? $" Collected {collected:N0} {ResourceCatalog.MoonOre(ext.OreType).DisplayName} to Hangar."
                : "";
            AppendLog($"Moon Extractor on {ext.MoonName} taken offline.{oreMsg}", 0xFFFAAD3F);
            ShowToast($"Took {ext.MoonName} extractor offline.{oreMsg}");
            _dirty = true;
        }
    }

    public void StartManufacturingJob(string recipeId)
    {
        lock (_lock)
        {
            var s = State;
            if (!ResourceCatalog.RecipeById.TryGetValue(recipeId, out var rec)) return;
            if (s.ManufacturingJobs.Count(j => !j.Completed) >= s.MaxManufacturingSlots())
            {
                ShowToast($"All {s.MaxManufacturingSlots()} manufacturing slots busy.");
                return;
            }
            foreach (var kv in rec.MineralCosts)
                if (s.HangarMinerals.GetValueOrDefault(kv.Key, 0) < kv.Value)
                { ShowToast($"Need more {ResourceCatalog.Mineral(kv.Key).DisplayName}."); return; }
            foreach (var kv in rec.MoonOreCosts)
                if (s.HangarMoonOres.GetValueOrDefault(kv.Key, 0) < kv.Value)
                { ShowToast($"Need more {ResourceCatalog.MoonOre(kv.Key).DisplayName}."); return; }

            foreach (var kv in rec.MineralCosts) s.HangarMinerals[kv.Key] -= kv.Value;
            foreach (var kv in rec.MoonOreCosts) s.HangarMoonOres[kv.Key] -= kv.Value;

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long durSec = Math.Max(20L, (long)(rec.BaseDurationSeconds * s.ManufacturingTimeMultiplier()));
            s.ManufacturingJobs.Add(new ManufacturingJob
            {
                Id = Guid.NewGuid().ToString("N")[..10],
                RecipeId = rec.Id,
                Quantity = 1,
                StartedAtMs = now,
                EndsAtMs = now + durSec * 1000L
            });
            AppendLog($"Started manufacturing {rec.Name} ({FormatDuration(durSec)}).", 0xFFFAAD3F);
            _dirty = true;
        }
    }

    public void CollectAllCompletedManufacturingJobs()
    {
        lock (_lock)
        {
            var s = State;
            var done = s.ManufacturingJobs.Where(j => j.Completed).ToList();
            if (done.Count == 0) return;
            int modulesDelivered = 0;
            long totalCredits = 0L;
            foreach (var j in done)
            {
                if (ResourceCatalog.RecipeById.TryGetValue(j.RecipeId, out var rec))
                {
                    if (!string.IsNullOrEmpty(rec.OutputModuleId) && GameCatalog.ModuleById.TryGetValue(rec.OutputModuleId, out var modDef))
                    {
                        int qty = Math.Max(1, j.Quantity);
                        for (int k = 0; k < qty; k++)
                            s.OwnedModuleIds.Add(modDef.Id);
                        modulesDelivered += qty;
                        s.Wealth.LifetimeIndustryCr += modDef.Price * qty;
                    }
                    else
                    {
                        long cr = (long)(rec.BaseSellPrice * j.Quantity * s.ManufacturingValueMultiplier());
                        totalCredits += cr;
                        s.Wealth.LifetimeIndustryCr += cr;
                        s.Wealth.SessionEarnedCr += cr;
                    }
                }
                s.ManufacturingJobs.Remove(j);
            }
            if (totalCredits > 0) s.Credits += totalCredits;
            if (modulesDelivered > 0 && totalCredits > 0)
                ShowToast($"Delivered {modulesDelivered} module(s) to Vault + {FormatCr(totalCredits)}!");
            else if (modulesDelivered > 0)
                ShowToast($"Delivered {modulesDelivered} crafted module(s) to your Module Vault!");
            else
                ShowToast($"Collected {FormatCr(totalCredits)} from {done.Count} industry job(s)!");
            _dirty = true;
        }
    }

    public void SellAllVaultModules(string moduleId)
    {
        lock (_lock)
        {
            var s = State;
            if (!GameCatalog.ModuleById.TryGetValue(moduleId, out var mod)) return;
            int count = s.OwnedModuleIds.RemoveAll(id => id == moduleId);
            if (count <= 0) return;
            long unitPayout = Math.Max(1_000L, (long)Math.Round(mod.Price * 0.70));
            long total = unitPayout * count;
            s.Credits += total;
            s.Wealth.SessionEarnedCr += total;
            ShowToast($"Sold {count}x {mod.Name} for {FormatCr(total)}");
            _dirty = true;
        }
    }

    public void UpgradeConqueredSystem(string systemId, string upgradeType)
    {
        lock (_lock)
        {
            var s = State;
            if (!s.ConqueredSystems.TryGetValue(systemId, out var conq)) return;
            long cost = upgradeType == "outpost" ? 12_000_000L : 4_000_000L;
            if (s.Credits < cost) { ShowToast($"Need {FormatCr(cost)}."); return; }

            switch (upgradeType)
            {
                case "outpost":
                    if (conq.HasOutpost) return;
                    conq.HasOutpost = true; break;
                case "ore":
                    if (conq.OreUpgradeLevel >= 3) return;
                    conq.OreUpgradeLevel++; break;
                case "anomaly":
                    if (conq.AnomalyUpgradeLevel >= 3) return;
                    conq.AnomalyUpgradeLevel++; break;
                case "defense":
                    if (conq.DefenseLevel >= 3) return;
                    conq.DefenseLevel++; break;
                default: return;
            }
            s.Credits -= cost;
            ShowToast($"Constructed {upgradeType} upgrade!");
            _dirty = true;
        }
    }

    public void SetOverlay(ActiveOverlay overlay)
    {
        lock (_lock) { State.ActiveOverlay = overlay; }
    }

    public void StartNewGame()
    {
        bool pushResetToCloud = false;
        lock (_lock)
        {
            var fresh = new GameState
            {
                Credits = 5_000L,
                CurrentSystemId = "helios_prime",
                HomeCitadelSystemId = "helios_prime",
                ActiveShipId = "barge_frostbite",
                FlightMode = FlightMode.Docked,
                Settings = State.Settings,
                SyncRevision = State.SyncRevision,
                LastActiveAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
            State = HydrateShipAndSystem(fresh, warpToBeltOnFreshStart: true);
            InitStationHangars(State);
            CheckDailyLoginBonusLocked(State);
            _saveManager.Save(State);
            _dirty = false;
            _syncDirty = false;
            _initialSyncDone = true;
            pushResetToCloud = _persistToDisk && !string.IsNullOrWhiteSpace(State.Settings.SyncServerUrl);
            ShowToast("New game started! Your gifted Frostbite Cryo-Barge is ready in the hangar.");
        }
        if (pushResetToCloud)
            _ = Task.Run(() => PushCurrentSaveAsync(force: true));
    }

    // ===================== WORLD GENERATION =====================

    private List<WarpSite> GenerateSitesForSystem(StarSystemDef sys, ConqueredSystemState? sov, HashSet<string>? discoveredSiteIds = null)
    {
        var sites = new List<WarpSite>();
        float baseAngle = sys.SunAngleRad;

        if (sys.HasStation)
        {
            float a = baseAngle + 0.35f;
            float r = 9.2f;
            sites.Add(new WarpSite
            {
                Id = $"station_{sys.Id}",
                Name = sys.StationName ?? $"{sys.Name} Starport",
                Type = WarpSiteType.Station,
                Subtitle = "Safe Tether & Full Station Services",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r
            });
        }

        int belts = sys.BeltCount + (sov?.OreUpgradeLevel ?? 0);
        var ores = sys.AvailableOres();
        for (int i = 1; i <= belts; i++)
        {
            var oreSample = string.Join(", ", ores.Take(3).Select(o => ResourceCatalog.Ore(o).DisplayName));
            float a = baseAngle + 1.35f + i * 0.62f;
            float r = 11.5f + i * 2.8f;
            sites.Add(new WarpSite
            {
                Id = $"belt_{sys.Id}_{i}",
                Name = $"{sys.Name} Asteroid Belt {ToRoman(i)}",
                Type = WarpSiteType.AsteroidBelt,
                Subtitle = oreSample,
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r
            });
        }

        // Subzero Cryo Ice Field (available in every system including Helios Prime for immediate Frostbite ice mining)
        {
            float a = baseAngle - 2.15f;
            float r = 16.8f;
            sites.Add(new WarpSite
            {
                Id = $"ice_{sys.Id}_1",
                Name = $"{sys.Name} Glacial Ice Field",
                Type = WarpSiteType.IceField,
                Subtitle = "Subzero Ice Monoliths • Cold Arctic Space Fog",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r
            });
        }

        int anomCount = 2 + (sov?.AnomalyUpgradeLevel ?? 0);
        for (int i = 1; i <= anomCount; i++)
        {
            float a = baseAngle - 0.85f - i * 0.58f;
            float r = 14.0f + i * 3.6f;
            sites.Add(new WarpSite
            {
                Id = $"anom_{sys.Id}_{i}",
                Name = i == anomCount && sys.Security <= -0.65 ? "Abyssal Dreadnought Rally" : $"Pirate Anomaly {ToRoman(i)}",
                Type = WarpSiteType.CombatAnomaly,
                Subtitle = $"Hostile Fleet • Tier {Math.Clamp((int)Math.Round((1.2 - sys.Security) * 2.5), 1, 5)}",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r,
                DifficultyTier = i
            });
        }

        // 5 Hidden Deep-Space Sites (only revealed by scanning with an Explorer ship; stay on HUD permanently once scanned)
        string[] hiddenNames =
        {
            "Ancient Relic Vault",
            "Derelict Freighter Cache",
            "Encrypted Sleeper Archive",
            "Collapsed Vault Beacon",
            "Hidden Syndicate Dead-Drop"
        };
        for (int i = 1; i <= hiddenNames.Length; i++)
        {
            string siteId = $"stash_{sys.Id}_{i}";
            float a = baseAngle + 2.85f + (i - 1) * 0.42f;
            float r = 18.0f + i * 2.1f;
            sites.Add(new WarpSite
            {
                Id = siteId,
                Name = hiddenNames[i - 1],
                Type = WarpSiteType.StashSite,
                Subtitle = $"Hidden Signal • Tier {i} Multi-Million Vault",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r,
                DifficultyTier = i,
                Discovered = discoveredSiteIds != null && discoveredSiteIds.Contains(siteId)
            });
        }

        int mIdx = 0;
        foreach (var moon in sys.Moons)
        {
            mIdx++;
            float a = baseAngle + 2.3f + mIdx * 0.45f;
            float r = 21.0f + mIdx * 2.4f;
            sites.Add(new WarpSite
            {
                Id = $"moon_{moon.Id}",
                Name = moon.Name,
                Type = WarpSiteType.Moon,
                Subtitle = $"{ResourceCatalog.MoonOre(moon.OreType).DisplayName} ({moon.Richness:0.00}x)",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r,
                MoonId = moon.Id
            });
        }

        if (sys.IsConquerable)
        {
            float a = baseAngle - 2.2f;
            float r = 24.5f;
            sites.Add(new WarpSite
            {
                Id = $"sov_{sys.Id}",
                Name = $"{sys.Name} Sovereignty Beacon",
                Type = WarpSiteType.SovConquest,
                Subtitle = sov != null ? "Controlled by You" : "Contested — Clear & Claim",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r
            });
        }

        int gIdx = 0;
        int totalGates = Math.Max(1, sys.Connections.Count);
        foreach (var conn in sys.Connections)
        {
            if (!GalaxyMap.SystemById.TryGetValue(conn, out var dest)) continue;
            gIdx++;
            float a = baseAngle + (gIdx / (float)totalGates) * MathF.PI * 2f + 0.9f;
            float r = 16.5f + gIdx * 3.2f;
            sites.Add(new WarpSite
            {
                Id = $"gate_{sys.Id}_{conn}",
                Name = $"Jump Gate -> {dest.Name}",
                Type = WarpSiteType.Stargate,
                Subtitle = $"{dest.Region} [{dest.SecurityBandLabel} {FormatSec(dest.Security)}]",
                DistanceAu = r,
                SystemX = MathF.Cos(a) * r,
                SystemZ = MathF.Sin(a) * r,
                TargetSystemId = conn
            });
        }

        return sites;
    }

    private List<SpaceEntity> GenerateEntitiesForSite(StarSystemDef sys, WarpSite site, ConqueredSystemState? sov)
    {
        var list = new List<SpaceEntity>();
        var r = new Random(site.Id.GetHashCode());

        switch (site.Type)
        {
            case WarpSiteType.Station:
                list.Add(new SpaceEntity
                {
                    Id = $"citadel_{sys.Id}",
                    Name = site.Name,
                    Type = EntityType.Station,
                    X = 0f, Y = 0f, Z = -18f,
                    Radius = 7.5f + sys.CitadelTier * 1.6f
                });
                for (int i = 0; i < 4; i++)
                {
                    float a = i * MathF.PI * 0.5f + 0.4f;
                    list.Add(new SpaceEntity
                    {
                        Id = $"sentry_{i}",
                        Name = $"Starport Defense Sentry {i + 1}",
                        Type = EntityType.SentryTurret,
                        X = MathF.Cos(a) * 30f, Y = (i % 2 == 0 ? 5.5f : -5.5f), Z = -18f + MathF.Sin(a) * 30f,
                        Radius = 1.4f
                    });
                }
                SpawnInitialCitadelTraffic(list, 7.5f + sys.CitadelTier * 1.6f);
                break;

            case WarpSiteType.AsteroidBelt:
            {
                var ores = sys.AvailableOres().Where(o => !o.ToString().StartsWith("Ice")).ToList();
                if (ores.Count == 0) ores.Add(OreType.Veldite);
                int count = 14 + sys.CitadelTier * 2;
                double sizeBoost = 1.0 + (sov?.OreUpgradeLevel ?? 0) * 0.35;
                for (int i = 0; i < count; i++)
                {
                    float arc = -MathF.PI * 0.72f + (i / (float)(count - 1)) * MathF.PI * 1.44f;
                    float rad = 16f + (float)r.NextDouble() * 14f;
                    var ore = ores[r.Next(ores.Count)];
                    var oreInfo = ResourceCatalog.Ore(ore);
                    double baseVolumeM3 = 16_000.0 + r.NextDouble() * 8_000.0;
                    double totalVolumeM3 = baseVolumeM3 * sizeBoost;
                    int units = (int)Math.Max(100, Math.Round(totalVolumeM3 / oreInfo.VolumeM3));
                    list.Add(new SpaceEntity
                    {
                        Id = $"rock_{site.Id}_{i}",
                        Name = $"{oreInfo.DisplayName} Asteroid",
                        Type = EntityType.Asteroid,
                        X = MathF.Cos(arc) * rad,
                        Y = ((float)r.NextDouble() - 0.5f) * 6.5f,
                        Z = MathF.Sin(arc) * rad - 8f,
                        Radius = 1.8f + (float)r.NextDouble() * 2.2f,
                        OreType = ore,
                        RemainingUnits = units,
                        MaxUnits = units,
                        Seed = (float)(r.NextDouble() * 100.0)
                    });
                }
                // Massive decorative orbitable rock centerpiece in every Ore Anomaly
                list.Add(new SpaceEntity
                {
                    Id = $"anom_rock_{site.Id}",
                    Name = "Colossal Drift Megalith",
                    Type = EntityType.Landmark,
                    X = 0f, Y = -2.0f, Z = -28f,
                    Radius = 9.0f
                });
                int beltRats = sys.Security <= 0.0 ? 2 : 1;
                for (int i = 0; i < beltRats; i++)
                {
                    float spawnX = beltRats == 1 ? 24f : (i == 0 ? -18f : 18f);
                    float spawnZ = sys.Security >= 0.5 ? -24f : -20f;
                    list.Add(CreatePirateRat(sys, spawnX, 2f, spawnZ, 1, false));
                }
                AddOuterRimNpcMiners(list, r, site.Id);
                break;
            }

            case WarpSiteType.IceField:
            {
                // Subzero Cryo Ice Field Monoliths
                int count = 16 + r.Next(8);
                OreType iceType = sys.Security switch
                {
                    > 0.4 => OreType.IceGlacier,
                    > 0.0 => OreType.IceClearicing,
                    > -0.5 => OreType.IceBlueGlaze,
                    _ => OreType.IceDarkGlaze
                };
                var iceInfo = ResourceCatalog.Ore(iceType);
                for (int i = 0; i < count; i++)
                {
                    float arc = -MathF.PI * 0.85f + (i / (float)(count - 1)) * MathF.PI * 1.70f;
                    float rad = 18f + (float)r.NextDouble() * 18f;
                    int units = 2_200 + r.Next(2_800);
                    list.Add(new SpaceEntity
                    {
                        Id = $"ice_{site.Id}_{i}",
                        Name = iceInfo.DisplayName,
                        Type = EntityType.Asteroid,
                        X = MathF.Cos(arc) * rad,
                        Y = ((float)r.NextDouble() - 0.5f) * 8.5f,
                        Z = MathF.Sin(arc) * rad - 6f,
                        Radius = 2.4f + (float)r.NextDouble() * 3.2f,
                        OreType = iceType,
                        RemainingUnits = units,
                        MaxUnits = units,
                        Seed = (float)(r.NextDouble() * 100.0)
                    });
                }
                // Massive decorative orbitable cryo rock centerpiece in Ice Field
                list.Add(new SpaceEntity
                {
                    Id = $"anom_rock_{site.Id}",
                    Name = "Colossal Cryo Megalith",
                    Type = EntityType.Landmark,
                    X = 0f, Y = -2.0f, Z = -28f,
                    Radius = 9.0f
                });
                if (sys.Security <= 0.4)
                {
                    int rats = sys.Security <= 0.0 ? 2 : 1;
                    for (int i = 0; i < rats; i++)
                        list.Add(CreatePirateRat(sys, (i == 0 ? -18f : 18f), 3f, -22f, 1, false));
                }
                AddOuterRimNpcMiners(list, r, site.Id);
                break;
            }

            case WarpSiteType.CombatAnomaly:
            {
                // Massive orbitable decorative rock-fortress centerpiece for Combat Anomalies
                list.Add(new SpaceEntity
                {
                    Id = $"anom_combat_{site.Id}",
                    Name = sys.Security <= 0.0 ? "Colossal Void Relay Monolith" : "Colossal Pirate Relay Bastion",
                    Type = EntityType.Landmark,
                    X = 0f, Y = 0f, Z = -14f,
                    Radius = 8.5f
                });
                // Wave 1 of 3: Scale ship count by system security (Core-Sec +0.7..+1.0 is beginner-friendly)
                var wave1Roles = sys.Security >= 0.7
                    ? new List<EnemyRole> { EnemyRole.Interceptor, EnemyRole.Skirmisher }
                    : new List<EnemyRole> { EnemyRole.Interceptor, EnemyRole.Skirmisher, EnemyRole.Brawler };
                if (sys.Security < 0.7 && site.DifficultyTier >= 2) wave1Roles.Add(EnemyRole.Sniper);
                if (sys.Security <= 0.0 && site.DifficultyTier >= 3) wave1Roles.Add(EnemyRole.Ewar);
                for (int i = 0; i < wave1Roles.Count; i++)
                {
                    float a = (i / (float)wave1Roles.Count) * MathF.PI * 2f;
                    int tier = sys.Security >= 0.7 ? 1 : Math.Max(1, site.DifficultyTier - 1);
                    float dist = wave1Roles[i] is EnemyRole.Sniper or EnemyRole.Ewar ? 24f : 18f;
                    var rat = CreatePirateRatWithRole(sys, MathF.Cos(a) * dist, ((float)r.NextDouble() - 0.5f) * 3f, MathF.Sin(a) * dist - 12f, tier, wave1Roles[i]);
                    if (sys.Security >= 0.7) { rat.Dps *= 0.52f; rat.Shield *= 0.65f; rat.MaxShield *= 0.65f; rat.Armor *= 0.65f; rat.MaxArmor *= 0.65f; rat.Hull *= 0.65f; rat.MaxHull *= 0.65f; }
                    list.Add(rat);
                }
                break;
            }

            case WarpSiteType.StashSite:
                // Massive orbitable Ancient Relic Megastructure with vaults hidden inside/around its alcoves
                list.Add(new SpaceEntity
                {
                    Id = $"anom_relic_{site.Id}",
                    Name = $"{site.Name} Megastructure",
                    Type = EntityType.Landmark,
                    X = 0f, Y = 0f, Z = -16f,
                    Radius = 11.5f
                });
                for (int i = 0; i < 3; i++)
                {
                    var loot = new Dictionary<LootItemType, int>
                    {
                        [LootItemType.AncientCore] = 2 + r.Next(3),
                        [LootItemType.FactionDatacore] = 1 + r.Next(2),
                        [LootItemType.CovertChip] = (sys.Security <= 0.2 || site.DifficultyTier >= 4) ? (1 + r.Next(2)) : 1
                    };
                    long baseCacheCr = sys.Security > 0.4
                        ? 45_000L + site.DifficultyTier * 20_000L
                        : (sys.Security > 0.0 ? 160_000L + site.DifficultyTier * 60_000L : 420_000L + site.DifficultyTier * 140_000L);
                    // Hide each vault in a different alcove/bay around and inside the megastructure so players hunt for them
                    float baseAng = i * (MathF.PI * 2f / 3f) + (float)(r.NextDouble() * 0.75 + 0.35);
                    float vaultDist = 9.2f + (float)(r.NextDouble() * 5.2);
                    float vaultY = i switch { 0 => 5.2f + (float)(r.NextDouble() * 2.2), 1 => -4.8f - (float)(r.NextDouble() * 2.0), _ => ((float)r.NextDouble() - 0.5f) * 3.5f };
                    list.Add(new SpaceEntity
                    {
                        Id = $"vault_{i}",
                        Name = i == 0 ? $"{site.Name} Core" : $"Encrypted Vault Cache {i}",
                        Type = EntityType.Stash,
                        X = MathF.Cos(baseAng) * vaultDist,
                        Y = vaultY,
                        Z = -16f + MathF.Sin(baseAng) * vaultDist,
                        Radius = 1.6f,
                        LootItems = loot,
                        LootCredits = (long)(baseCacheCr * sys.MarketPriceMultiplier * (1.6 - sys.Security * 0.45))
                    });
                }
                break;

            case WarpSiteType.Moon:
                list.Add(new SpaceEntity
                {
                    Id = $"moon_node_{site.MoonId}",
                    Name = site.Name,
                    Type = EntityType.MoonNode,
                    X = 0f, Y = 0f, Z = -26f,
                    Radius = 9.5f,
                    MoonId = site.MoonId
                });
                break;

            case WarpSiteType.SovConquest:
                list.Add(new SpaceEntity
                {
                    Id = $"sov_beacon_{sys.Id}",
                    Name = $"{sys.Name} Sovereignty Hub",
                    Type = EntityType.SovBeacon,
                    X = 0f, Y = 0f, Z = -16f,
                    Radius = 3.8f,
                    CrackProgress = sov != null ? 1f : 0f
                });
                if (sov == null)
                {
                    bool deepVoid = sys.Security <= -0.65;
                    var sovRoles = deepVoid
                        ? new[] { EnemyRole.Commander, EnemyRole.Logistics, EnemyRole.Ewar, EnemyRole.Sniper, EnemyRole.Brawler, EnemyRole.Interceptor }
                        : new[] { EnemyRole.Commander, EnemyRole.Logistics, EnemyRole.Brawler, EnemyRole.Skirmisher, EnemyRole.Interceptor };
                    if (sys.Id == "apex_throne")
                    {
                        // FINAL BOSS ARENA: Stationary Gothic Fortress Structure + 5-min wave assault + massive inescapable forcefield
                        var boss = CreatePirateRatWithRole(sys, 0f, 0f, -16f, 4, EnemyRole.Dreadnought);
                        boss.Id = "final_boss_obsidian_sovereign";
                        boss.Name = "The Obsidian Sovereign [FINAL BOSS]";
                        boss.IsFinalBossStructure = true;
                        boss.IsDreadnought = true;
                        boss.Radius = 15.0f;
                        boss.Shield = 120_000f; boss.MaxShield = 120_000f;
                        boss.Armor = 160_000f; boss.MaxArmor = 160_000f;
                        boss.Hull = 120_000f; boss.MaxHull = 120_000f;
                        boss.AttackRangeKm = 150f;
                        boss.ScramStrength = 99;
                        boss.SpeedMs = 0f;
                        list.Add(boss);

                        // Activate inescapable arena state
                        State.FinalBossArenaActive = true;
                        State.FinalBossWaveTimer = 300f; // Solid 5 minutes of enemy waves
                        State.FinalBossSpawnCooldown = 6f;
                        State.FinalBossForcefieldRadius = 140f; // Massive playable arena inside forcefield
                        State.FinalBossCenterX = 0f;
                        State.FinalBossCenterY = 0f;
                        State.FinalBossCenterZ = -16f;
                        State.FinalBossWavesSpawned = 0;
                        ShowToast("FINAL BOSS ARENA LOCKED! INESCAPABLE FORCEFIELD DEPLOYED — SURVIVE 5 MIN & DESTROY THE OBSIDIAN SOVEREIGN!");
                        AppendLog("FINAL BOSS ARENA: The Obsidian Sovereign has locked the grid with an inescapable forcefield, bubble, tackle, and stasis web!", 0xFFEF4444);
                    }
                    else
                    {
                        for (int i = 0; i < sovRoles.Length; i++)
                        {
                            float a = i * (MathF.PI * 2f / sovRoles.Length);
                            list.Add(CreatePirateRatWithRole(sys, MathF.Cos(a) * 18f, 1.5f, -16f + MathF.Sin(a) * 18f, deepVoid ? 3 : 2, sovRoles[i]));
                        }
                    }
                }
                break;

            case WarpSiteType.Stargate:
                list.Add(new SpaceEntity
                {
                    Id = $"stargate_{site.TargetSystemId}",
                    Name = site.Name,
                    Type = EntityType.Stargate,
                    X = 0f, Y = 0f, Z = -16f,
                    Radius = 6.2f,
                    TargetSystemId = site.TargetSystemId
                });
                SpawnInitialStargateTraffic(list);
        // Core-Sec Aegis protection (stationary Police at High-Sec gates ONLY; no police in Low/Void-Sec)
        if (sys.Security >= 0.5)
        {
            list.Add(new SpaceEntity
            {
                Id = $"aegis_l_{site.Id}",
                Name = "Aegis Gate Sentry I",
                Type = EntityType.SentryTurret,
                X = -9f, Y = 1.2f, Z = -14f,
                Radius = 1.4f
            });
            list.Add(new SpaceEntity
            {
                Id = $"aegis_r_{site.Id}",
                Name = "Aegis Gate Sentry II",
                Type = EntityType.SentryTurret,
                X = 9f, Y = -1.0f, Z = -14f,
                Radius = 1.4f
            });
            list.Add(CreatePoliceShip($"police_gate_1_{site.Id}", "AEGIS Gate Police I", "GUNNER", -11.5f, 0.8f, -10.5f));
            list.Add(CreatePoliceShip($"police_gate_2_{site.Id}", "AEGIS Gate Police II", "GUNNER", 11.5f, -0.6f, -10.5f));
            // Rare (18%) bold pirate skirmish at High-Sec gates — AEGIS Police immediately engage them
            if (r.NextDouble() < 0.18)
            {
                var raider1 = CreatePirateRat(sys, -4.5f, 1.2f, -3.5f, 1, false);
                raider1.Name = "Pirate Gate Raider";
                list.Add(raider1);
                if (r.NextDouble() < 0.45)
                {
                    var raider2 = CreatePirateRat(sys, 5.0f, -0.8f, -4.5f, 1, false);
                    raider2.Name = "Pirate Gate Raider";
                    list.Add(raider2);
                }
            }
        }
                else if (sys.Security >= 0.1)
                {
                    double defReduction = (sov?.DefenseLevel ?? 0) * 0.16;
                    if (r.NextDouble() < (0.52 - defReduction))
                    {
                        var tackler = CreatePirateRat(sys, -5.5f, 1.0f, -6f, 2, false);
                        tackler.ScramStrength = 2;
                        tackler.Name = "Gatecamp Tackler";
                        list.Add(tackler);
                        list.Add(CreatePirateRat(sys, 6.5f, -0.5f, -8f, 3, false));
                        if (r.NextDouble() < 0.5)
                            list.Add(CreatePirateRat(sys, 0f, 1.5f, -15f, 3, false));
                    }
                }
                else
                {
                    double defReduction = (sov?.DefenseLevel ?? 0) * 0.25;
                    bool deepVoid = sys.Security <= -0.65;
                    bool isApexThrone = sys.Id == "apex_throne";
                    double campChance = (isApexThrone ? 1.0 : deepVoid ? 0.90 : 0.75) - defReduction;
                    if (r.NextDouble() < campChance)
                    {
                        float bubbleRad = deepVoid ? 16f : 14f;
                        list.Add(new SpaceEntity
                        {
                            Id = $"bubble_{site.Id}",
                            Name = "Warp Disruption Bubble",
                            Type = EntityType.WarpBubble,
                            X = 0f, Y = 0f, Z = -6f,
                            Radius = bubbleRad,
                            BubbleRadius = bubbleRad,
                            Shield = deepVoid ? 1_200f : 480f, MaxShield = deepVoid ? 1_200f : 480f,
                            Armor = deepVoid ? 1_100f : 450f, MaxArmor = deepVoid ? 1_100f : 450f,
                            Hull = deepVoid ? 1_400f : 650f, MaxHull = deepVoid ? 1_400f : 650f,
                            BountyCr = 65_000L
                        });
                        var tackler = CreatePirateRat(sys, -5.0f, 0.8f, -5.0f, deepVoid ? 4 : 2, false);
                        tackler.ScramStrength = deepVoid ? 3 : 2;
                        tackler.Name = "Gatecamp Tackler";
                        list.Add(tackler);
                        int campers = deepVoid ? 4 : 3;
                        for (int i = 1; i <= campers; i++)
                        {
                            float ang = (i / (float)campers) * MathF.PI * 2f;
                            bool bossCamp = (i == 1) && (isApexThrone || deepVoid);
                            list.Add(CreatePirateRat(sys, MathF.Cos(ang) * 9.5f, 1.0f, -8f + MathF.Sin(ang) * 8.5f, deepVoid ? 4 : 3, bossCamp));
                        }
                    }
                }
                break;
        }

        // Guarantee a clean central landing zone at (0, 0) in asteroid fields so player never lands inside an ore rock
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.Type != EntityType.Asteroid) continue;
            float minClear = e.Radius + 9.5f;
            float d = MathF.Sqrt(e.X * e.X + e.Z * e.Z);
            if (d < minClear)
            {
                float nx = d > 0.01f ? e.X / d : MathF.Cos(i * 1.37f);
                float nz = d > 0.01f ? e.Z / d : MathF.Sin(i * 1.37f);
                e.X = nx * minClear;
                e.Z = nz * minClear;
            }
        }

        // Guarantee minimum separation between spawned NPC ships so large hulls never overlap
        for (int pass = 0; pass < 4; pass++)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Type != EntityType.PirateRat) continue;
                for (int j = i + 1; j < list.Count; j++)
                {
                    if (list[j].Type != EntityType.PirateRat) continue;
                    var a = list[i]; var b = list[j];
                    float minSep = (a.Radius + b.Radius) * 5.2f + 4.0f;
                    float dx = b.X - a.X, dz = b.Z - a.Z;
                    float d = MathF.Sqrt(dx * dx + dz * dz);
                    if (d < minSep)
                    {
                        float nx = d > 0.01f ? dx / d : 1f;
                        float nz = d > 0.01f ? dz / d : 0f;
                        float push = (minSep - d) * 0.55f;
                        a.X -= nx * push; a.Z -= nz * push;
                        b.X += nx * push; b.Z += nz * push;
                    }
                }
            }
        }

        if (site.Id.StartsWith("anom_", StringComparison.Ordinal))
        {
            list.RemoveAll(e => e.Type == EntityType.NpcMiner || (e.Type == EntityType.NpcAlly && !e.IsWingman) || e.IsPolice);
        }
        if (State?.WingmanHired == true)
        {
            foreach (var ratEnt in list)
            {
                if (ratEnt.Type == EntityType.PirateRat && !ratEnt.IsPolice)
                {
                    ratEnt.Shield *= 1.35f; ratEnt.MaxShield *= 1.35f;
                    ratEnt.Armor *= 1.35f; ratEnt.MaxArmor *= 1.35f;
                    ratEnt.Hull *= 1.35f; ratEnt.MaxHull *= 1.35f;
                    ratEnt.Dps *= 1.25f;
                    ratEnt.BountyCr = (long)(ratEnt.BountyCr * 1.25);
                }
            }
        }
        DeduplicateFleetHullShapes(list);
        return list;
    }

    private SpaceEntity CreatePirateRat(StarSystemDef sys, float x, float y, float z, int tier, bool isBoss)
    {
        if (isBoss && sys.Id == "apex_throne")
            return CreatePirateRatWithRole(sys, x, y, z, tier, EnemyRole.Dreadnought);
        if (isBoss)
            return CreatePirateRatWithRole(sys, x, y, z, tier, EnemyRole.Commander);

        var role = _rng.Next(5) switch
        {
            0 => EnemyRole.Interceptor,
            1 => EnemyRole.Skirmisher,
            2 => EnemyRole.Brawler,
            3 => EnemyRole.Sniper,
            _ => sys.Security <= 0.4 ? EnemyRole.Ewar : EnemyRole.Skirmisher
        };
        return CreatePirateRatWithRole(sys, x, y, z, tier, role);
    }

    private SpaceEntity CreatePirateRatWithRole(StarSystemDef sys, float x, float y, float z, int tier, EnemyRole role)
    {
        if (role == EnemyRole.Dreadnought)
        {
            float capScale = 1f + Math.Max(0f, (float)(-0.65 - sys.Security)) * 2.2f;
            return new SpaceEntity
            {
                Id = $"dread_{Guid.NewGuid():N}"[..12],
                Name = sys.Id == "apex_throne" ? "Voidforge Sovereign Dreadnought" : "Abyssal Dreadnought",
                Type = EntityType.PirateRat,
                Role = EnemyRole.Dreadnought,
                WeaponDamageType = DamageType.Thermal,
                ArmorPenetration = 0.45f,
                SignatureRadius = 1400f,
                IsDreadnought = true,
                X = x, Y = y, Z = z,
                Radius = 5.4f,
                Shield = 72_000f * capScale, MaxShield = 72_000f * capScale,
                Armor = 68_000f * capScale, MaxArmor = 68_000f * capScale,
                Hull = 60_000f * capScale, MaxHull = 60_000f * capScale,
                Dps = 2_450f * capScale,
                AttackRangeKm = 9999f,
                BountyCr = (long)(12_500_000L * capScale),
                SpeedMs = 0f,
                ShipShapeId = 8
            };
        }

        bool isBoss = role == EnemyRole.Commander;
        float danger = sys.Security >= 0.5
            ? Math.Max(0.45f, (float)(1.25 - sys.Security))
            : sys.Security >= 0.1
                ? (float)(1.85 - sys.Security * 0.9)
                : (float)(2.45 - sys.Security * 1.35);
        float mult = danger * (1f + (tier - 1) * 0.45f) * (isBoss ? 2.15f : 1f);

        int shapeId = role switch
        {
            EnemyRole.Interceptor => 10,
            EnemyRole.Skirmisher or EnemyRole.Ewar => 9,
            EnemyRole.Logistics => 6,
            _ => 11
        };
        float hpMult = role switch
        {
            EnemyRole.Interceptor => 0.78f,
            EnemyRole.Sniper => 0.85f,
            EnemyRole.Ewar => 0.88f,
            EnemyRole.Logistics => 1.05f,
            EnemyRole.Brawler => 1.25f,
            EnemyRole.Commander => 1.35f,
            _ => 1.0f
        };
        float spdMult = role switch
        {
            EnemyRole.Interceptor => 1.28f,
            EnemyRole.Skirmisher => 1.12f,
            EnemyRole.Ewar => 1.02f,
            EnemyRole.Logistics => 0.96f,
            EnemyRole.Sniper => 0.90f,
            EnemyRole.Brawler => 0.84f,
            _ => 0.92f
        };
        float dpsRoleMult = role switch
        {
            EnemyRole.Logistics => 0.35f,
            EnemyRole.Ewar => 0.55f,
            EnemyRole.Interceptor => 0.88f,
            EnemyRole.Sniper => 1.12f,
            EnemyRole.Brawler => 1.05f,
            _ => 1.0f
        };
        float rngBonus = role switch
        {
            EnemyRole.Sniper => 14f,
            EnemyRole.Ewar => 10f,
            EnemyRole.Logistics => 8f,
            EnemyRole.Brawler => 3f,
            EnemyRole.Skirmisher => 2f,
            _ => 0f
        };
        float sigRadius = role switch
        {
            EnemyRole.Interceptor => 38f,
            EnemyRole.Skirmisher => 62f,
            EnemyRole.Ewar => 78f,
            EnemyRole.Logistics => 95f,
            EnemyRole.Sniper => 88f,
            EnemyRole.Brawler => 130f,
            EnemyRole.Commander => 210f,
            _ => 85f
        };
        var dmgType = role switch
        {
            EnemyRole.Interceptor => DamageType.EM,
            EnemyRole.Skirmisher => DamageType.Thermal,
            EnemyRole.Sniper => DamageType.Kinetic,
            EnemyRole.Brawler => DamageType.Explosive,
            EnemyRole.Ewar => DamageType.EM,
            EnemyRole.Logistics => DamageType.Thermal,
            EnemyRole.Commander => DamageType.Kinetic,
            _ => DamageType.Thermal
        };
        float armorPen = role switch
        {
            EnemyRole.Sniper => 0.35f,
            EnemyRole.Commander => 0.28f,
            EnemyRole.Brawler => 0.22f,
            _ => 0.12f
        };
        float radBase = isBoss ? 2.8f : role switch
        {
            EnemyRole.Brawler => 1.75f,
            EnemyRole.Logistics or EnemyRole.Sniper => 1.60f,
            EnemyRole.Skirmisher or EnemyRole.Ewar => 1.50f,
            _ => 1.35f
        };

        string name = role switch
        {
            EnemyRole.Commander => "Syndicate Commander",
            EnemyRole.Logistics => sys.Security <= 0.0 ? "Void Logistics Cruiser" : "Syndicate Repair Frigate",
            EnemyRole.Ewar => sys.Security <= 0.0 ? "Abyssal Sensor Disruptor" : "Pirate EWAR Jammer",
            EnemyRole.Sniper => sys.Security <= 0.0 ? "Void-Lance Sniper" : "Longbow Rail-Hunter",
            EnemyRole.Interceptor => sys.Security >= 0.5 ? "Onyx Fang" : (sys.Security >= 0.1 ? "Cinder Fang" : "Obsidian Stalker"),
            EnemyRole.Skirmisher => sys.Security >= 0.5 ? "Viper-Bane Mantis" : (sys.Security >= 0.1 ? "Razor Mantis" : "Abyssal Mantis"),
            _ => sys.Security >= 0.5 ? "Rustclaw Gunship" : (sys.Security >= 0.1 ? "Blood-Iron Ravager" : "Void-Reaver Cruiser")
        };

        float dpsBase = sys.Security >= 0.5
            ? 21.5f + (float)(1.0 - sys.Security) * 5.0f
            : sys.Security >= 0.1
                ? 28.0f + (float)(0.4 - sys.Security) * 30.0f
                : 46.0f + (float)(-sys.Security) * 42.0f;
        float ratDps = dpsBase * (1f + (tier - 1) * 0.32f) * (isBoss ? 1.85f : 1f) * dpsRoleMult;

        return new SpaceEntity
        {
            Id = $"rat_{Guid.NewGuid():N}"[..12],
            Name = name,
            Type = EntityType.PirateRat,
            Role = role,
            WeaponDamageType = dmgType,
            ArmorPenetration = armorPen,
            SignatureRadius = sigRadius,
            IsDreadnought = false,
            X = x, Y = y, Z = z,
            Radius = radBase,
            Shield = 240f * mult * hpMult, MaxShield = 240f * mult * hpMult,
            Armor = 210f * mult * hpMult, MaxArmor = 210f * mult * hpMult,
            Hull = 190f * mult * hpMult, MaxHull = 190f * mult * hpMult,
            Dps = ratDps,
            AttackRangeKm = (isBoss ? 28f : 20f) + rngBonus,
            BountyCr = (long)(12_000L * mult * sys.MarketPriceMultiplier * (role is EnemyRole.Logistics or EnemyRole.Ewar ? 1.25f : 1f)),
            SpeedMs = (isBoss ? 155f : 235f) * spdMult,
            ShipShapeId = shapeId,
            Seed = (float)(_rng.NextDouble() * 100.0),
            AiStrafeDir = _rng.NextDouble() < 0.5 ? -1f : 1f,
            AiFireCooldown = 0.8f + (float)_rng.NextDouble() * 1.0f,
            AiVertOffset = ((float)_rng.NextDouble() - 0.5f) * 6f,
            EwarCooldown = 2.5f + (float)_rng.NextDouble() * 2.5f,
            RepairCooldown = 1.5f + (float)_rng.NextDouble() * 1.5f
        };
    }

    // ===================== HELPERS =====================

    private static bool IsFriendlyTarget(SpaceEntity e) =>
        e.Type == EntityType.NpcMiner || e.Type == EntityType.NpcAlly;

    private static bool IsHostileTarget(SpaceEntity e) =>
        e.Type == EntityType.PirateRat || e.Type == EntityType.WarpBubble;

    private SpaceEntity? ResolveHostileTarget(GameState s, FittedModuleState m)
    {
        if (m.TargetEntityId != null)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == m.TargetEntityId &&
                (IsHostileTarget(e) || (s.FriendlyFireWarningAccepted && IsFriendlyTarget(e))));
            if (t != null) return t;
        }
        if (s.SelectedEntityId != null)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId &&
                (IsHostileTarget(e) || (s.FriendlyFireWarningAccepted && IsFriendlyTarget(e))));
            if (t != null) return t;
        }
        foreach (var id in s.LockedEntityIds)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == id && IsHostileTarget(e));
            if (t != null) return t;
        }
        return s.Entities
            .Where(e => IsHostileTarget(e))
            .OrderBy(e => Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) - e.Radius))
            .FirstOrDefault();
    }

    private SpaceEntity? ResolveTarget(GameState s, FittedModuleState m, EntityType desiredType)
    {
        if (m.TargetEntityId != null)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == m.TargetEntityId && e.Type == desiredType);
            if (t != null) return t;
        }
        if (s.SelectedEntityId != null)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == s.SelectedEntityId && e.Type == desiredType);
            if (t != null) return t;
        }
        foreach (var id in s.LockedEntityIds)
        {
            var t = s.Entities.FirstOrDefault(e => e.Id == id && e.Type == desiredType);
            if (t != null) return t;
        }
        return s.Entities
            .Where(e => e.Type == desiredType && (desiredType != EntityType.Asteroid || e.RemainingUnits > 0))
            .OrderBy(e => Math.Max(0f, Dist(s.ShipX, s.ShipY, s.ShipZ, e.X, e.Y, e.Z) - e.Radius))
            .FirstOrDefault();
    }

    private static void UpsertBeam(GameState s, string id, float fx, float fy, float fz, float tx, float ty, float tz,
        float r, float g, float b, float width, bool isMining, float ttl, bool isElectric = false, bool isSwirl = false)
    {
        var existing = s.Beams.FirstOrDefault(x => x.Id == id);
        if (existing != null)
        {
            existing.FromX = fx; existing.FromY = fy; existing.FromZ = fz;
            existing.ToX = tx; existing.ToY = ty; existing.ToZ = tz;
            existing.R = r; existing.G = g; existing.B = b;
            existing.Width = width; existing.IsMining = isMining; existing.IsElectric = isElectric; existing.IsSwirl = isSwirl; existing.Ttl = ttl;
        }
        else
        {
            s.Beams.Add(new ActiveBeamVfx
            {
                Id = id, FromX = fx, FromY = fy, FromZ = fz, ToX = tx, ToY = ty, ToZ = tz,
                R = r, G = g, B = b, Width = width, IsMining = isMining, IsElectric = isElectric, IsSwirl = isSwirl, Ttl = ttl
            });
        }
    }

    private void TickFinalBossArena(GameState s, float dt)
    {
        if (!s.FinalBossArenaActive) return;

        var boss = s.Entities.FirstOrDefault(e => e.IsFinalBossStructure);
        if (boss == null)
        {
            // Boss destroyed! Victory!
            s.FinalBossArenaActive = false;
            s.FinalBossWebbed = false;
            s.FinalBossDefeated = true;
            s.Credits += 250_000_000L;
            ShowToast("VICTORY! THE OBSIDIAN SOVEREIGN HAS FALLEN! +250,000,000 CR BOUNTY!");
            AppendLog("FINAL BOSS DEFEATED! The Obsidian Sovereign's forcefield collapsed! You earned 250,000,000 CR!", 0xFFFFD700);
            return;
        }

        // Keep boss permanently anchored & stationary
        boss.X = s.FinalBossCenterX;
        boss.Y = s.FinalBossCenterY;
        boss.Z = s.FinalBossCenterZ;
        boss.LastVx = 0f; boss.LastVz = 0f;

        // Permanently Bubble, Tackle, and Web the player while the structure stands
        s.InWarpBubble = true;
        s.WarpScrambleStrength = Math.Max(s.WarpScrambleStrength, 99);
        s.FinalBossWebbed = true;

        // Enforce massive inescapable forcefield dome
        float dx = s.ShipX - s.FinalBossCenterX;
        float dy = s.ShipY - s.FinalBossCenterY;
        float dz = s.ShipZ - s.FinalBossCenterZ;
        float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        float maxR = s.FinalBossForcefieldRadius - 2.0f;
        if (dist > maxR && dist > 0.001f)
        {
            float scale = maxR / dist;
            s.ShipX = s.FinalBossCenterX + dx * scale;
            s.ShipY = s.FinalBossCenterY + dy * scale;
            s.ShipZ = s.FinalBossCenterZ + dz * scale;
        }

        // 5-Minute continuous enemy wave spawner
        if (s.FinalBossWaveTimer > 0f)
        {
            float prev = s.FinalBossWaveTimer;
            s.FinalBossWaveTimer = Math.Max(0f, s.FinalBossWaveTimer - dt);
            s.FinalBossSpawnCooldown -= dt;

            int activeAdds = s.Entities.Count(e => e.Type == EntityType.PirateRat && !e.IsFinalBossStructure);
            if (s.FinalBossSpawnCooldown <= 0f && activeAdds < 10)
            {
                s.FinalBossSpawnCooldown = 18f;
                s.FinalBossWavesSpawned++;
                var sys = s.CurrentSystem;
                var waveRoles = new[] { EnemyRole.Interceptor, EnemyRole.Brawler, EnemyRole.Ewar, EnemyRole.Logistics, EnemyRole.Sniper };
                int count = Math.Min(4, 10 - activeAdds);
                for (int i = 0; i < count; i++)
                {
                    float ang = (float)(_rng.NextDouble() * Math.PI * 2.0);
                    float spawnR = boss.Radius + 10f + (float)_rng.NextDouble() * 8f;
                    var role = waveRoles[(s.FinalBossWavesSpawned + i) % waveRoles.Length];
                    s.Entities.Add(CreatePirateRatWithRole(sys,
                        boss.X + MathF.Cos(ang) * spawnR,
                        boss.Y + ((float)_rng.NextDouble() - 0.5f) * 6f,
                        boss.Z + MathF.Sin(ang) * spawnR,
                        3, role));
                }
                AppendLog($"FINAL BOSS WAVE #{s.FinalBossWavesSpawned}: {count} Void-Sec warships launched from The Obsidian Sovereign!", 0xFFFAAD3F);
            }

            if (prev > 0f && s.FinalBossWaveTimer <= 0f)
            {
                ShowToast("5-MINUTE ASSAULT SURVIVED! BOSS HANGARS EXHAUSTED — DESTROY THE OBSIDIAN SOVEREIGN!");
                AppendLog("The Obsidian Sovereign's launch bays are exhausted! Destroy the structure to collapse the forcefield!", 0xFF22C55E);
            }
        }
    }

    public bool IsWarpDisrupted(GameState s) =>
        s.InWarpBubble || s.WarpScrambleStrength > s.PlayerWarpStability();

    private void AppendLog(string msg, uint colorHex)
    {
        State.Logs.Insert(0, new CombatLogEntry
        {
            TimestampMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Message = msg,
            ColorHex = colorHex
        });
        if (State.Logs.Count > 60) State.Logs.RemoveRange(60, State.Logs.Count - 60);
    }

    public void ShowToast(string msg)
    {
        State.StatusToast = msg;
        State.StatusToastTtl = 3.2f;
    }

    public static float Dist(float x1, float y1, float z1, float x2, float y2, float z2)
    {
        float dx = x2 - x1, dy = y2 - y1, dz = z2 - z1;
        return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);

    private static float NormalizeAngle(float a)
    {
        while (a > MathF.PI) a -= MathF.PI * 2f;
        while (a < -MathF.PI) a += MathF.PI * 2f;
        return a;
    }

    private static float LerpAngle(float a, float b, float t) => a + NormalizeAngle(b - a) * Math.Clamp(t, 0f, 1f);

    private static string ToRoman(int n) => n switch
    {
        1 => "I", 2 => "II", 3 => "III", 4 => "IV", 5 => "V",
        6 => "VI", 7 => "VII", 8 => "VIII", 9 => "IX", 10 => "X",
        _ => n.ToString()
    };

    public static string FormatCr(long amount) => amount switch
    {
        >= 1_000_000_000L => $"{amount / 1_000_000_000.0:0.00}B CR",
        >= 1_000_000L     => $"{amount / 1_000_000.0:0.00}M CR",
        >= 1_000L         => $"{amount / 1_000.0:0.0}K CR",
        _                 => $"{amount:N0} CR"
    };

    public static string FormatSec(double sec)
    {
        string s = sec.ToString("+0.0;-0.0;0.0");
        return s == "+0.0" ? "0.0" : s;
    }

    public static string FormatDuration(long seconds)
    {
        if (seconds < 60) return $"{seconds}s";
        if (seconds < 3600) return $"{seconds / 60}m {seconds % 60}s";
        return $"{seconds / 3600}h {(seconds % 3600) / 60}m";
    }

    // ===================== LOCALIZED STATION HANGARS & SINGULARITY FREIGHTER =====================

    private static void InitStationHangars(GameState s)
    {
        if (s.StationHangars.Count == 0 &&
            (s.HangarOres.Values.Any(v => v > 0) || s.HangarMinerals.Values.Any(v => v > 0) ||
             s.HangarMoonOres.Values.Any(v => v > 0) || s.HangarLoot.Values.Any(v => v > 0)))
        {
            string homeId = string.IsNullOrWhiteSpace(s.HomeCitadelSystemId) ? s.CurrentSystemId : s.HomeCitadelSystemId;
            s.StationHangars[homeId] = new StationHangarStorage
            {
                Ores = new Dictionary<OreType, int>(s.HangarOres),
                Minerals = new Dictionary<MineralType, int>(s.HangarMinerals),
                MoonOres = new Dictionary<MoonOreType, int>(s.HangarMoonOres),
                Loot = new Dictionary<LootItemType, int>(s.HangarLoot)
            };
        }
        LoadActiveStationHangar(s, s.CurrentSystemId);
    }

    private static void SaveCurrentStationHangar(GameState s, string? systemId = null)
    {
        string sysId = systemId ?? s.CurrentSystemId;
        s.StationHangars[sysId] = new StationHangarStorage
        {
            Ores = new Dictionary<OreType, int>(s.HangarOres),
            Minerals = new Dictionary<MineralType, int>(s.HangarMinerals),
            MoonOres = new Dictionary<MoonOreType, int>(s.HangarMoonOres),
            Loot = new Dictionary<LootItemType, int>(s.HangarLoot)
        };
    }

    private static void LoadActiveStationHangar(GameState s, string systemId)
    {
        if (!s.StationHangars.TryGetValue(systemId, out var h))
        {
            h = new StationHangarStorage();
            s.StationHangars[systemId] = h;
        }
        s.HangarOres = new Dictionary<OreType, int>(h.Ores);
        s.HangarMinerals = new Dictionary<MineralType, int>(h.Minerals);
        s.HangarMoonOres = new Dictionary<MoonOreType, int>(h.MoonOres);
        s.HangarLoot = new Dictionary<LootItemType, int>(h.Loot);
    }

    private static void SwitchActiveStationHangar(GameState s, string oldSystemId, string newSystemId)
    {
        if (oldSystemId == newSystemId) return;
        SaveCurrentStationHangar(s, oldSystemId);
        LoadActiveStationHangar(s, newSystemId);
    }

    public long GetOtherStationsAssetValue()
    {
        lock (_lock)
        {
            var s = State;
            long total = 0;
            foreach (var kv in s.StationHangars)
            {
                if (kv.Key == s.CurrentSystemId) continue;
                total += kv.Value.EstimateValue();
            }
            return total;
        }
    }

    public static double GetCourierRateForHops(int hops)
    {
        if (hops <= 0) return 0.0;
        return Math.Min(0.25, 0.04 + 0.02 * hops);
    }

    public static long CalculateTransferFee(long assetValue, int hops)
    {
        if (assetValue <= 0 || hops <= 0) return 0L;
        double rate = GetCourierRateForHops(hops);
        long minFee = 500L * hops;
        return Math.Max(minFee, (long)Math.Ceiling(assetValue * rate));
    }

    public static long GetFreighterHaulDurationMs(int totalHops)
    {
        int effectiveHops = Math.Max(1, totalHops);
        return effectiveHops * 15_000L;
    }

    public static bool OwnsFreighter(GameState s) =>
        s.OwnedShipIds.Any(id => GameCatalog.ShipById.TryGetValue(id, out var sh) && sh.ShipClass == ShipClass.Hauler);

    public static bool CanDispatchFreighter(GameState s, out string reason)
    {
        string? haulerId = s.OwnedShipIds.FirstOrDefault(id => GameCatalog.ShipById.TryGetValue(id, out var sh) && sh.ShipClass == ShipClass.Hauler);
        if (haulerId == null)
        {
            reason = "Buy a Titan Freighter in the Shipyard for free automated hauling.";
            return false;
        }
        if (s.ActiveFreighterHaul != null)
        {
            long remSec = Math.Max(1L, (s.ActiveFreighterHaul.EndsAtMs - DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) / 1000L);
            reason = $"Freighter in transit ({FormatDuration(remSec)} remaining).";
            return false;
        }
        if (s.ActiveShipId == haulerId)
        {
            reason = "Switch to another ship before dispatching your Freighter remotely.";
            return false;
        }
        if (s.LeasedShips.ContainsKey(haulerId))
        {
            reason = "Titan Freighter is currently leased out.";
            return false;
        }
        reason = "";
        return true;
    }

    private void CompleteFreighterHaulInternal(GameState s)
    {
        var job = s.ActiveFreighterHaul;
        if (job == null) return;

        SaveCurrentStationHangar(s);
        if (!s.StationHangars.TryGetValue(job.ToSystemId, out var dst))
        {
            dst = new StationHangarStorage();
            s.StationHangars[job.ToSystemId] = dst;
        }
        foreach (var o in job.Cargo.Ores) dst.Ores[o.Key] = dst.Ores.GetValueOrDefault(o.Key, 0) + o.Value;
        foreach (var m in job.Cargo.Minerals) dst.Minerals[m.Key] = dst.Minerals.GetValueOrDefault(m.Key, 0) + m.Value;
        foreach (var mo in job.Cargo.MoonOres) dst.MoonOres[mo.Key] = dst.MoonOres.GetValueOrDefault(mo.Key, 0) + mo.Value;
        foreach (var l in job.Cargo.Loot) dst.Loot[l.Key] = dst.Loot.GetValueOrDefault(l.Key, 0) + l.Value;

        int units = job.Cargo.TotalUnits();
        string toName = GalaxyMap.SystemById.TryGetValue(job.ToSystemId, out var ts) ? (ts.StationName ?? ts.Name) : job.ToSystemId;
        s.ActiveFreighterHaul = null;
        LoadActiveStationHangar(s, s.CurrentSystemId);
        ShowToast($"Titan Freighter delivered {units:N0} units to {toName}!");
        AppendLog($"Titan Freighter completed free haul of {units:N0} units to {toName}.", 0xFF22C55E);
        _dirty = true;
    }

    public double GetStationMarketMultiplier(GameState s, string systemId)
    {
        double baseMult = GalaxyMap.SystemById.TryGetValue(systemId, out var sys) ? sys.MarketPriceMultiplier : 1.0;
        double sovBonus = s.ConqueredSystems.TryGetValue(systemId, out var sov) && sov.HasOutpost ? 0.10 : 0.0;
        return baseMult + sovBonus;
    }

    public long EstimateStationItemSellValue(GameState s, string systemId, StationItemCategory category, int enumId, int qty)
    {
        if (qty <= 0) return 0L;
        long basePrice = category switch
        {
            StationItemCategory.Ore => ResourceCatalog.Ore((OreType)enumId).BasePrice,
            StationItemCategory.Mineral => ResourceCatalog.Mineral((MineralType)enumId).BasePrice,
            StationItemCategory.MoonOre => ResourceCatalog.MoonOre((MoonOreType)enumId).BasePrice,
            StationItemCategory.Loot => ResourceCatalog.Loot((LootItemType)enumId).BasePrice,
            _ => 0L
        };
        return CalculateSellPayout(basePrice, qty, GetStationMarketMultiplier(s, systemId));
    }

    public void SellStationItem(string systemId, StationItemCategory category, int enumId, int quantity)
    {
        lock (_lock)
        {
            var s = State;
            if (quantity <= 0) return;
            SaveCurrentStationHangar(s);
            if (!s.StationHangars.TryGetValue(systemId, out var h)) return;

            int available = category switch
            {
                StationItemCategory.Ore => h.Ores.GetValueOrDefault((OreType)enumId, 0),
                StationItemCategory.Mineral => h.Minerals.GetValueOrDefault((MineralType)enumId, 0),
                StationItemCategory.MoonOre => h.MoonOres.GetValueOrDefault((MoonOreType)enumId, 0),
                StationItemCategory.Loot => h.Loot.GetValueOrDefault((LootItemType)enumId, 0),
                _ => 0
            };
            int qty = Math.Min(quantity, available);
            if (qty <= 0) return;

            long payout = EstimateStationItemSellValue(s, systemId, category, enumId, qty);
            string itemName = category switch
            {
                StationItemCategory.Ore => ResourceCatalog.Ore((OreType)enumId).DisplayName,
                StationItemCategory.Mineral => ResourceCatalog.Mineral((MineralType)enumId).DisplayName,
                StationItemCategory.MoonOre => ResourceCatalog.MoonOre((MoonOreType)enumId).DisplayName,
                StationItemCategory.Loot => ResourceCatalog.Loot((LootItemType)enumId).DisplayName,
                _ => "Item"
            };

            switch (category)
            {
                case StationItemCategory.Ore:
                    if (available - qty <= 0) h.Ores.Remove((OreType)enumId); else h.Ores[(OreType)enumId] = available - qty;
                    break;
                case StationItemCategory.Mineral:
                    if (available - qty <= 0) h.Minerals.Remove((MineralType)enumId); else h.Minerals[(MineralType)enumId] = available - qty;
                    break;
                case StationItemCategory.MoonOre:
                    if (available - qty <= 0) h.MoonOres.Remove((MoonOreType)enumId); else h.MoonOres[(MoonOreType)enumId] = available - qty;
                    break;
                case StationItemCategory.Loot:
                    if (available - qty <= 0) h.Loot.Remove((LootItemType)enumId); else h.Loot[(LootItemType)enumId] = available - qty;
                    break;
            }

            s.Credits += payout;
            s.Wealth.LifetimeMiningCr += payout;
            s.Wealth.SessionEarnedCr += payout;
            LoadActiveStationHangar(s, s.CurrentSystemId);
            string stName = GalaxyMap.SystemById.TryGetValue(systemId, out var sys) ? (sys.StationName ?? sys.Name) : systemId;
            ShowToast($"Sold {qty:N0}x {itemName} at {stName} (+{FormatCr(payout)})");
            AppendLog($"Sold {qty:N0}x {itemName} at {stName} for {FormatCr(payout)}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public void SellSelectedStationItems(IEnumerable<StationItemKey> items)
    {
        lock (_lock)
        {
            var s = State;
            var list = items.Distinct().ToList();
            if (list.Count == 0) return;
            SaveCurrentStationHangar(s);

            long totalPayout = 0;
            int totalUnits = 0;
            foreach (var key in list)
            {
                if (!s.StationHangars.TryGetValue(key.SystemId, out var h)) continue;
                int qty = key.Category switch
                {
                    StationItemCategory.Ore => h.Ores.GetValueOrDefault((OreType)key.EnumId, 0),
                    StationItemCategory.Mineral => h.Minerals.GetValueOrDefault((MineralType)key.EnumId, 0),
                    StationItemCategory.MoonOre => h.MoonOres.GetValueOrDefault((MoonOreType)key.EnumId, 0),
                    StationItemCategory.Loot => h.Loot.GetValueOrDefault((LootItemType)key.EnumId, 0),
                    _ => 0
                };
                if (qty <= 0) continue;
                totalPayout += EstimateStationItemSellValue(s, key.SystemId, key.Category, key.EnumId, qty);
                totalUnits += qty;
                switch (key.Category)
                {
                    case StationItemCategory.Ore: h.Ores.Remove((OreType)key.EnumId); break;
                    case StationItemCategory.Mineral: h.Minerals.Remove((MineralType)key.EnumId); break;
                    case StationItemCategory.MoonOre: h.MoonOres.Remove((MoonOreType)key.EnumId); break;
                    case StationItemCategory.Loot: h.Loot.Remove((LootItemType)key.EnumId); break;
                }
            }
            if (totalUnits <= 0) { ShowToast("No selected items available to sell."); return; }

            s.Credits += totalPayout;
            s.Wealth.LifetimeMiningCr += totalPayout;
            s.Wealth.SessionEarnedCr += totalPayout;
            LoadActiveStationHangar(s, s.CurrentSystemId);
            ShowToast($"Sold {totalUnits:N0} selected units (+{FormatCr(totalPayout)})");
            AppendLog($"Sold {totalUnits:N0} selected units across Starports for {FormatCr(totalPayout)}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public void TransferSelectedItems(IEnumerable<StationItemKey> items, string toSystemId, bool useFreighter)
    {
        lock (_lock)
        {
            var s = State;
            if (!GalaxyMap.SystemById.TryGetValue(toSystemId, out var destSys)) return;
            var list = items.Distinct().Where(k => k.SystemId != toSystemId).ToList();
            if (list.Count == 0) { ShowToast("Select items from another station to move."); return; }

            SaveCurrentStationHangar(s);

            // Calculate per-origin value and hops
            var byOrigin = list.GroupBy(k => k.SystemId).ToList();
            long totalFee = 0;
            int totalHops = 0;
            int totalUnits = 0;

            foreach (var grp in byOrigin)
            {
                if (!s.StationHangars.TryGetValue(grp.Key, out var h)) continue;
                long grpVal = 0;
                int grpUnits = 0;
                foreach (var k in grp)
                {
                    int qty = k.Category switch
                    {
                        StationItemCategory.Ore => h.Ores.GetValueOrDefault((OreType)k.EnumId, 0),
                        StationItemCategory.Mineral => h.Minerals.GetValueOrDefault((MineralType)k.EnumId, 0),
                        StationItemCategory.MoonOre => h.MoonOres.GetValueOrDefault((MoonOreType)k.EnumId, 0),
                        StationItemCategory.Loot => h.Loot.GetValueOrDefault((LootItemType)k.EnumId, 0),
                        _ => 0
                    };
                    if (qty <= 0) continue;
                    grpUnits += qty;
                    grpVal += k.Category switch
                    {
                        StationItemCategory.Ore => ResourceCatalog.Ore((OreType)k.EnumId).BasePrice * qty,
                        StationItemCategory.Mineral => ResourceCatalog.Mineral((MineralType)k.EnumId).BasePrice * qty,
                        StationItemCategory.MoonOre => ResourceCatalog.MoonOre((MoonOreType)k.EnumId).BasePrice * qty,
                        StationItemCategory.Loot => ResourceCatalog.Loot((LootItemType)k.EnumId).BasePrice * qty,
                        _ => 0L
                    };
                }
                if (grpUnits <= 0) continue;
                int hops = GalaxyMap.GetJumpDistance(grp.Key, toSystemId);
                totalHops += hops;
                totalFee += CalculateTransferFee(grpVal, hops);
                totalUnits += grpUnits;
            }

            if (totalUnits <= 0) { ShowToast("No selected items available to move."); return; }

            if (useFreighter)
            {
                if (!CanDispatchFreighter(s, out string reason))
                {
                    ShowToast(reason);
                    return;
                }
                var cargo = new StationHangarStorage();
                foreach (var k in list)
                {
                    if (!s.StationHangars.TryGetValue(k.SystemId, out var h)) continue;
                    switch (k.Category)
                    {
                        case StationItemCategory.Ore:
                            if (h.Ores.Remove((OreType)k.EnumId, out int oq) && oq > 0)
                                cargo.Ores[(OreType)k.EnumId] = cargo.Ores.GetValueOrDefault((OreType)k.EnumId, 0) + oq;
                            break;
                        case StationItemCategory.Mineral:
                            if (h.Minerals.Remove((MineralType)k.EnumId, out int mq) && mq > 0)
                                cargo.Minerals[(MineralType)k.EnumId] = cargo.Minerals.GetValueOrDefault((MineralType)k.EnumId, 0) + mq;
                            break;
                        case StationItemCategory.MoonOre:
                            if (h.MoonOres.Remove((MoonOreType)k.EnumId, out int moq) && moq > 0)
                                cargo.MoonOres[(MoonOreType)k.EnumId] = cargo.MoonOres.GetValueOrDefault((MoonOreType)k.EnumId, 0) + moq;
                            break;
                        case StationItemCategory.Loot:
                            if (h.Loot.Remove((LootItemType)k.EnumId, out int lq) && lq > 0)
                                cargo.Loot[(LootItemType)k.EnumId] = cargo.Loot.GetValueOrDefault((LootItemType)k.EnumId, 0) + lq;
                            break;
                    }
                }
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                long durMs = GetFreighterHaulDurationMs(totalHops);
                string fromLabel = byOrigin.Count == 1 && GalaxyMap.SystemById.TryGetValue(byOrigin[0].Key, out var fs)
                    ? (fs.StationName ?? fs.Name)
                    : $"{byOrigin.Count} Starports";
                s.ActiveFreighterHaul = new FreighterHaulJob
                {
                    FromSystemId = byOrigin.Count == 1 ? byOrigin[0].Key : "MULTI",
                    FromLabel = fromLabel,
                    ToSystemId = toSystemId,
                    Hops = totalHops,
                    StartedAtMs = now,
                    EndsAtMs = now + durMs,
                    Cargo = cargo
                };
                LoadActiveStationHangar(s, s.CurrentSystemId);
                ShowToast($"Titan Freighter dispatched (FREE • {FormatDuration(durMs / 1000L)}) -> {destSys.StationName ?? destSys.Name}");
                AppendLog($"Titan Freighter dispatched with {totalUnits:N0} units from {fromLabel} to {destSys.StationName ?? destSys.Name} ({totalHops}j, FREE).", 0xFF38BDF8);
                _dirty = true;
                return;
            }

            if (s.Credits < totalFee)
            {
                ShowToast($"Courier fee is {FormatCr(totalFee)} ({totalHops} jumps).");
                return;
            }
            if (!s.StationHangars.TryGetValue(toSystemId, out var dst))
            {
                dst = new StationHangarStorage();
                s.StationHangars[toSystemId] = dst;
            }
            s.Credits -= totalFee;
            foreach (var k in list)
            {
                if (!s.StationHangars.TryGetValue(k.SystemId, out var h)) continue;
                switch (k.Category)
                {
                    case StationItemCategory.Ore:
                        if (h.Ores.Remove((OreType)k.EnumId, out int oq) && oq > 0)
                            dst.Ores[(OreType)k.EnumId] = dst.Ores.GetValueOrDefault((OreType)k.EnumId, 0) + oq;
                        break;
                    case StationItemCategory.Mineral:
                        if (h.Minerals.Remove((MineralType)k.EnumId, out int mq) && mq > 0)
                            dst.Minerals[(MineralType)k.EnumId] = dst.Minerals.GetValueOrDefault((MineralType)k.EnumId, 0) + mq;
                        break;
                    case StationItemCategory.MoonOre:
                        if (h.MoonOres.Remove((MoonOreType)k.EnumId, out int moq) && moq > 0)
                            dst.MoonOres[(MoonOreType)k.EnumId] = dst.MoonOres.GetValueOrDefault((MoonOreType)k.EnumId, 0) + moq;
                        break;
                    case StationItemCategory.Loot:
                        if (h.Loot.Remove((LootItemType)k.EnumId, out int lq) && lq > 0)
                            dst.Loot[(LootItemType)k.EnumId] = dst.Loot.GetValueOrDefault((LootItemType)k.EnumId, 0) + lq;
                        break;
                }
            }
            LoadActiveStationHangar(s, s.CurrentSystemId);
            ShowToast($"Moved {totalUnits:N0} units -> {destSys.StationName ?? destSys.Name} (-{FormatCr(totalFee)})");
            AppendLog($"Courier transferred {totalUnits:N0} units to {destSys.StationName ?? destSys.Name} for {FormatCr(totalFee)}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public long GetConsolidateAllFee()
    {
        lock (_lock)
        {
            var s = State;
            long totalFee = 0;
            foreach (var kv in s.StationHangars)
            {
                if (kv.Key == s.CurrentSystemId || kv.Value.IsEmpty()) continue;
                int hops = GalaxyMap.GetJumpDistance(kv.Key, s.CurrentSystemId);
                totalFee += CalculateTransferFee(kv.Value.EstimateValue(), hops);
            }
            return totalFee;
        }
    }

    public void TransferStationAssets(string fromSystemId, string toSystemId)
    {
        lock (_lock)
        {
            var s = State;
            if (fromSystemId == toSystemId) return;
            SaveCurrentStationHangar(s);
            if (!s.StationHangars.TryGetValue(fromSystemId, out var src) || src.IsEmpty())
            {
                ShowToast("No assets stored at that Starport.");
                return;
            }
            long val = src.EstimateValue();
            int hops = GalaxyMap.GetJumpDistance(fromSystemId, toSystemId);
            long fee = CalculateTransferFee(val, hops);
            if (s.Credits < fee)
            {
                ShowToast($"Courier fee is {FormatCr(fee)} ({hops} jumps).");
                return;
            }
            if (!s.StationHangars.TryGetValue(toSystemId, out var dst))
            {
                dst = new StationHangarStorage();
                s.StationHangars[toSystemId] = dst;
            }
            s.Credits -= fee;
            foreach (var o in src.Ores) dst.Ores[o.Key] = dst.Ores.GetValueOrDefault(o.Key, 0) + o.Value;
            foreach (var m in src.Minerals) dst.Minerals[m.Key] = dst.Minerals.GetValueOrDefault(m.Key, 0) + m.Value;
            foreach (var mo in src.MoonOres) dst.MoonOres[mo.Key] = dst.MoonOres.GetValueOrDefault(mo.Key, 0) + mo.Value;
            foreach (var l in src.Loot) dst.Loot[l.Key] = dst.Loot.GetValueOrDefault(l.Key, 0) + l.Value;
            s.StationHangars[fromSystemId] = new StationHangarStorage();
            LoadActiveStationHangar(s, s.CurrentSystemId);

            string fromName = GalaxyMap.SystemById.TryGetValue(fromSystemId, out var fs) ? (fs.StationName ?? fs.Name) : fromSystemId;
            string toName = GalaxyMap.SystemById.TryGetValue(toSystemId, out var ts) ? (ts.StationName ?? ts.Name) : toSystemId;
            ShowToast($"Moved assets: {fromName} -> {toName} (-{FormatCr(fee)})");
            AppendLog($"Courier transferred assets from {fromName} to {toName} ({hops}j) for {FormatCr(fee)}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public void TransferAllAssetsToCurrentStation()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode != FlightMode.Docked) { ShowToast("Dock at a Starport to receive courier transfer."); return; }
            long fee = 0;
            bool anyRemote = false;
            foreach (var kv in s.StationHangars)
            {
                if (kv.Key == s.CurrentSystemId || kv.Value.IsEmpty()) continue;
                anyRemote = true;
                int hops = GalaxyMap.GetJumpDistance(kv.Key, s.CurrentSystemId);
                fee += CalculateTransferFee(kv.Value.EstimateValue(), hops);
            }
            if (!anyRemote) { ShowToast("No assets stored in other Starports."); return; }
            if (s.Credits < fee) { ShowToast($"Courier transfer fee is {FormatCr(fee)}."); return; }

            s.Credits -= fee;
            int stationsMoved = 0;
            foreach (var kv in s.StationHangars.ToList())
            {
                if (kv.Key == s.CurrentSystemId || kv.Value.IsEmpty()) continue;
                stationsMoved++;
                foreach (var o in kv.Value.Ores) s.HangarOres[o.Key] = s.HangarOres.GetValueOrDefault(o.Key, 0) + o.Value;
                foreach (var m in kv.Value.Minerals) s.HangarMinerals[m.Key] = s.HangarMinerals.GetValueOrDefault(m.Key, 0) + m.Value;
                foreach (var mo in kv.Value.MoonOres) s.HangarMoonOres[mo.Key] = s.HangarMoonOres.GetValueOrDefault(mo.Key, 0) + mo.Value;
                foreach (var l in kv.Value.Loot) s.HangarLoot[l.Key] = s.HangarLoot.GetValueOrDefault(l.Key, 0) + l.Value;
                s.StationHangars[kv.Key] = new StationHangarStorage();
            }
            SaveCurrentStationHangar(s);
            ShowToast($"Transferred assets from {stationsMoved} Starport(s) (-{FormatCr(fee)})");
            AppendLog($"Courier transferred all remote Starport assets to {s.CurrentSystem.StationName} for {FormatCr(fee)}.", 0xFF22C55E);
            _dirty = true;
        }
    }

    public void LoadAllHangarIntoFreighter()
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode != FlightMode.Docked) { ShowToast("Must be docked to load freighter."); return; }
            if (s.ActiveShip.ShipClass != ShipClass.Hauler) { ShowToast("Board the Titan Freighter to load all hangar assets!"); return; }

            int count = 0;
            foreach (var kv in s.HangarOres) { s.OreHold[kv.Key] = s.OreHold.GetValueOrDefault(kv.Key, 0) + kv.Value; count += kv.Value; }
            foreach (var kv in s.HangarMoonOres) { s.MoonHold[kv.Key] = s.MoonHold.GetValueOrDefault(kv.Key, 0) + kv.Value; count += kv.Value; }
            foreach (var kv in s.HangarLoot) { s.LootHold[kv.Key] = s.LootHold.GetValueOrDefault(kv.Key, 0) + kv.Value; count += kv.Value; }
            foreach (var kv in s.HangarMinerals) { s.MineralHold[kv.Key] = s.MineralHold.GetValueOrDefault(kv.Key, 0) + kv.Value; count += kv.Value; }

            if (count == 0) { ShowToast("This Starport's hangar is empty."); return; }

            s.HangarOres.Clear();
            s.HangarMoonOres.Clear();
            s.HangarLoot.Clear();
            s.HangarMinerals.Clear();
            SaveCurrentStationHangar(s);
            ShowToast($"Loaded {count:N0} units into Titan Freighter! Undock & activate Singularity Jump Portal.");
            AppendLog($"Titan Freighter loaded {count:N0} units from {s.CurrentSystem.StationName}.", 0xFF38BDF8);
            _dirty = true;
        }
    }

    public void ExecuteJumpPortalToSystem(string targetSystemId)
    {
        lock (_lock)
        {
            var s = State;
            s.JumpPortalMapMode = false;
            if (s.FlightMode == FlightMode.Docked) { ShowToast("Undock outside the Starport to open a Singularity Jump Portal!"); return; }
            if (s.ActiveShip.ShipClass != ShipClass.Hauler) { ShowToast("Only the Titan Freighter can use Singularity Jump Portals."); return; }
            if (!GalaxyMap.SystemById.TryGetValue(targetSystemId, out var destSys)) return;
            if (targetSystemId == s.CurrentSystemId) { ShowToast("Already tethered at this system's Starport."); s.ActiveOverlay = ActiveOverlay.None; return; }

            string prevSysId = s.CurrentSystemId;
            s.CurrentSystemId = destSys.Id;
            SwitchActiveStationHangar(s, prevSysId, destSys.Id);

            var sov = s.ConqueredSystems.GetValueOrDefault(destSys.Id);
            s.WarpSites = GenerateSitesForSystem(destSys, sov, s.DiscoveredSiteIds);
            var stationSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites[0];
            s.CurrentSiteId = stationSite.Id;
            s.CurrentSiteName = stationSite.Name;
            s.Entities = GenerateEntitiesForSite(destSys, stationSite, sov);
            s.LockedEntityIds.Clear();
            s.Beams.Clear();
            s.Missiles.Clear();

            var citadel = s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
            float spawnZ = citadel != null ? citadel.Z + 60f : 42f;
            s.FlightMode = FlightMode.Idle;
            s.ActiveOverlay = ActiveOverlay.None;
            s.ShipX = 0f;
            s.ShipY = 0f;
            s.ShipZ = spawnZ;
            s.ShipSpeedMs = 0f;
            s.IsInCitadelTether = citadel != null;
            s.SelectedEntityId = citadel?.Id;

            // Black-hole singularity arrival VFX
            s.Explosions.Add(new ExplosionVfx
            {
                X = s.ShipX, Y = s.ShipY, Z = s.ShipZ,
                Radius = 12f, R = 0.52f, G = 0.22f, B = 0.98f, MaxAge = 1.6f
            });

            ShowToast($"SINGULARITY JUMP COMPLETE — Tethered outside {destSys.StationName}!");
            AppendLog($"Singularity Jump Portal collapsed outside {destSys.StationName} ({destSys.Name}). Dock to unload cargo!", 0xFFC084FC);
            _dirty = true;
        }
    }

    // ===================== LOCAL CHAT, NPC MINERS, GANK GANG & ALLIED HELP =====================

    private static readonly string[] NpcMinerNames =
    {
        "Miner Korv (Sifter)",
        "Miner Lyra (Excavator)",
        "Miner Dax (Harvester)",
        "Miner Sera (Barge)",
        "Miner Torin (Prospector)"
    };

    private static readonly string[] ProfanityAndTauntTokens =
    {
        "fuck", "fuk", "fk", "shit", "bitch", "asshole", "bastard", "dick", "cunt",
        "stfu", "shut up", "suck", "idiot", "moron", "trash", "noob", "motherfucker",
        "pussy", "kill you", "fight me", "come at me", "coward", "loser", "scum", "damn", "wtf"
    };

    private static readonly string[] HelpTokens =
    {
        "help", "sos", "mayday", "save me", "backup", "assist", "gank", "under attack",
        "killing me", "dying", "police", "concord", "security", "send help", "need help", "im dying", "i'm dying"
    };

    private static void AddOuterRimNpcMiners(List<SpaceEntity> list, Random r, string siteId)
    {
        var rocks = list.Where(e => e.Type == EntityType.Asteroid).ToList();
        int minerCount = 3;
        for (int i = 0; i < minerCount; i++)
        {
            float mx, my, mz, yaw;
            if (rocks.Count > 0)
            {
                var rock = rocks[Math.Clamp(i * rocks.Count / minerCount, 0, rocks.Count - 1)];
                float outAng = MathF.Atan2(rock.Z + 8f, rock.X) + ((float)r.NextDouble() - 0.5f) * 0.45f;
                float offset = rock.Radius + 5.5f + (float)r.NextDouble() * 3.5f;
                mx = rock.X + MathF.Cos(outAng) * offset;
                my = rock.Y + ((float)r.NextDouble() - 0.5f) * 2.0f;
                mz = rock.Z + MathF.Sin(outAng) * offset;
                yaw = MathF.Atan2(rock.X - mx, rock.Z - mz);
            }
            else
            {
                float angle = -MathF.PI * 0.65f + i * (MathF.PI * 0.65f) + ((float)r.NextDouble() - 0.5f) * 0.25f;
                float rad = 28f + (float)r.NextDouble() * 5f;
                mx = MathF.Cos(angle) * rad;
                my = ((float)r.NextDouble() - 0.5f) * 4f;
                mz = MathF.Sin(angle) * rad - 8f;
                yaw = angle + MathF.PI * 0.5f;
            }
            list.Add(new SpaceEntity
            {
                Id = $"npc_miner_{siteId}_{i}",
                Name = NpcMinerNames[i % NpcMinerNames.Length],
                Type = EntityType.NpcMiner,
                X = mx,
                Y = my,
                Z = mz,
                TrafficGoalX = mx,
                TrafficGoalY = my,
                TrafficGoalZ = mz,
                Radius = 1.6f,
                ShipShapeId = i % 2 == 0 ? 1 : 2,
                Shield = 4_500f, MaxShield = 4_500f,
                Armor = 3_800f, MaxArmor = 3_800f,
                Hull = 3_200f, MaxHull = 3_200f,
                SpeedMs = 95f,
                HeadingYaw = yaw,
                AiState = 0, // 0=Mining, 3=OffGrid, 4=WarpingIn, 5=WarpingOut
                AiTimer = 35f + i * 22f + (float)r.NextDouble() * 25f
            });
        }
    }

    private static void SpawnWormholeVfx(GameState s, float x, float y, float z, bool isHostile, float scale = 6.5f)
    {
        // Outer violet/indigo wormhole rift ring
        s.Explosions.Add(new ExplosionVfx
        {
            X = x, Y = y, Z = z,
            Radius = scale,
            R = isHostile ? 0.68f : 0.36f,
            G = isHostile ? 0.14f : 0.42f,
            B = 0.98f,
            MaxAge = 1.45f
        });
        // Inner bright core flash (crimson-violet for hostiles, cyan-white for allies)
        s.Explosions.Add(new ExplosionVfx
        {
            X = x, Y = y, Z = z,
            Radius = scale * 0.52f,
            R = isHostile ? 1.00f : 0.30f,
            G = isHostile ? 0.24f : 0.96f,
            B = isHostile ? 0.45f : 0.92f,
            MaxAge = 0.85f
        });
    }

    private float ComputeAmbientGankInterval(double security)
    {
        if (security >= 0.9) return 999_999f; // Starter Core-Sec (+0.9 / +1.0): safe from ambient ganks
        if (security >= 0.5) return 1200f + (float)_rng.NextDouble() * 600f; // Core-Sec: 20-30 min (very rare)
        if (security > 0.0) return 480f + (float)_rng.NextDouble() * 300f;   // Border-Sec: 8-13 min
        return 240f + (float)_rng.NextDouble() * 240f;                       // Void-Sec: 4-8 min
    }

    private void SpawnGankSquad(GameState s, float cx, float cy, float cz, string? targetEntityId)
    {
        string gid = Guid.NewGuid().ToString("N")[..6];

        // 1. Gank Tackler (Fast heavily-tanked warp scrammer — warps in!)
        var tackler = new SpaceEntity
        {
            Id = $"gank_tackler_{gid}",
            Name = "Vex's Tackler",
            Type = EntityType.PirateRat,
            IsGanker = true,
            GankerRole = "TACKLER",
            Role = EnemyRole.Interceptor,
            NpcTargetEntityId = targetEntityId,
            X = cx + 9f, Y = cy + 1.5f, Z = cz - 7f,
            Radius = 1.15f,
            ShipShapeId = 3,
            Shield = 18_000f, MaxShield = 18_000f,
            Armor = 16_000f, MaxArmor = 16_000f,
            Hull = 14_000f, MaxHull = 14_000f,
            Dps = 75f,
            AttackRangeKm = 26f,
            SpeedMs = 340f,
            ScramStrength = 8,
            BountyCr = 120_000L,
            WeaponDamageType = DamageType.Thermal,
            ArmorPenetration = 0.22f
        };
        ConfigureWarpIn(s, tackler, cx + 9f, cy + 1.5f, cz - 7f, 1.6f);
        s.Entities.Add(tackler);

        // 2. Gank Bubbler (Heavy tank interdictor cruiser that deploys warp bubbles — warps in!)
        var bubbler = new SpaceEntity
        {
            Id = $"gank_bubbler_{gid}",
            Name = "Vex's Bubbler",
            Type = EntityType.PirateRat,
            IsGanker = true,
            GankerRole = "BUBBLER",
            Role = EnemyRole.Ewar,
            NpcTargetEntityId = targetEntityId,
            X = cx - 10f, Y = cy - 1.2f, Z = cz - 8f,
            Radius = 1.55f,
            ShipShapeId = 4,
            Shield = 26_000f, MaxShield = 26_000f,
            Armor = 24_000f, MaxArmor = 24_000f,
            Hull = 20_000f, MaxHull = 20_000f,
            Dps = 95f,
            AttackRangeKm = 28f,
            SpeedMs = 230f,
            ScramStrength = 3,
            BountyCr = 180_000L,
            BubbleCooldown = 14f,
            WeaponDamageType = DamageType.EM,
            ArmorPenetration = 0.25f
        };
        ConfigureWarpIn(s, bubbler, cx - 10f, cy - 1.2f, cz - 8f, 1.9f);
        s.Entities.Add(bubbler);

        // 3. Gank Destroyer (Heavy tank DPS destroyer built for ganking — warps in!)
        var destroyer = new SpaceEntity
        {
            Id = $"gank_destroyer_{gid}",
            Name = "Vex's Destroyer",
            Type = EntityType.PirateRat,
            IsGanker = true,
            GankerRole = "DESTROYER",
            Role = EnemyRole.Brawler,
            NpcTargetEntityId = targetEntityId,
            X = cx + 2f, Y = cy + 2.2f, Z = cz + 11f,
            Radius = 1.75f,
            ShipShapeId = 5,
            Shield = 32_000f, MaxShield = 32_000f,
            Armor = 30_000f, MaxArmor = 30_000f,
            Hull = 26_000f, MaxHull = 26_000f,
            Dps = 165f,
            AttackRangeKm = 30f,
            SpeedMs = 200f,
            ScramStrength = 2,
            BountyCr = 250_000L,
            WeaponDamageType = DamageType.Kinetic,
            ArmorPenetration = 0.30f
        };
        ConfigureWarpIn(s, destroyer, cx + 2f, cy + 2.2f, cz + 11f, 2.2f);
        s.Entities.Add(destroyer);

        // Deploy Warp Disruption Bubble immediately on the target
        s.Entities.Add(new SpaceEntity
        {
            Id = $"gank_bubble_{gid}",
            Name = "Gank Interdiction Bubble",
            Type = EntityType.WarpBubble,
            IsGanker = true,
            X = cx, Y = cy, Z = cz,
            Radius = 2.2f,
            BubbleRadius = 22f,
            Shield = 12_000f, MaxShield = 12_000f,
            Armor = 10_000f, MaxArmor = 10_000f,
            Hull = 10_000f, MaxHull = 10_000f
        });
    }

    private void SpawnAlliedHelp(GameState s, int teamSize = 2)
    {
        int existingAllies = s.Entities.Count(e => e.Type == EntityType.NpcAlly && !e.IsWingman);
        int maxAllies = 8;
        int toSpawn = Math.Min(teamSize, maxAllies - existingAllies);
        if (toSpawn <= 0) return;

        bool policeOnGrid = s.Entities.Any(e => e.IsPolice);
        bool dreadNeeded = policeOnGrid || s.Entities.Any(e => e.IsDreadnought);
        if (policeOnGrid && !_stationWarActive)
        {
            // Calling merc help against AEGIS Police = permanent police strike + endless war until warp-out!
            RecordFriendlyCrime(s, killed: false);
            _stationWarActive = true;
            _stationWarSiteId = s.CurrentSiteId;
            _stationWarReinforceTimer = 2.0f;
            AppendLog("[LOCAL] AEGIS Fleet Command: ILLEGAL MERCENARY INTERVENTION! Police strike logged — ALL AEGIS units, hold the grid!", 0xFFEF4444);
        }

        string aid = Guid.NewGuid().ToString("N")[..5];
        var usedShapes = s.Entities
            .Where(e => e.Type == EntityType.NpcAlly && !e.IsWingman && !e.IsDreadnought)
            .Select(e => e.ShipShapeId)
            .ToHashSet();

        (int Shape, string Role, float Radius, float Shield, float Armor, float Hull, float Dps, float Speed)[] classes =
        {
            (0, "Defense Tackler",        0.95f,  2_800f,  2_200f,  1_800f,  95f, 340f),
            (1, "Defense Interdictor",    1.15f,  3_600f,  3_000f,  2_400f, 125f, 290f),
            (2, "Defense Destroyer",      1.40f,  5_200f,  4_400f,  3_600f, 165f, 245f),
            (3, "Defense Cruiser",        1.75f,  8_500f,  7_200f,  5_800f, 210f, 205f),
            (4, "Defense Battlecruiser",  2.15f, 13_500f, 11_000f,  9_000f, 275f, 175f),
            (6, "Defense Heavy Striker",  1.60f,  7_400f,  6_200f,  5_000f, 195f, 225f),
            (7, "Defense Recon",          1.20f,  4_200f,  3_400f,  2_800f, 140f, 305f)
        };

        for (int i = 0; i < toSpawn; i++)
        {
            var available = classes.Where(c => !usedShapes.Contains(c.Shape)).ToList();
            var cls = available.Count > 0 ? available[_rng.Next(available.Count)] : classes[(existingAllies + i) % classes.Length];
            usedShapes.Add(cls.Shape);

            float ang = (existingAllies + i) * 1.35f + 0.4f;
            float rad = 14f + ((existingAllies + i) % 3) * 4.0f;
            float ax = s.ShipX + MathF.Cos(ang) * rad;
            float ay = s.ShipY + 1.5f + ((i % 2) * 1.2f);
            float az = s.ShipZ + MathF.Sin(ang) * rad;
            var ally = new SpaceEntity
            {
                Id = $"npc_ally_{aid}_{i}",
                Name = $"{cls.Role} {existingAllies + i + 1}",
                Type = EntityType.NpcAlly,
                X = ax, Y = ay, Z = az,
                Radius = cls.Radius,
                ShipShapeId = cls.Shape,
                Shield = cls.Shield, MaxShield = cls.Shield,
                Armor = cls.Armor, MaxArmor = cls.Armor,
                Hull = cls.Hull, MaxHull = cls.Hull,
                Dps = cls.Dps,
                SpeedMs = cls.Speed,
                AttackRangeKm = 45f
            };
            ConfigureWarpIn(s, ally, ax, ay, az, 1.7f + i * 0.25f);
            s.Entities.Add(ally);
        }

        // Spawn 1 stationary long-range Allied Dreadnought ONLY if the situation calls for it
        if (dreadNeeded && !s.Entities.Any(e => e.Type == EntityType.NpcAlly && e.IsDreadnought))
        {
            float dx = s.ShipX - 58f;
            float dz = s.ShipZ + 44f;
            var dread = new SpaceEntity
            {
                Id = $"npc_ally_dread_{aid}",
                Name = "Mercenary Siege Dreadnought",
                Type = EntityType.NpcAlly,
                IsDreadnought = true,
                X = dx, Y = s.ShipY + 4f, Z = dz,
                Radius = 4.4f,
                ShipShapeId = 5,
                Shield = 24_000f, MaxShield = 24_000f,
                Armor = 24_000f, MaxArmor = 24_000f,
                Hull = 20_000f, MaxHull = 20_000f,
                Dps = 280f,
                SpeedMs = 24f,
                AttackRangeKm = 95f
            };
            ConfigureWarpIn(s, dread, dx, s.ShipY + 4f, dz, 2.0f);
            s.Entities.Add(dread);
            AppendLog("[LOCAL] Mercenary Siege Dreadnought: Cyno locked — entering long-range siege to back you up!", 0xFF22C55E);
        }

        _allyCleanupTimer = 0f;
    }

    public void SetPlayerPortrait(int portraitId)
    {
        State.PlayerPortraitId = Math.Clamp(portraitId, 0, 7);
        State.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _dirty = true;
        _syncDirty = true;
        SaveNow();
    }

    public void HireWingmanById(int candidateIndex)
    {
        var s = State;
        int idx = Math.Clamp(candidateIndex, 0, 3);
        (string Name, string Gender, int PortraitId, string Specialty) = idx switch
        {
            0 => ("Kaelen Voss", "Male", 0, "+2 Gunnery & +15% Combat DPS"),
            1 => ("Dax Mercer",  "Male", 1, "+2 Mining & +18% Ore Yield"),
            2 => ("Sera Vance",  "Female", 4, "+2 Drones & +15% Shield/Tank"),
            _ => ("Nyla Corvus", "Female", 5, "+2 Navigation & +20% Bounty Payout")
        };
        s.WingmanHired = true;
        s.WingmanGender = Gender;
        s.WingmanName = Name;
        s.WingmanPortraitId = PortraitId;
        s.WingmanRunStartCredits = s.Credits;
        s.Entities.RemoveAll(e => e.IsWingman);
        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Contract signed ({Specialty}). I'll match your hull & skills and watch your back.", 0xFF22C55E);
        ShowToast($"Contracted Wingman: {s.WingmanName}");
        s.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _dirty = true;
        _syncDirty = true;
        SaveNow();
    }

    public void HireOrSwitchWingman(string gender, int? portraitId = null)
    {
        bool isMale = string.Equals(gender, "Male", StringComparison.OrdinalIgnoreCase);
        HireWingmanById(isMale ? 0 : 2);
    }

    public void DismissWingman()
    {
        var s = State;
        if (!s.WingmanHired) return;
        string prevName = s.WingmanName;
        s.WingmanHired = false;
        s.Entities.RemoveAll(e => e.IsWingman);
        AppendLog($"[LOCAL] {prevName}: Contract closed. Fly safe out there.", 0xFFA1A1AA);
        ShowToast($"Wingman contract ended: {prevName}");
        s.SaveUpdatedAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _dirty = true;
        _syncDirty = true;
        SaveNow();
    }

    private void SettleWingmanRunOnDock(GameState s)
    {
        if (!s.WingmanHired) return;
        long runProfit = Math.Max(0L, s.Credits - s.WingmanRunStartCredits);
        if (runProfit >= 1_000L)
        {
            long cut = (long)Math.Round(runProfit * s.WingmanCutRate);
            if (cut > 0L && s.Credits >= cut)
            {
                s.Credits -= cut;
                s.WingmanTotalPaidCr += cut;
                s.WingmanRunsCompleted++;
                s.WingmanLoyaltyRank = Math.Clamp(1 + s.WingmanRunsCompleted / 2, 1, 10);
                int pct = (int)Math.Round(s.WingmanCutRate * 100.0);
                AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Solid run. Took my {pct}% contract cut ({FormatCr(cut)}). Loyalty Rank {s.WingmanLoyaltyRank}/10.", 0xFF22C55E);
            }
        }
        s.WingmanRunStartCredits = s.Credits;
        s.Entities.RemoveAll(e => e.IsWingman);
    }

    private void TickWingman(GameState s, float dt)
    {
        if (!s.WingmanHired || s.FlightMode == FlightMode.Docked || s.FlightMode == FlightMode.Warping || s.FlightMode == FlightMode.Jumping)
        {
            s.Entities.RemoveAll(e => e.IsWingman);
            _wingmanLastSiteId = null;
            return;
        }
        if (_wingmanMoonScoutTimer > 0f)
        {
            _wingmanMoonScoutTimer -= dt;
            if (_wingmanMoonScoutTimer <= 0f)
            {
                _wingmanWarpDelay = 0.2f;
                AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Back from moon recon — orbital grid looks clear.", 0xFF22C55E);
            }
            return;
        }
        if (_wingmanLastSiteId != s.CurrentSiteId)
        {
            _wingmanLastSiteId = s.CurrentSiteId;
            _wingmanWarpDelay = 2.0f; // Wingman warps in right AFTER you arrive!
            _wingmanTargetRockId = null;
            s.Entities.RemoveAll(e => e.IsWingman);
        }
        var wm = s.Entities.FirstOrDefault(e => e.IsWingman);
        if (wm == null)
        {
            _wingmanWarpDelay -= dt;
            if (_wingmanWarpDelay > 0f) return;
            int gunSkill = s.SkillLevels.GetValueOrDefault(SkillType.Gunnery);
            float gx = s.ShipX + 24f, gy = s.ShipY + 2.5f, gz = s.ShipZ - 16f;
            wm = new SpaceEntity
            {
                Id = "wingman_ship",
                Name = $"{s.WingmanName} (Wingman)",
                Type = EntityType.NpcAlly,
                IsWingman = true,
                ShipShapeId = s.ActiveShip.HullShapeId,
                X = gx, Y = gy, Z = gz,
                Radius = Math.Max(0.9f, s.ActiveShip.HullShapeId >= 5 ? 2.4f : 1.1f),
                Shield = s.MaxShield, MaxShield = s.MaxShield,
                Armor = s.MaxArmor, MaxArmor = s.MaxArmor,
                Hull = s.MaxHull, MaxHull = s.MaxHull,
                Dps = (float)(38.0 * s.WingmanBonusMultiplier * (1.0 + gunSkill * 0.14)),
                SpeedMs = Math.Max(190f, s.ActiveShip.MaxSpeedMs)
            };
            // Warp in along the exact same arrival vector the player came from!
            float backX = -MathF.Sin(s.ShipYaw);
            float backZ = -MathF.Cos(s.ShipYaw);
            wm.WarpStartX = gx + backX * 165f;
            wm.WarpStartY = gy + 3f;
            wm.WarpStartZ = gz + backZ * 165f;
            wm.X = wm.WarpStartX; wm.Y = wm.WarpStartY; wm.Z = wm.WarpStartZ;
            wm.TrafficGoalX = gx; wm.TrafficGoalY = gy; wm.TrafficGoalZ = gz;
            wm.HeadingYaw = s.ShipYaw;
            wm.AiState = 4;
            wm.AiTimer = 0f;
            wm.WarpDuration = 1.9f;
            wm.WarpVisualProgress = 0.01f;
            s.NpcWarpInSfxCounter++;
            s.Entities.Add(wm);
        }
        else
        {
            if (wm.AiState == 4) // Warping in behind you!
            {
                wm.AiTimer += dt;
                float u = Math.Clamp(wm.AiTimer / Math.Max(0.2f, wm.WarpDuration), 0f, 1f);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                wm.X = wm.WarpStartX + (wm.TrafficGoalX - wm.WarpStartX) * ease;
                wm.Y = wm.WarpStartY + (wm.TrafficGoalY - wm.WarpStartY) * ease;
                wm.Z = wm.WarpStartZ + (wm.TrafficGoalZ - wm.WarpStartZ) * ease;
                wm.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f) { wm.X = wm.TrafficGoalX; wm.Y = wm.TrafficGoalY; wm.Z = wm.TrafficGoalZ; wm.AiState = 0; wm.WarpVisualProgress = 0f; }
                return;
            }
            wm.ShipShapeId = s.ActiveShip.HullShapeId;
            wm.MaxShield = s.MaxShield;
            wm.MaxArmor = s.MaxArmor;
            wm.MaxHull = s.MaxHull;
            wm.Dps = (float)(38.0 * s.WingmanBonusMultiplier * (1.0 + s.SkillLevels.GetValueOrDefault(SkillType.Gunnery) * 0.14));

            // Self-sufficient active tank: Wingman runs her own Shield Booster & Armor Repairer when damaged
            _wingmanRepairTimer -= dt;
            if (_wingmanRepairTimer <= 0f)
            {
                _wingmanRepairTimer = 2.2f;
                if (wm.Shield < wm.MaxShield * 0.85f)
                    wm.Shield = Math.Min(wm.MaxShield, wm.Shield + wm.MaxShield * 0.18f);
                if (wm.Armor < wm.MaxArmor * 0.90f)
                    wm.Armor = Math.Min(wm.MaxArmor, wm.Armor + wm.MaxArmor * 0.14f);
            }
            _wingmanDroneTimer -= dt;

            // 1. Combat priority (respects Passive Mode and Focus Fire vs Scatter radio command!)
            var hostiles = s.Entities.Where(e => e.Type == EntityType.PirateRat && !e.IsPolice && e.Hull > 0f).ToList();
            SpaceEntity? combatTarget = null;
            if (!_wingmanPassiveMode && s.GateCloakRemainingSec <= 0f && hostiles.Count > 0)
            {
                string? playerPrimary = s.SelectedEntityId ?? s.LockedEntityIds.FirstOrDefault();
                if (!_wingmanScatterMode && playerPrimary != null)
                    combatTarget = hostiles.FirstOrDefault(h => h.Id == playerPrimary);
                if (combatTarget == null && _wingmanScatterMode && playerPrimary != null)
                    combatTarget = hostiles.FirstOrDefault(h => h.Id != playerPrimary);
                combatTarget ??= hostiles.OrderBy(h => Dist(wm.X, wm.Y, wm.Z, h.X, h.Y, h.Z)).First();
            }

            if (combatTarget != null)
            {
                float dist = Dist(wm.X, wm.Y, wm.Z, combatTarget.X, combatTarget.Y, combatTarget.Z);
                float orbitDist = combatTarget.IsDreadnought ? 26f : 16f;
                float dx = (combatTarget.X - wm.X) / Math.Max(0.01f, dist);
                float dy = (combatTarget.Y - wm.Y) / Math.Max(0.01f, dist);
                float dz = (combatTarget.Z - wm.Z) / Math.Max(0.01f, dist);
                float tanX = -dz, tanZ = dx;
                float radial = dist > orbitDist + 4f ? 0.85f : (dist < orbitDist - 3f ? -0.45f : 0.0f);
                float vx = dx * radial + tanX * 0.88f, vz = dz * radial + tanZ * 0.88f;
                float vLen = MathF.Sqrt(vx * vx + vz * vz);
                if (vLen > 0.01f) { vx /= vLen; vz /= vLen; }
                float spd = (Math.Max(185f, wm.SpeedMs) / 46f) * dt;
                wm.X += vx * spd; wm.Y += dy * spd * 0.35f; wm.Z += vz * spd;
                float desiredYaw = MathF.Atan2(vx, vz);
                float yawDiff = desiredYaw - wm.HeadingYaw;
                while (yawDiff > MathF.PI) yawDiff -= MathF.Tau;
                while (yawDiff < -MathF.PI) yawDiff += MathF.Tau;
                wm.HeadingYaw += yawDiff * Math.Min(1f, dt * 3.5f);

                wm.AiFireCooldown -= dt;
                if (wm.AiFireCooldown <= 0f && dist <= 44f)
                {
                    wm.AiFireCooldown = 1.05f;
                    UpsertBeam(s, "wingman_atk", wm.X, wm.Y, wm.Z, combatTarget.X, combatTarget.Y, combatTarget.Z,
                        0.18f, 0.92f, 0.55f, 0.24f, false, 0.40f);
                    ApplyDamageToRat(s, combatTarget, wm.Dps, DamageType.Thermal, 0.25f, "ALLY");
                }
                // Wingman's active combat drones attack hostiles just like player drones!
                int wmDroneCount = s.ActiveShip.DroneBandwidth;
                if (wmDroneCount > 0 && _wingmanDroneTimer <= 0f && dist <= 48f && combatTarget.Hull > 0f)
                {
                    _wingmanDroneTimer = 1.75f;
                    double droneMult = 1.0 + s.SkillLevels.GetValueOrDefault(SkillType.DroneOps) * 0.12;
                    float droneDps = (float)(16.0 * wmDroneCount * droneMult * s.WingmanBonusMultiplier);
                    for (int di = 0; di < wmDroneCount; di++)
                    {
                        UpsertBeam(s, $"wm_drone_atk_{di}", wm.X, wm.Y, wm.Z, combatTarget.X, combatTarget.Y, combatTarget.Z,
                            1.00f, 0.72f, 0.24f, 0.16f, false, 0.45f);
                    }
                    ApplyDamageToRat(s, combatTarget, droneDps, DamageType.Kinetic, 0.22f, "ALLY");
                }
                return;
            }

            // 2. Independent Mining: pick a DIFFERENT asteroid away from the player and mine it (unless in Follow Me or Keep Distance mode!)
            var rocks = (_wingmanFollowMode || _wingmanKeepDistanceMode) ? new List<SpaceEntity>() : s.Entities.Where(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0).ToList();
            if (rocks.Count > 0)
            {
                var rock = _wingmanTargetRockId != null ? rocks.FirstOrDefault(r => r.Id == _wingmanTargetRockId) : null;
                if (rock == null)
                {
                    rock = rocks
                        .Where(r => r.Id != s.SelectedEntityId && Dist(r.X, r.Y, r.Z, s.ShipX, s.ShipY, s.ShipZ) >= 14f)
                        .OrderBy(r => Dist(wm.X, wm.Y, wm.Z, r.X, r.Y, r.Z))
                        .FirstOrDefault() ?? rocks.Last();
                    _wingmanTargetRockId = rock.Id;
                }
                float rDist = Dist(wm.X, wm.Y, wm.Z, rock.X, rock.Y, rock.Z);
                float mineOrbit = Math.Max(8f, rock.Radius + 5.5f);
                float dx = (rock.X - wm.X) / Math.Max(0.01f, rDist);
                float dy = (rock.Y - wm.Y) / Math.Max(0.01f, rDist);
                float dz = (rock.Z - wm.Z) / Math.Max(0.01f, rDist);
                float tanX = -dz, tanZ = dx;
                float radial = rDist > mineOrbit + 3f ? 0.85f : (rDist < mineOrbit - 2f ? -0.35f : 0.0f);
                float vx = dx * radial + tanX * 0.70f, vz = dz * radial + tanZ * 0.70f;
                float vLen = MathF.Sqrt(vx * vx + vz * vz);
                if (vLen > 0.01f) { vx /= vLen; vz /= vLen; }
                float spd = (Math.Max(150f, wm.SpeedMs) / 52f) * dt;
                wm.X += vx * spd; wm.Y += dy * spd * 0.3f; wm.Z += vz * spd;
                float desiredYaw = MathF.Atan2(vx, vz);
                float yawDiff = desiredYaw - wm.HeadingYaw;
                while (yawDiff > MathF.PI) yawDiff -= MathF.Tau;
                while (yawDiff < -MathF.PI) yawDiff += MathF.Tau;
                wm.HeadingYaw += yawDiff * Math.Min(1f, dt * 3.0f);

                // Keep active wingman mining beam anchored to her live position as she orbits the asteroid
                var existingMineBeam = s.Beams.FirstOrDefault(b => b.Id == "wingman_mine");
                if (existingMineBeam != null)
                {
                    existingMineBeam.FromX = wm.X;
                    existingMineBeam.FromY = wm.Y;
                    existingMineBeam.FromZ = wm.Z;
                    existingMineBeam.ToX = rock.X;
                    existingMineBeam.ToY = rock.Y;
                    existingMineBeam.ToZ = rock.Z;
                }

                // Wingman's active mining drones mine alongside her mining laser!
                int wmMineDrones = s.ActiveShip.DroneBandwidth;
                if (wmMineDrones > 0 && rDist <= mineOrbit + 14f && _wingmanDroneTimer <= 0f && rock.RemainingUnits > 0)
                {
                    _wingmanDroneTimer = 2.0f;
                    for (int di = 0; di < wmMineDrones; di++)
                    {
                        UpsertBeam(s, $"wm_drone_mine_{di}", wm.X, wm.Y, wm.Z, rock.X, rock.Y, rock.Z,
                            1.00f, 0.78f, 0.28f, 0.14f, true, 0.55f);
                    }
                    if (rock.OreType.HasValue && s.OreHoldUsedM3() < s.OreHoldCapacityM3())
                    {
                        var ore = rock.OreType.Value;
                        double droneMult = 1.0 + s.SkillLevels.GetValueOrDefault(SkillType.DroneOps) * 0.12;
                        int dUnits = Math.Min(rock.RemainingUnits, (int)Math.Max(1, Math.Round(2.5 * wmMineDrones * droneMult * s.WingmanBonusMultiplier)));
                        rock.RemainingUnits -= dUnits;
                        s.OreHold[ore] = s.OreHold.GetValueOrDefault(ore) + dUnits;
                        s.Wealth.TotalOreMinedM3 += dUnits * ResourceCatalog.Ore(ore).VolumeM3;
                        if (rock.RemainingUnits <= 0)
                        {
                            s.Entities.Remove(rock);
                            _wingmanTargetRockId = null;
                        }
                        _dirty = true;
                    }
                }

                _wingmanMineTimer -= dt;
                if (rDist <= mineOrbit + 8f && _wingmanMineTimer <= 0f)
                {
                    _wingmanMineTimer = 2.6f;
                    UpsertBeam(s, "wingman_mine", wm.X, wm.Y, wm.Z, rock.X, rock.Y, rock.Z,
                        0.98f, 0.72f, 0.22f, 0.22f, true, 1.8f);
                    if (rock.OreType.HasValue && s.OreHoldUsedM3() < s.OreHoldCapacityM3())
                    {
                        var ore = rock.OreType.Value;
                        int units = Math.Min(rock.RemainingUnits, (int)Math.Max(2, Math.Round(4 * s.WingmanBonusMultiplier)));
                        rock.RemainingUnits -= units;
                        s.OreHold[ore] = s.OreHold.GetValueOrDefault(ore) + units;
                        if (rock.RemainingUnits <= 0) { s.Entities.Remove(rock); _wingmanTargetRockId = null; }
                    }
                }
                return;
            }

            // 3. Follow Me / Keep Distance / Idle patrol orbit nearby
            float dist2 = Dist(wm.X, wm.Y, wm.Z, s.ShipX, s.ShipY, s.ShipZ);
            float idleOrbit = _wingmanKeepDistanceMode ? 36f : (_wingmanFollowMode ? 10f : (_wingmanScatterMode ? 28f : 20f));
            float idx = (s.ShipX - wm.X) / Math.Max(0.01f, dist2);
            float idy = (s.ShipY - wm.Y) / Math.Max(0.01f, dist2);
            float idz = (s.ShipZ - wm.Z) / Math.Max(0.01f, dist2);
            float itx = -idz, itz = idx;
            float irad = dist2 > idleOrbit + 6f ? 0.85f : (dist2 < idleOrbit - 4f ? -0.45f : 0.0f);
            float ivx = idx * irad + itx * 0.85f, ivz = idz * irad + itz * 0.85f;
            float ivLen = MathF.Sqrt(ivx * ivx + ivz * ivz);
            if (ivLen > 0.01f) { ivx /= ivLen; ivz /= ivLen; }
            float ispd = (Math.Max(160f, wm.SpeedMs) / 50f) * dt;
            wm.X += ivx * ispd; wm.Y += idy * ispd * 0.35f; wm.Z += ivz * ispd;
            float idYaw = MathF.Atan2(ivx, ivz);
            float iDiff = idYaw - wm.HeadingYaw;
            while (iDiff > MathF.PI) iDiff -= MathF.Tau;
            while (iDiff < -MathF.PI) iDiff += MathF.Tau;
            wm.HeadingYaw += iDiff * Math.Min(1f, dt * 3.0f);
        }
    }

    private void StartStationUndockWar(GameState s)
    {
        if (_stationWarActive && _stationWarSiteId == s.CurrentSiteId) return;
        _stationWarActive = true;
        _stationWarSiteId = s.CurrentSiteId;
        _stationWarReinforceTimer = 1.5f;
        AppendLog("[LOCAL] AEGIS Fleet Command: RED ALERT! Cartel gank fleet on station undock! Cyno lit — ALL AEGIS capitals and subcaps, JUMP JUMP JUMP!", 0xFF38BDF8);
        AppendLog("[LOCAL] Vex \"Reaper\" Kane: OH SHIT, AEGIS LIT A CYNO! ALL CARTEL DREADNOUGHTS AND FLEETS — COUNTER-DROP ON STATION UNDOCK! BURN THEM ALL!", 0xFFEF4444);
        ShowToast("STATION UNDOCK FLEET WAR ERUPTED!");
        SpawnStationWarWave(s, spawnPolice: true, spawnGankers: true);
    }

    private static readonly int[] SubcapHullShapes = { 0, 1, 2, 3, 4, 6, 7 };

    private int PickUniqueHullShape(List<SpaceEntity> entities, bool forPolice)
    {
        var used = entities
            .Where(e => e.Type == EntityType.PirateRat && e.IsPolice == forPolice && !e.IsDreadnought)
            .Select(e => e.ShipShapeId)
            .ToHashSet();
        var unused = SubcapHullShapes.Where(id => !used.Contains(id)).ToList();
        if (unused.Count > 0) return unused[_rng.Next(unused.Count)];
        return SubcapHullShapes[_rng.Next(SubcapHullShapes.Length)];
    }

    private void DeduplicateFleetHullShapes(List<SpaceEntity> entities)
    {
        var usedByFaction = new Dictionary<int, HashSet<int>>();
        foreach (var e in entities)
        {
            if (e.Type != EntityType.PirateRat || e.IsDreadnought) continue;
            int factionKey = e.IsPolice ? 1 : (e.IsAlien ? 2 : 0);
            if (!usedByFaction.TryGetValue(factionKey, out var used))
            {
                used = new HashSet<int>();
                usedByFaction[factionKey] = used;
            }
            if (!used.Add(e.ShipShapeId))
            {
                var unused = SubcapHullShapes.Where(id => !used.Contains(id)).ToList();
                if (unused.Count > 0)
                {
                    e.ShipShapeId = unused[_rng.Next(unused.Count)];
                    used.Add(e.ShipShapeId);
                }
            }
        }
    }

    private void SpawnStationWarWave(GameState s, bool spawnPolice, bool spawnGankers)
    {
        var station = s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
        float bx = station?.X ?? s.ShipX;
        float by = station?.Y ?? s.ShipY;
        float bz = (station?.Z ?? s.ShipZ) + 18f;
        string tag = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString();

        if (spawnPolice)
        {
            int polCount = s.Entities.Count(e => e.IsPolice);
            int toAdd = Math.Clamp(7 - polCount, 0, 3);
            string[] roles = { "INTERCEPTOR", "GUNNER", "BATTLECRUISER" };
            for (int i = 0; i < toAdd; i++)
            {
                string role = roles[_rng.Next(roles.Length)];
                float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float r = 14f + (float)_rng.NextDouble() * 14f;
                float px = bx + MathF.Cos(a) * r;
                float pz = bz + MathF.Sin(a) * r;
                var pol = CreatePoliceShip($"war_pol_{tag}_{i}", $"AEGIS War {role}", role, px, by + (_rng.Next(-3, 4)), pz);
                pol.ShipShapeId = PickUniqueHullShape(s.Entities, forPolice: true);
                ConfigureWarpIn(s, pol, px, pol.Y, pz, 1.2f + i * 0.2f);
                s.Entities.Add(pol);
            }
            if (!s.Entities.Any(e => e.IsPolice && e.IsDreadnought))
            {
                float dx = bx - 64f;
                float dz = bz + 48f;
                var dread = new SpaceEntity
                {
                    Id = $"war_pol_dread_{tag}", Name = "AEGIS Sovereign Dreadnought", Type = EntityType.PirateRat,
                    IsPolice = true, PoliceRole = "DREADNOUGHT", IsDreadnought = true, ShipShapeId = 5,
                    X = dx, Y = by + 4f, Z = dz, Radius = 4.4f,
                    Shield = 22_000f, MaxShield = 22_000f, Armor = 22_000f, MaxArmor = 22_000f, Hull = 18_000f, MaxHull = 18_000f,
                    Dps = 260f, SpeedMs = 24f, AttackRangeKm = 95f, ScramStrength = 0
                };
                ConfigureWarpIn(s, dread, dx, by + 4f, dz, 1.7f);
                s.Entities.Add(dread);
                AppendLog("[LOCAL] AEGIS Sovereign Dreadnought: Cyno lock acquired — siege green at long range!", 0xFF38BDF8);
            }
        }

        if (spawnGankers)
        {
            int gankCount = s.Entities.Count(e => e.IsGanker);
            int toAdd = Math.Clamp(7 - gankCount, 0, 3);
            for (int i = 0; i < toAdd; i++)
            {
                int tier = _rng.Next(3);
                float a = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float r = 16f + (float)_rng.NextDouble() * 14f;
                float gx = bx + MathF.Cos(a) * r;
                float gz = bz + MathF.Sin(a) * r;
                int gShape = PickUniqueHullShape(s.Entities, forPolice: false);
                string name = tier == 0 ? "Cartel War Interceptor" : tier == 1 ? "Cartel War Brawler" : "Cartel War Battlecruiser";
                var g = new SpaceEntity
                {
                    Id = $"war_gank_{tag}_{i}", Name = name, Type = EntityType.PirateRat,
                    IsGanker = true, GankerRole = "WAR", ShipShapeId = gShape,
                    X = gx, Y = by + (_rng.Next(-3, 4)), Z = gz, Radius = tier == 2 ? 2.1f : tier == 1 ? 1.4f : 0.9f,
                    Shield = tier == 2 ? 6200f : tier == 1 ? 1800f : 500f,
                    MaxShield = tier == 2 ? 6200f : tier == 1 ? 1800f : 500f,
                    Armor = tier == 2 ? 5000f : tier == 1 ? 1400f : 350f,
                    MaxArmor = tier == 2 ? 5000f : tier == 1 ? 1400f : 350f,
                    Hull = tier == 2 ? 3800f : tier == 1 ? 1100f : 260f,
                    MaxHull = tier == 2 ? 3800f : tier == 1 ? 1100f : 260f,
                    Dps = tier == 2 ? 140f : tier == 1 ? 65f : 30f, SpeedMs = tier == 0 ? 290f : 165f
                };
                ConfigureWarpIn(s, g, gx, g.Y, gz, 1.2f + i * 0.2f);
                s.Entities.Add(g);
            }
            if (!s.Entities.Any(e => e.IsGanker && e.IsDreadnought))
            {
                float dx = bx + 64f;
                float dz = bz + 48f;
                var dread = new SpaceEntity
                {
                    Id = $"war_gank_dread_{tag}", Name = "Cartel Reaper Dreadnought", Type = EntityType.PirateRat,
                    IsGanker = true, GankerRole = "DREADNOUGHT", IsDreadnought = true, ShipShapeId = 5,
                    X = dx, Y = by + 4f, Z = dz, Radius = 4.4f,
                    Shield = 22_000f, MaxShield = 22_000f, Armor = 22_000f, MaxArmor = 22_000f, Hull = 18_000f, MaxHull = 18_000f,
                    Dps = 260f, SpeedMs = 24f, AttackRangeKm = 95f
                };
                ConfigureWarpIn(s, dread, dx, by + 4f, dz, 1.7f);
                s.Entities.Add(dread);
                AppendLog("[LOCAL] Cartel Reaper Dreadnought: Counter-cyno hot! Siege cycle active at long range!", 0xFFEF4444);
            }
        }
    }

    private void TickStationWar(GameState s, float dt)
    {
        var station = s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
        if (s.CurrentSiteId != _stationWarSiteId || station == null)
        {
            _stationWarActive = false;
            _stationWarSiteId = null;
            return;
        }

        // Continuous balanced reinforcements while player watches the station undock war
        // Pirates can ONLY call for support/reinforcements when AEGIS Police are actively involved on grid!
        _stationWarReinforceTimer -= dt;
        if (_stationWarReinforceTimer <= 0f)
        {
            _stationWarReinforceTimer = 4.5f;
            int polCount = s.Entities.Count(e => e.IsPolice && e.Hull > 0f);
            int gankCount = s.Entities.Count(e => e.IsGanker && e.Hull > 0f);
            bool policeInvolved = polCount > 0;
            if (!policeInvolved && gankCount == 0)
            {
                _stationWarActive = false;
                _stationWarSiteId = null;
            }
            else if (policeInvolved)
            {
                bool needPol = polCount < 6 || !s.Entities.Any(e => e.IsPolice && e.IsDreadnought);
                bool needGank = gankCount < 6 || !s.Entities.Any(e => e.IsGanker && e.IsDreadnought);
                if (needPol || needGank)
                {
                    SpawnStationWarWave(s, spawnPolice: needPol, spawnGankers: needGank);
                }
            }
        }

        // Gankers actively engage AEGIS Police ships in the war
        var policeList = s.Entities.Where(e => e.IsPolice && e.Hull > 0f).ToList();
        var gankerList = s.Entities.Where(e => e.IsGanker && e.Hull > 0f).ToList();
        if (policeList.Count > 0 && gankerList.Count > 0)
        {
            foreach (var g in gankerList)
            {
                var target = policeList.OrderBy(p => Dist(g.X, g.Y, g.Z, p.X, p.Y, p.Z)).First();
                float dist = Dist(g.X, g.Y, g.Z, target.X, target.Y, target.Z);
                float holdDist = g.IsDreadnought ? 82f : (target.IsDreadnought ? 26f : (g.Radius <= 1.0f ? 13f : g.Radius >= 2.0f ? 22f : 16f));
                float fireRange = g.IsDreadnought ? 95f : 44f;
                bool isMoving = !g.IsDreadnought;
                if (isMoving)
                {
                    float spd = (Math.Max(155f, g.SpeedMs) / 50f) * dt;
                    float dx = (target.X - g.X) / dist;
                    float dy = (target.Y - g.Y) / dist;
                    float dz = (target.Z - g.Z) / dist;
                    float orbitSign = (g.Id.GetHashCode() & 1) == 0 ? 1f : -1f;
                    float tanX = -dz * orbitSign;
                    float tanZ = dx * orbitSign;
                    float radial = dist > holdDist + 3f ? 0.85f : (dist < holdDist - 2.5f ? -0.45f : 0.0f);
                    float tanWeight = dist <= holdDist + 10f ? 0.90f : 0.25f;
                    float vx = dx * radial + tanX * tanWeight;
                    float vz = dz * radial + tanZ * tanWeight;
                    float vLen = MathF.Sqrt(vx * vx + vz * vz);
                    if (vLen > 0.01f) { vx /= vLen; vz /= vLen; }
                    g.X += vx * spd;
                    g.Y += dy * spd * 0.35f;
                    g.Z += vz * spd;
                    float desiredYaw = MathF.Atan2(vx, vz);
                    float yawDiff = desiredYaw - g.HeadingYaw;
                    while (yawDiff > MathF.PI) yawDiff -= MathF.Tau;
                    while (yawDiff < -MathF.PI) yawDiff += MathF.Tau;
                    g.HeadingYaw += yawDiff * Math.Min(1f, dt * 3.5f);
                }
                g.AiFireCooldown -= dt;
                if (g.AiFireCooldown <= 0f && dist <= fireRange)
                {
                    g.AiFireCooldown = g.IsDreadnought ? 1.15f : 0.95f;
                    float siegeMult = g.IsDreadnought ? (isMoving ? 0.65f : 1.60f) : 1.30f;
                    UpsertBeam(s, $"war_g_{g.Id}", g.X, g.Y, g.Z, target.X, target.Y, target.Z,
                        1.0f, 0.25f, 0.18f, g.IsDreadnought ? 0.55f : 0.22f, false, 0.45f);
                    ApplyDamageToRat(s, target, Math.Max(75f, g.Dps * siegeMult), DamageType.Thermal, 0.30f, "ALLY");
                }
            }
        }

        // Station defensive cannons fire directly on nearby NPC gankers!
        if (gankerList.Count > 0 && _npcMinerBeamTimer <= dt)
        {
            var nearestGanker = gankerList.OrderBy(g => Dist(station.X, station.Y, station.Z, g.X, g.Y, g.Z)).First();
            if (Dist(station.X, station.Y, station.Z, nearestGanker.X, nearestGanker.Y, nearestGanker.Z) <= 65f)
            {
                UpsertBeam(s, "station_def_gun", station.X, station.Y + 3f, station.Z, nearestGanker.X, nearestGanker.Y, nearestGanker.Z,
                    0.22f, 0.85f, 1.0f, 0.48f, false, 0.45f);
                ApplyDamageToRat(s, nearestGanker, 220f, DamageType.EM, 0.35f, "ALLY");
            }
        }
    }

    private void ResolveSolidCollisions(GameState s)
    {
        // Solid boundaries & ship-to-ship separation (disabled only while actively in warp/jump)
        bool playerCanCollide = s.FlightMode != FlightMode.Warping && s.FlightMode != FlightMode.Jumping && s.FlightMode != FlightMode.Docked && s.GateCloakRemainingSec <= 0f;
        float playerR = s.ActiveShip.HullShapeId >= 5 ? 3.2f : 1.35f;

        if (playerCanCollide)
        {
            foreach (var e in s.Entities)
            {
                if (e.Type is not (EntityType.PirateRat or EntityType.NpcMiner or EntityType.NpcAlly or EntityType.Station))
                    continue;
                float minSep = playerR + Math.Max(0.8f, e.Radius) + 1.1f;
                float dx = s.ShipX - e.X;
                float dy = s.ShipY - e.Y;
                float dz = s.ShipZ - e.Z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < minSep * minSep)
                {
                    float d = MathF.Sqrt(d2);
                    if (d < 0.01f) { dx = 1f; dy = 0f; dz = 0f; d = 1f; }
                    float push = minSep - d;
                    s.ShipX += (dx / d) * push;
                    s.ShipY += (dy / d) * push * 0.4f;
                    s.ShipZ += (dz / d) * push;
                }
            }
        }

        // Prevent NPC ships from piling up on top of each other
        var ships = s.Entities.Where(e => e.Type is EntityType.PirateRat or EntityType.NpcMiner or EntityType.NpcAlly).ToList();
        for (int i = 0; i < ships.Count; i++)
        {
            var a = ships[i];
            for (int j = i + 1; j < ships.Count; j++)
            {
                var b = ships[j];
                float minSep = Math.Max(0.8f, a.Radius) + Math.Max(0.8f, b.Radius) + ((a.IsDreadnought || b.IsDreadnought) ? 8.0f : 3.8f);
                float dx = b.X - a.X;
                float dy = b.Y - a.Y;
                float dz = b.Z - a.Z;
                float d2 = dx * dx + dy * dy + dz * dz;
                if (d2 < minSep * minSep)
                {
                    float d = MathF.Sqrt(d2);
                    if (d < 0.01f) { dx = 1f; dy = 0f; dz = 0f; d = 1f; }
                    float overlap = (minSep - d) * 0.55f;
                    float nx = dx / d, ny = dy / d, nz = dz / d;
                    if (!a.IsDreadnought) { a.X -= nx * overlap; a.Y -= ny * overlap * 0.3f; a.Z -= nz * overlap; }
                    if (!b.IsDreadnought) { b.X += nx * overlap; b.Y += ny * overlap * 0.3f; b.Z += nz * overlap; }
                }
            }
        }
    }

    private static readonly string[] SpyEncryptedTransmissions =
    {
        "0x7F::A9C2-E41B [CIPHER:VOID-256] :: 4B 6F 72 76 2D 39 1A :: <DECRYPTION KEY REQUIRED>",
        "§§9X-4410::[ENC-BURST]:: Qm91bnR5LUxvY2stMDE= :: 0xE8F1A0 :: <RECIPIENT ONLY>",
        "::SIG-LOCK:: [8C:4D:FA:09:77:B2] // 99.41.07-Δ // <ENCRYPTED TELEMETRY>",
        "0xD4::77B1-C09E [CIPHER:NULL-RSA] :: 56 45 58 2D 47 4E 4B :: <UNREADABLE PAYLOAD>",
        "Δ-RELAY::[SHA-VOID] 3F8A-992C-00E1-BB47 :: <PRIVATE CHANNEL — NO LOCAL KEY>"
    };

    private void TickSpyShipAmbush(GameState s, float dt)
    {
        if (_spyAmbushPhase == 0) return;

        bool stillInOreField = s.FlightMode is not (FlightMode.Docked or FlightMode.Warping or FlightMode.Jumping)
            && s.CurrentSiteId == _spyAmbushSiteId
            && s.CurrentSystem.Security < 0.9;
        if (!stillInOreField)
        {
            s.Entities.RemoveAll(e => e.Type == EntityType.NpcTraffic && e.GankerRole == "SPY");
            _spyAmbushPhase = 0;
            _spyAmbushTimer = 0f;
            _spyAmbushSiteId = null;
            _spyChatSent = false;
            return;
        }

        var spy = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcTraffic && e.GankerRole == "SPY");

        switch (_spyAmbushPhase)
        {
            case 1:
                if (s.Entities.Any(e => e.Type == EntityType.PirateRat && e.IsGanker)) return;
                _spyAmbushTimer -= dt;
                if (_spyAmbushTimer <= 0f)
                {
                    float ang = (float)_rng.NextDouble() * MathF.PI * 2f;
                    float watchDist = 34f + (float)_rng.NextDouble() * 8f;
                    float gx = s.ShipX + MathF.Cos(ang) * watchDist;
                    float gy = s.ShipY + 3.5f + ((float)_rng.NextDouble() - 0.5f) * 3f;
                    float gz = s.ShipZ + MathF.Sin(ang) * watchDist;
                    float sx = gx + MathF.Cos(ang) * 165f;
                    float sy = gy + ((float)_rng.NextDouble() - 0.5f) * 14f;
                    float sz = gz + MathF.Sin(ang) * 165f;
                    s.NpcWarpInSfxCounter++;
                    s.Entities.Add(new SpaceEntity
                    {
                        Id = $"gank_spy_{Guid.NewGuid():N}"[..15],
                        Name = "Unidentified Recon [???]",
                        Type = EntityType.NpcTraffic,
                        GankerRole = "SPY",
                        X = sx, Y = sy, Z = sz,
                        WarpStartX = sx, WarpStartY = sy, WarpStartZ = sz,
                        TrafficGoalX = gx, TrafficGoalY = gy, TrafficGoalZ = gz,
                        Radius = 1.25f,
                        ShipShapeId = 3,
                        Shield = 8_000f, MaxShield = 8_000f,
                        Armor = 6_000f, MaxArmor = 6_000f,
                        Hull = 5_000f, MaxHull = 5_000f,
                        SpeedMs = 310f,
                        HeadingYaw = MathF.Atan2(gx - sx, gz - sz),
                        AiState = 4, // Warping in
                        AiTimer = 0f,
                        WarpDuration = 2.4f,
                        WarpVisualProgress = 0f
                    });
                    _spyAmbushPhase = 2;
                }
                break;

            case 2:
                if (spy == null) { _spyAmbushPhase = 0; return; }
                spy.AiTimer += dt;
                {
                    float u = Math.Clamp(spy.AiTimer / Math.Max(0.2f, spy.WarpDuration), 0f, 1f);
                    float inv = 1f - u;
                    float ease = 1f - inv * inv * inv;
                    if (u >= 1f)
                    {
                        spy.X = spy.TrafficGoalX; spy.Y = spy.TrafficGoalY; spy.Z = spy.TrafficGoalZ;
                        spy.HeadingYaw = MathF.Atan2(s.ShipX - spy.X, s.ShipZ - spy.Z);
                        spy.AiState = 0;
                        spy.AiTimer = 0f;
                        spy.WarpVisualProgress = 0f;
                        _spyAmbushPhase = 3;
                        _spyAmbushTimer = 30f;
                        _spyChatSent = false;
                    }
                    else
                    {
                        spy.X = spy.WarpStartX + (spy.TrafficGoalX - spy.WarpStartX) * ease;
                        spy.Y = spy.WarpStartY + (spy.TrafficGoalY - spy.WarpStartY) * ease;
                        spy.Z = spy.WarpStartZ + (spy.TrafficGoalZ - spy.WarpStartZ) * ease;
                        spy.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                    }
                }
                break;

            case 3:
                if (spy == null) { _spyAmbushPhase = 0; return; }
                _spyAmbushTimer -= dt;
                spy.HeadingYaw = MathF.Atan2(s.ShipX - spy.X, s.ShipZ - spy.Z);
                spy.WarpVisualProgress = 0f;
                if (!_spyChatSent && _spyAmbushTimer <= 20f)
                {
                    _spyChatSent = true;
                    string cipher = SpyEncryptedTransmissions[_rng.Next(SpyEncryptedTransmissions.Length)];
                    AppendLog($"[LOCAL] [ENCRYPTED // ???]: {cipher}", 0xFFC084FC);
                }
                if (_spyAmbushTimer <= 0f)
                {
                    float outAng = MathF.Atan2(spy.Z - s.ShipZ, spy.X - s.ShipX) + ((float)_rng.NextDouble() - 0.5f) * 0.4f;
                    spy.WarpStartX = spy.X; spy.WarpStartY = spy.Y; spy.WarpStartZ = spy.Z;
                    spy.TrafficGoalX = spy.X + MathF.Cos(outAng) * 175f;
                    spy.TrafficGoalY = spy.Y + ((float)_rng.NextDouble() - 0.5f) * 14f;
                    spy.TrafficGoalZ = spy.Z + MathF.Sin(outAng) * 175f;
                    spy.HeadingYaw = MathF.Atan2(spy.TrafficGoalX - spy.X, spy.TrafficGoalZ - spy.Z);
                    spy.AiState = 5; // Warping out
                    spy.AiTimer = 0f;
                    spy.WarpDuration = 2.2f;
                    spy.WarpVisualProgress = 0f;
                    s.NpcWarpOutSfxCounter++;
                    _spyAmbushPhase = 4;
                }
                break;

            case 4:
                if (spy == null) { _spyAmbushPhase = 5; _spyAmbushTimer = 30f; return; }
                spy.AiTimer += dt;
                {
                    float u = Math.Clamp(spy.AiTimer / Math.Max(0.2f, spy.WarpDuration), 0f, 1f);
                    float ease = u * u * u;
                    if (u >= 1f)
                    {
                        s.Entities.Remove(spy);
                        _spyAmbushPhase = 5;
                        _spyAmbushTimer = 30f;
                    }
                    else
                    {
                        spy.X = spy.WarpStartX + (spy.TrafficGoalX - spy.WarpStartX) * ease;
                        spy.Y = spy.WarpStartY + (spy.TrafficGoalY - spy.WarpStartY) * ease;
                        spy.Z = spy.WarpStartZ + (spy.TrafficGoalZ - spy.WarpStartZ) * ease;
                        spy.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                    }
                }
                break;

            case 5:
                _spyAmbushTimer -= dt;
                if (_spyAmbushTimer <= 0f)
                {
                    _spyAmbushPhase = 0;
                    _spyAmbushSiteId = null;
                    _spyChatSent = false;
                    if (!s.Entities.Any(e => e.Type == EntityType.PirateRat && e.IsGanker))
                    {
                        SpawnGankSquad(s, s.ShipX, s.ShipY, s.ShipZ, targetEntityId: null);
                        AppendLog("[LOCAL] Vex \"Reaper\" Kane: Thanks for the warp-in, ghost. Bubble's up—nowhere to run, miner!", 0xFFEF4444);
                    }
                }
                break;
        }
    }

    private void TickNpcMinersAndAllies(GameState s, float dt)
    {
        if (s.FlightMode == FlightMode.Docked)
        {
            _stationWarActive = false;
            _stationWarSiteId = null;
            SettleWingmanRunOnDock(s);
            return;
        }

        if (_stationWarActive)
        {
            TickStationWar(s, dt);
        }

        TickWingman(s, dt);
        ResolveSolidCollisions(s);

        // 1. Subtle mining beams & periodic warp-in / warp-out cycle for outer-rim NPC miners
        // At -5 standing, ALL NPCs (miners, allies, etc.) fire on the player unless tethered!
        bool killOnSightPlayer = s.GetRegionStanding() <= -5 && !s.IsInCitadelTether && s.GateCloakRemainingSec <= 0f;
        _npcMinerBeamTimer -= dt;
        var miners = s.Entities.Where(e => e.Type == EntityType.NpcMiner).ToList();
        var activeMiners = miners.Where(m => m.AiState == 0).ToList();
        if (_npcMinerBeamTimer <= 0f)
        {
            _npcMinerBeamTimer = 1.5f;
            if (killOnSightPlayer)
            {
                var hostileNpcs = s.Entities.Where(e => (e.Type == EntityType.NpcMiner && e.AiState == 0) || e.Type == EntityType.NpcAlly).ToList();
                foreach (var npc in hostileNpcs)
                {
                    if (Dist(npc.X, npc.Y, npc.Z, s.ShipX, s.ShipY, s.ShipZ) <= 55f)
                    {
                        UpsertBeam(s, $"npc_kos_{npc.Id}", npc.X, npc.Y, npc.Z, s.ShipX, s.ShipY, s.ShipZ,
                            1.0f, 0.24f, 0.18f, 0.18f, false, 0.45f);
                        ApplyDamageToPlayer(s, npc.Type == EntityType.NpcAlly ? 55f : 28f, DamageType.Thermal, 0.15f);
                    }
                }
            }
            else if (activeMiners.Count > 0)
            {
                var rocks = s.Entities.Where(e => e.Type == EntityType.Asteroid).ToList();
                if (rocks.Count > 0)
                {
                    foreach (var m in activeMiners)
                    {
                        var nearestRock = rocks.OrderBy(r => Dist(m.X, m.Y, m.Z, r.X, r.Y, r.Z)).FirstOrDefault();
                        if (nearestRock != null && Dist(m.X, m.Y, m.Z, nearestRock.X, nearestRock.Y, nearestRock.Z) <= 32f)
                        {
                            UpsertBeam(s, $"npc_mine_{m.Id}", m.X, m.Y, m.Z, nearestRock.X, nearestRock.Y, nearestRock.Z,
                                0.95f, 0.78f, 0.25f, 0.09f, true, 1.4f);
                        }
                    }
                }
            }
        }
        bool gankersActive = s.Entities.Any(e => e.Type == EntityType.PirateRat && e.IsGanker);
        foreach (var m in miners)
        {
            if (m.AiState == 0) // Mining -> periodically warp out to drop off ore
            {
                m.WarpVisualProgress = 0f;
                if (!gankersActive)
                {
                    m.AiTimer -= dt;
                    if (m.AiTimer <= 0f)
                    {
                        float outAng = MathF.Atan2(m.Z + 8f, m.X) + ((float)_rng.NextDouble() - 0.5f) * 0.5f;
                        m.WarpStartX = m.X; m.WarpStartY = m.Y; m.WarpStartZ = m.Z;
                        m.TrafficGoalX = MathF.Cos(outAng) * 165f;
                        m.TrafficGoalY = m.Y + ((float)_rng.NextDouble() - 0.5f) * 14f;
                        m.TrafficGoalZ = MathF.Sin(outAng) * 165f - 8f;
                        m.HeadingYaw = MathF.Atan2(m.TrafficGoalX - m.X, m.TrafficGoalZ - m.Z);
                        m.AiState = 5; // WarpingOut
                        m.AiTimer = 0f;
                        m.WarpDuration = 2.0f;
                        s.NpcWarpOutSfxCounter++;
                    }
                }
            }
            else if (m.AiState == 5) // WarpingOut
            {
                m.AiTimer += dt;
                float u = Math.Clamp(m.AiTimer / Math.Max(0.2f, m.WarpDuration), 0f, 1f);
                float ease = u * u * u;
                m.X = m.WarpStartX + (m.TrafficGoalX - m.WarpStartX) * ease;
                m.Y = m.WarpStartY + (m.TrafficGoalY - m.WarpStartY) * ease;
                m.Z = m.WarpStartZ + (m.TrafficGoalZ - m.WarpStartZ) * ease;
                m.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    m.AiState = 3; // OffGrid
                    m.AiTimer = 14f + (float)_rng.NextDouble() * 16f;
                    m.WarpVisualProgress = 0f;
                    m.X = 9999f;
                }
            }
            else if (m.AiState == 3) // OffGrid waiting to warp back in
            {
                m.AiTimer -= dt;
                if (m.AiTimer <= 0f)
                {
                    var rocks = s.Entities.Where(e => e.Type == EntityType.Asteroid).ToList();
                    float angle, gx, gy, gz;
                    if (rocks.Count > 0)
                    {
                        var rock = rocks[_rng.Next(rocks.Count)];
                        angle = MathF.Atan2(rock.Z + 8f, rock.X) + ((float)_rng.NextDouble() - 0.5f) * 0.45f;
                        float offset = rock.Radius + 5.5f + (float)_rng.NextDouble() * 3.5f;
                        gx = rock.X + MathF.Cos(angle) * offset;
                        gy = rock.Y + ((float)_rng.NextDouble() - 0.5f) * 2.0f;
                        gz = rock.Z + MathF.Sin(angle) * offset;
                    }
                    else
                    {
                        angle = (float)_rng.NextDouble() * MathF.PI * 2f;
                        float rad = 28f + (float)_rng.NextDouble() * 5f;
                        gx = MathF.Cos(angle) * rad;
                        gy = ((float)_rng.NextDouble() - 0.5f) * 4f;
                        gz = MathF.Sin(angle) * rad - 8f;
                    }
                    m.WarpStartX = MathF.Cos(angle) * 175f;
                    m.WarpStartY = gy + ((float)_rng.NextDouble() - 0.5f) * 12f;
                    m.WarpStartZ = MathF.Sin(angle) * 175f - 8f;
                    m.X = m.WarpStartX; m.Y = m.WarpStartY; m.Z = m.WarpStartZ;
                    m.TrafficGoalX = gx; m.TrafficGoalY = gy; m.TrafficGoalZ = gz;
                    m.HeadingYaw = MathF.Atan2(gx - m.X, gz - m.Z);
                    m.AiState = 4; // WarpingIn
                    m.AiTimer = 0f;
                    m.WarpDuration = 2.3f;
                    s.NpcWarpInSfxCounter++;
                }
            }
            else if (m.AiState == 4) // WarpingIn deceleration
            {
                m.AiTimer += dt;
                float u = Math.Clamp(m.AiTimer / Math.Max(0.2f, m.WarpDuration), 0f, 1f);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                m.X = m.WarpStartX + (m.TrafficGoalX - m.WarpStartX) * ease;
                m.Y = m.WarpStartY + (m.TrafficGoalY - m.WarpStartY) * ease;
                m.Z = m.WarpStartZ + (m.TrafficGoalZ - m.WarpStartZ) * ease;
                m.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    m.X = m.TrafficGoalX; m.Y = m.TrafficGoalY; m.Z = m.TrafficGoalZ;
                    m.AiState = 0; // Mining
                    m.AiTimer = 45f + (float)_rng.NextDouble() * 45f;
                    m.WarpVisualProgress = 0f;
                }
            }
        }

        // 2. Check if player saved an NPC miner from gankers
        if (_minerUnderAttackRewardPending)
        {
            bool anyGankerLeft = s.Entities.Any(e => e.Type == EntityType.PirateRat && e.IsGanker);
            if (!anyGankerLeft)
            {
                _minerUnderAttackRewardPending = false;
                var survivor = miners.FirstOrDefault();
                if (survivor != null)
                {
                    long reward = 250_000L;
                    s.Credits += reward;
                    s.Wealth.SessionEarnedCr += reward;
                    AppendLog($"[LOCAL] {survivor.Name}: Holy shit, you actually wasted them! Thank you! Sending {reward:N0} Cr to your wallet!", 0xFF22C55E);
                    ShowToast($"MINER SAVED! +{reward:N0} Cr");
                    _dirty = true;
                }
            }
        }

        // 3. Periodic ambient ganking of outer-rim NPC miners (disabled in +0.9/+1.0 starter Core-Sec, much rarer in Core-Sec)
        var onGridMiners = miners.Where(m => m.AiState == 0 && MathF.Abs(m.X) < 500f).ToList();
        if (s.CurrentSystem.Security < 0.9f && onGridMiners.Count > 0 && !s.Entities.Any(e => e.Type == EntityType.PirateRat && e.IsGanker))
        {
            _ambientGankTimer -= dt;
            if (_ambientGankTimer <= 0f)
            {
                _ambientGankTimer = ComputeAmbientGankInterval(s.CurrentSystem.Security);
                var victim = onGridMiners[_rng.Next(onGridMiners.Count)];
                victim.Shield = victim.MaxShield;
                victim.Armor = victim.MaxArmor;
                victim.Hull = victim.MaxHull;
                SpawnGankSquad(s, victim.X, victim.Y, victim.Z, victim.Id);
                _minerUnderAttackRewardPending = true;
                AppendLog($"[LOCAL] Vex \"Reaper\" Kane: Drop the ore, {victim.Name}, or I will fucking destroy your ship and sell the scraps!", 0xFFEF4444);
                AppendLog($"[LOCAL] {victim.Name}: MAYDAY! Anyone in local, please help me! Red gank squad just bubbled and scrammed me on the outer rim!", 0xFFFAAD3F);
            }
        }

        // 3b. Ore Field Spy Ship -> 30s creepy watch + encrypted chat -> warp out -> 30s later gankers warp in & bubble
        TickSpyShipAmbush(s, dt);

        // 4. Allied Response Ships hunt and destroy hostiles killing the player (with staggered reinforcement teams)
        var allies = s.Entities.Where(e => e.Type == EntityType.NpcAlly && !e.IsWingman).ToList();
        var hostiles = s.Entities.Where(e => e.Type == EntityType.PirateRat || (e.Type == EntityType.WarpBubble && e.IsGanker)).ToList();

        if (_allyHelpActive)
        {
            if (hostiles.Count == 0)
            {
                _allyHelpActive = false;
                _allyReinforceWavesSpawned = 0;
            }
            else
            {
                _allyReinforceTimer -= dt;
                if (_allyReinforceTimer <= 0f && allies.Count < 10)
                {
                    _allyReinforceWavesSpawned++;
                    int waveSize = _rng.Next(2, 4); // 2-3 ships per reinforcement team
                    SpawnAlliedHelp(s, waveSize);
                    allies = s.Entities.Where(e => e.Type == EntityType.NpcAlly).ToList();
                    AppendLog($"[LOCAL] Defense Fleet Reinforcements: Team #{_allyReinforceWavesSpawned} ({waveSize} ships) warping in to assist!", 0xFF22C55E);
                    _allyReinforceTimer = 5.5f;
                }
            }
        }

        if (allies.Count > 0)
        {
            if (hostiles.Count == 0)
            {
                _allyCleanupTimer += dt;
                if (_allyCleanupTimer >= 6f)
                {
                    foreach (var a in allies) s.Entities.Remove(a);
                    AppendLog("[LOCAL] Cmdr. Vance (Defense Fleet): Hostiles eliminated. Defense wing warping back to Starport. Fly safe!", 0xFF22C55E);
                }
            }
            else
            {
                _allyCleanupTimer = 0f;
                foreach (var ally in allies)
                {
                    if (ally.AiState == 4) // WarpingIn deceleration
                    {
                        ally.AiTimer += dt;
                        float u = Math.Clamp(ally.AiTimer / Math.Max(0.2f, ally.WarpDuration), 0f, 1f);
                        float inv = 1f - u;
                        float ease = 1f - inv * inv * inv;
                        ally.X = ally.WarpStartX + (ally.TrafficGoalX - ally.WarpStartX) * ease;
                        ally.Y = ally.WarpStartY + (ally.TrafficGoalY - ally.WarpStartY) * ease;
                        ally.Z = ally.WarpStartZ + (ally.TrafficGoalZ - ally.WarpStartZ) * ease;
                        ally.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                        if (u >= 1f)
                        {
                            ally.X = ally.TrafficGoalX;
                            ally.Y = ally.TrafficGoalY;
                            ally.Z = ally.TrafficGoalZ;
                            ally.AiState = 0;
                            ally.AiTimer = 0f;
                            ally.WarpVisualProgress = 0f;
                        }
                        continue;
                    }
                    var target = hostiles.OrderBy(h => Dist(ally.X, ally.Y, ally.Z, h.X, h.Y, h.Z)).First();
                    float dx = target.X - ally.X;
                    float dy = target.Y - ally.Y;
                    float dz = target.Z - ally.Z;
                    float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    float allyOrbitDist = target.IsDreadnought ? 26f : 15f;
                    float spd = (Math.Max(160f, ally.SpeedMs) / 50f) * dt;
                    float dirX = dx / Math.Max(0.01f, dist), dirY = dy / Math.Max(0.01f, dist), dirZ = dz / Math.Max(0.01f, dist);
                    float orbitSign = (ally.Id.GetHashCode() & 1) == 0 ? 1f : -1f;
                    float tanX = -dirZ * orbitSign, tanZ = dirX * orbitSign;
                    float radial = dist > allyOrbitDist + 3f ? 0.85f : (dist < allyOrbitDist - 2.5f ? -0.45f : 0.0f);
                    float tanWeight = dist <= allyOrbitDist + 10f ? 0.90f : 0.25f;
                    float vx = dirX * radial + tanX * tanWeight;
                    float vz = dirZ * radial + tanZ * tanWeight;
                    float vLen = MathF.Sqrt(vx * vx + vz * vz);
                    if (vLen > 0.01f) { vx /= vLen; vz /= vLen; }
                    ally.X += vx * spd;
                    ally.Y += dirY * spd * 0.35f;
                    ally.Z += vz * spd;
                    float desiredYaw = MathF.Atan2(vx, vz);
                    float yawDiff = desiredYaw - ally.HeadingYaw;
                    while (yawDiff > MathF.PI) yawDiff -= MathF.Tau;
                    while (yawDiff < -MathF.PI) yawDiff += MathF.Tau;
                    ally.HeadingYaw += yawDiff * Math.Min(1f, dt * 3.5f);
                    ally.AiFireCooldown -= dt;
                    if (ally.AiFireCooldown <= 0f && dist <= ally.AttackRangeKm)
                    {
                        ally.AiFireCooldown = 0.85f;
                        UpsertBeam(s, $"ally_{ally.Id}", ally.X, ally.Y, ally.Z, target.X, target.Y, target.Z,
                            0.18f, 0.95f, 0.62f, 0.26f, false, 0.42f);
                        if (target.Type == EntityType.PirateRat)
                        {
                            float dmgMult = target.IsPolice ? 0.85f : 1.55f;
                            ApplyDamageToRat(s, target, ally.Dps * dmgMult, DamageType.EM, 0.45f, "ALLY");
                        }
                        else
                        {
                            target.Hull = Math.Max(0f, target.Hull - ally.Dps * 0.85f);
                            if (target.Hull <= 0f)
                            {
                                s.Explosions.Add(new ExplosionVfx { X = target.X, Y = target.Y, Z = target.Z, Radius = 5f, R = 0.85f, G = 0.25f, B = 0.95f, MaxAge = 1.0f });
                                s.Entities.Remove(target);
                            }
                        }
                    }
                }
            }
        }

        // 5. Living Citadel & Stargate friendly traffic (tethered Titan freighter rift jumps, warping in/out)
        TickCitadelTraffic(s, dt);
        TickStargateTraffic(s, dt);
    }

    private void SpawnInitialStargateTraffic(List<SpaceEntity> list)
    {
        const float gx = 0f, gy = 0f, gz = -16f;
        string[] names =
        {
            "Trade Hauler 'Valkyrie'", "Courier 'Zephyr'", "Bulk Freighter 'Helios'",
            "Shuttle 'Orion'", "Escort Transport 'Aegis'"
        };

        // 2 ships warping IN toward the stargate from deep space
        for (int i = 0; i < 2; i++)
        {
            float ang = i == 0 ? 0.65f : -2.15f;
            float arrivalDist = 38f + i * 8f;
            float startDist = 155f;
            float sx = gx + MathF.Cos(ang) * startDist;
            float sy = i == 0 ? 3.5f : -2.5f;
            float sz = gz + MathF.Sin(ang) * startDist;
            float tx = gx + MathF.Cos(ang) * arrivalDist;
            float ty = sy * 0.4f;
            float tz = gz + MathF.Sin(ang) * arrivalDist;
            bool isFreighter = i == 0;
            list.Add(new SpaceEntity
            {
                Id = $"npc_gate_in_{i}",
                Name = names[i],
                Type = EntityType.NpcTraffic,
                X = sx, Y = sy, Z = sz,
                WarpStartX = sx, WarpStartY = sy, WarpStartZ = sz,
                TrafficGoalX = tx, TrafficGoalY = ty, TrafficGoalZ = tz,
                Radius = isFreighter ? 2.8f : 1.35f,
                ShipShapeId = isFreighter ? 7 : 2,
                SpeedMs = isFreighter ? 58f : 140f,
                HeadingYaw = MathF.Atan2(tx - sx, tz - sz),
                AiState = 4, // WarpingIn
                AiTimer = 0f,
                WarpDuration = 2.4f + i * 0.5f,
                Seed = i * 2.3f
            });
        }

        // 2 ships emerging from the stargate and flying out to warp away
        for (int i = 0; i < 2; i++)
        {
            float outAng = i == 0 ? -0.9f : 1.9f;
            float sx = gx + MathF.Cos(outAng) * (9f + i * 5f);
            float sy = i == 0 ? 1.8f : -2.0f;
            float sz = gz + MathF.Sin(outAng) * (9f + i * 5f);
            float tx = gx + MathF.Cos(outAng) * 44f;
            float ty = sy * 1.4f;
            float tz = gz + MathF.Sin(outAng) * 44f;
            list.Add(new SpaceEntity
            {
                Id = $"npc_gate_out_{i}",
                Name = names[2 + i],
                Type = EntityType.NpcTraffic,
                X = sx, Y = sy, Z = sz,
                TrafficGoalX = tx, TrafficGoalY = ty, TrafficGoalZ = tz,
                Radius = 1.45f,
                ShipShapeId = i == 0 ? 4 : 0,
                SpeedMs = 135f,
                HeadingYaw = MathF.Atan2(tx - sx, tz - sz),
                AiState = 1, // FlyingOut -> will WarpOut
                AiTimer = 0f,
                Seed = 5.1f + i * 1.7f
            });
        }
    }

    private void TickStargateTraffic(GameState s, float dt)
    {
        var gate = s.Entities.FirstOrDefault(e => e.Type == EntityType.Stargate);
        if (gate == null) return;
        var traffic = s.Entities.Where(e => e.Type == EntityType.NpcTraffic).ToList();
        if (traffic.Count == 0) return;

        float gx = gate.X, gy = gate.Y, gz = gate.Z;
        foreach (var ship in traffic)
        {
            ship.Seed += dt;
            float worldSpd = (ship.SpeedMs / 52f) * dt;

            if (ship.AiState == 1) // FlyingOut from gate -> WarpOut
            {
                ship.WarpVisualProgress = 0f;
                float dx = ship.TrafficGoalX - ship.X;
                float dy = ship.TrafficGoalY - ship.Y;
                float dz = ship.TrafficGoalZ - ship.Z;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist < 3.0f)
                {
                    float outAng = MathF.Atan2(ship.Z - gz, ship.X - gx);
                    ship.WarpStartX = ship.X; ship.WarpStartY = ship.Y; ship.WarpStartZ = ship.Z;
                    ship.TrafficGoalX = gx + MathF.Cos(outAng) * 165f;
                    ship.TrafficGoalY = ship.Y + ((float)_rng.NextDouble() - 0.5f) * 10f;
                    ship.TrafficGoalZ = gz + MathF.Sin(outAng) * 165f;
                    ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                    ship.AiState = 5; // WarpingOut
                    ship.AiTimer = 0f;
                    ship.WarpDuration = 1.9f;
                    s.NpcWarpOutSfxCounter++;
                }
                else
                {
                    float desiredYaw = MathF.Atan2(dx, dz);
                    ship.HeadingYaw = NormalizeAngle(ship.HeadingYaw + NormalizeAngle(desiredYaw - ship.HeadingYaw) * Math.Clamp(dt * 2.5f, 0f, 1f));
                    ship.X += (dx / dist) * worldSpd;
                    ship.Y += (dy / dist) * worldSpd * 0.6f;
                    ship.Z += (dz / dist) * worldSpd;
                }
            }
            else if (ship.AiState == 2) // FlyingIn toward gate -> Jump through gate
            {
                ship.WarpVisualProgress = 0f;
                float dx = gx - ship.X;
                float dy = gy - ship.Y;
                float dz = gz - ship.Z;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist < 7.5f)
                {
                    SpawnWormholeVfx(s, gx, gy, gz, isHostile: false, scale: 5.5f);
                    ship.AiState = 3; // OffGrid cooldown
                    ship.AiTimer = 4.0f + (float)_rng.NextDouble() * 6.0f;
                    ship.X = gx + 9999f;
                }
                else
                {
                    float slowFactor = dist < 14f ? Math.Clamp(dist / 14f, 0.35f, 1f) : 1f;
                    float desiredYaw = MathF.Atan2(dx, dz);
                    ship.HeadingYaw = NormalizeAngle(ship.HeadingYaw + NormalizeAngle(desiredYaw - ship.HeadingYaw) * Math.Clamp(dt * 2.5f, 0f, 1f));
                    ship.X += (dx / dist) * worldSpd * slowFactor;
                    ship.Y += (dy / dist) * worldSpd * slowFactor * 0.6f;
                    ship.Z += (dz / dist) * worldSpd * slowFactor;
                }
            }
            else if (ship.AiState == 3) // OffGrid waiting to either WarpIn to gate or emerge from gate
            {
                ship.WarpVisualProgress = 0f;
                ship.AiTimer -= dt;
                if (ship.AiTimer <= 0f)
                {
                    if (_rng.NextDouble() < 0.55)
                    {
                        // Warp IN from deep space toward the Stargate
                        float inAng = (float)_rng.NextDouble() * MathF.PI * 2f;
                        float arrDist = 36f + (float)_rng.NextDouble() * 12f;
                        ship.WarpStartX = gx + MathF.Cos(inAng) * 165f;
                        ship.WarpStartY = ((float)_rng.NextDouble() - 0.5f) * 10f;
                        ship.WarpStartZ = gz + MathF.Sin(inAng) * 165f;
                        ship.X = ship.WarpStartX; ship.Y = ship.WarpStartY; ship.Z = ship.WarpStartZ;
                        ship.TrafficGoalX = gx + MathF.Cos(inAng) * arrDist;
                        ship.TrafficGoalY = ship.WarpStartY * 0.4f;
                        ship.TrafficGoalZ = gz + MathF.Sin(inAng) * arrDist;
                        ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                        ship.AiState = 4; // WarpingIn
                        ship.AiTimer = 0f;
                        ship.WarpDuration = 2.3f;
                        s.NpcWarpInSfxCounter++;
                    }
                    else
                    {
                        // Emerge from Stargate jump flash and fly out to warp away
                        float outAng = (float)_rng.NextDouble() * MathF.PI * 2f;
                        ship.X = gx + MathF.Cos(outAng) * 8f;
                        ship.Y = ((float)_rng.NextDouble() - 0.5f) * 3f;
                        ship.Z = gz + MathF.Sin(outAng) * 8f;
                        ship.TrafficGoalX = gx + MathF.Cos(outAng) * 44f;
                        ship.TrafficGoalY = ship.Y * 1.4f;
                        ship.TrafficGoalZ = gz + MathF.Sin(outAng) * 44f;
                        ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                        SpawnWormholeVfx(s, gx, gy, gz, isHostile: false, scale: 5.0f);
                        ship.AiState = 1; // FlyingOut
                    }
                }
            }
            else if (ship.AiState == 4) // WarpingIn deceleration
            {
                ship.AiTimer += dt;
                float u = Math.Clamp(ship.AiTimer / Math.Max(0.2f, ship.WarpDuration), 0f, 1f);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                ship.X = ship.WarpStartX + (ship.TrafficGoalX - ship.WarpStartX) * ease;
                ship.Y = ship.WarpStartY + (ship.TrafficGoalY - ship.WarpStartY) * ease;
                ship.Z = ship.WarpStartZ + (ship.TrafficGoalZ - ship.WarpStartZ) * ease;
                ship.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    ship.X = ship.TrafficGoalX; ship.Y = ship.TrafficGoalY; ship.Z = ship.TrafficGoalZ;
                    ship.WarpVisualProgress = 0f;
                    ship.AiState = 2; // FlyingIn to gate
                }
            }
            else if (ship.AiState == 5) // WarpingOut acceleration
            {
                ship.AiTimer += dt;
                float u = Math.Clamp(ship.AiTimer / Math.Max(0.2f, ship.WarpDuration), 0f, 1f);
                float ease = u * u * u;
                ship.X = ship.WarpStartX + (ship.TrafficGoalX - ship.WarpStartX) * ease;
                ship.Y = ship.WarpStartY + (ship.TrafficGoalY - ship.WarpStartY) * ease;
                ship.Z = ship.WarpStartZ + (ship.TrafficGoalZ - ship.WarpStartZ) * ease;
                ship.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    ship.WarpVisualProgress = 0f;
                    ship.AiState = 3; // OffGrid
                    ship.AiTimer = 4.0f + (float)_rng.NextDouble() * 6.0f;
                    ship.X = gx + 9999f;
                }
            }
        }
    }

    private void SpawnInitialCitadelTraffic(List<SpaceEntity> list, float citadelRadius)
    {
        const float cx = 0f, cy = 0f, cz = -18f;
        string[] freighterNames = { "Bulk Freighter 'Borealis'", "Heavy Hauler 'Aegis'", "Orbital Freighter 'Titan-IV'" };
        string[] civilianNames = { "Courier 'Vega'", "Shuttle 'Lyra'", "Trade Barge 'Onyx'", "Hauler 'Kestrel'", "Transport 'Nova'" };

        // 3 ships docked outside in tether berths (including 1 massive Titan Freighter with Space-Time Rift Jump Drive)
        for (int i = 0; i < 3; i++)
        {
            bool isTitan = i == 0;
            float ang = isTitan ? -0.55f : (-0.75f + i * 1.15f);
            float dist = citadelRadius + (isTitan ? 19.5f : 11.5f + i * 2.2f);
            float bx = cx + MathF.Cos(ang) * dist;
            float by = isTitan ? 1.2f : (i - 1) * 2.4f;
            float bz = cz + MathF.Sin(ang) * dist;
            list.Add(new SpaceEntity
            {
                Id = $"npc_traffic_dock_{i}",
                Name = isTitan ? "Titan Freighter 'Aurelia Prime'" : civilianNames[i % civilianNames.Length],
                Type = EntityType.NpcTraffic,
                X = bx, Y = by, Z = bz,
                TrafficGoalX = bx, TrafficGoalY = by, TrafficGoalZ = bz,
                Radius = isTitan ? 4.5f : 1.35f,
                ShipShapeId = isTitan ? 7 : (i == 1 ? 2 : 4),
                SpeedMs = isTitan ? 42f : 125f,
                HeadingYaw = ang + MathF.PI * 0.5f,
                IsTitanFreighter = isTitan,
                IsTethered = true,
                AiState = 0, // DockedOutside (tethered)
                AiTimer = isTitan ? 16f : (28f + i * 14f),
                Seed = i * 1.7f
            });
        }

        // 2 ships flying out of the citadel bay (1 massive freighter + 1 shuttle)
        for (int i = 0; i < 2; i++)
        {
            bool isFreighter = i == 0;
            float outAng = i == 0 ? 0.55f : 2.35f;
            float startDist = citadelRadius + 5f + i * 6f;
            float sx = cx + MathF.Cos(outAng) * startDist;
            float sy = isFreighter ? -1.8f : 2.2f;
            float sz = cz + MathF.Sin(outAng) * startDist;
            float gx = cx + MathF.Cos(outAng) * 52f;
            float gy = sy * 1.4f;
            float gz = cz + MathF.Sin(outAng) * 52f;
            list.Add(new SpaceEntity
            {
                Id = $"npc_traffic_out_{i}",
                Name = isFreighter ? freighterNames[1] : civilianNames[2 + i],
                Type = EntityType.NpcTraffic,
                X = sx, Y = sy, Z = sz,
                TrafficGoalX = gx, TrafficGoalY = gy, TrafficGoalZ = gz,
                Radius = isFreighter ? 3.1f : 1.25f,
                ShipShapeId = isFreighter ? 7 : 0,
                SpeedMs = isFreighter ? 52f : 145f,
                HeadingYaw = MathF.Atan2(gx - sx, gz - sz),
                AiState = 1, // FlyingOut
                AiTimer = 0f,
                Seed = 4.2f + i * 2.1f
            });
        }

        // 2 ships flying in toward the citadel to dock
        for (int i = 0; i < 2; i++)
        {
            float inAng = i == 0 ? -2.2f : 1.45f;
            float startDist = 36f + i * 10f;
            float sx = cx + MathF.Cos(inAng) * startDist;
            float sy = i == 0 ? 3.0f : -2.6f;
            float sz = cz + MathF.Sin(inAng) * startDist;
            float gx = cx + MathF.Cos(inAng) * (citadelRadius + 2.5f);
            float gy = 0f;
            float gz = cz + MathF.Sin(inAng) * (citadelRadius + 2.5f);
            list.Add(new SpaceEntity
            {
                Id = $"npc_traffic_in_{i}",
                Name = civilianNames[(i + 3) % civilianNames.Length],
                Type = EntityType.NpcTraffic,
                X = sx, Y = sy, Z = sz,
                TrafficGoalX = gx, TrafficGoalY = gy, TrafficGoalZ = gz,
                Radius = 1.45f,
                ShipShapeId = i == 0 ? 1 : 5,
                SpeedMs = 135f,
                HeadingYaw = MathF.Atan2(gx - sx, gz - sz),
                AiState = 2, // FlyingIn
                AiTimer = 0f,
                Seed = 8.1f + i * 1.9f
            });
        }

        // 1 massive freighter scheduled to warp in shortly
        list.Add(new SpaceEntity
        {
            Id = "npc_traffic_warp_0",
            Name = freighterNames[2],
            Type = EntityType.NpcTraffic,
            X = cx + 9999f, Y = 2.5f, Z = cz + 28f,
            TrafficGoalX = cx + citadelRadius + 4f, TrafficGoalY = 0f, TrafficGoalZ = cz + 4f,
            Radius = 3.15f,
            ShipShapeId = 7,
            SpeedMs = 50f,
            HeadingYaw = -2.0f,
            AiState = 3, // WarpingIn (hidden until timer fires)
            AiTimer = 3.5f,
            Seed = 12.4f
        });
    }

    private void TickCitadelTraffic(GameState s, float dt)
    {
        var citadel = s.Entities.FirstOrDefault(e => e.Type == EntityType.Station);
        if (citadel == null) return;
        var traffic = s.Entities.Where(e => e.Type == EntityType.NpcTraffic).ToList();
        if (traffic.Count == 0) return;

        float cx = citadel.X, cy = citadel.Y, cz = citadel.Z, cr = citadel.Radius;
        foreach (var ship in traffic)
        {
            ship.Seed += dt;
            float worldSpd = (ship.SpeedMs / 52f) * dt;

            // Special tethered Titan Freighter: uses Space-Time Fabric Rift Drive to jump to another station's tether
            if (ship.IsTitanFreighter)
            {
                if (ship.AiState == 0) // Tethered outside station waiting for next rift jump
                {
                    ship.IsTethered = true;
                    ship.RiftPhase = 0f;
                    ship.Y = ship.TrafficGoalY + MathF.Sin(ship.Seed * 0.7f) * 0.28f;
                    ship.AiTimer -= dt;
                    if (ship.AiTimer <= 0f)
                    {
                        ship.AiState = 6; // RiftJumpingOut
                        ship.RiftPhase = 0.01f;
                        var otherSys = GalaxyMap.Systems.FirstOrDefault(sys => sys.Id != s.CurrentSystemId);
                        string destName = otherSys?.StationName ?? "neighboring Starport";
                        AppendLog($"[LOCAL] {ship.Name}: Opening Space-Time Rift — jumping high-value convoy to tethered berth at {destName}.", 0xFF38BDF8);
                    }
                }
                else if (ship.AiState == 6) // Space-Time Rift Jump sequence (0 -> 4.2s)
                {
                    ship.IsTethered = true;
                    float prevPhase = ship.RiftPhase;
                    ship.RiftPhase += dt;
                    if (prevPhase < 2.4f && ship.RiftPhase >= 2.4f)
                    {
                        s.NpcWarpOutSfxCounter++;
                    }
                    if (ship.RiftPhase >= 4.2f)
                    {
                        ship.RiftPhase = 0f;
                        ship.AiState = 3; // OffGrid in another system
                        ship.AiTimer = 24f + (float)_rng.NextDouble() * 14f;
                        ship.X = cx + 9999f;
                    }
                }
                else if (ship.AiState == 3) // OffGrid -> rift back in to tethered berth
                {
                    ship.AiTimer -= dt;
                    if (ship.AiTimer <= 0f)
                    {
                        ship.X = ship.TrafficGoalX;
                        ship.Y = ship.TrafficGoalY;
                        ship.Z = ship.TrafficGoalZ;
                        ship.IsTethered = true;
                        ship.AiState = 0; // Back on tether
                        ship.AiTimer = 30f + (float)_rng.NextDouble() * 18f;
                        SpawnWormholeVfx(s, ship.X, ship.Y, ship.Z, isHostile: false, scale: 9.5f);
                        s.NpcWarpInSfxCounter++;
                    }
                }
                continue;
            }

            if (ship.AiState == 0) // DockedOutside (tethered outside citadel)
            {
                ship.IsTethered = true;
                ship.WarpVisualProgress = 0f;
                ship.Y = ship.TrafficGoalY + MathF.Sin(ship.Seed * 0.9f) * 0.35f;
                ship.AiTimer -= dt;
                if (ship.AiTimer <= 0f)
                {
                    ship.IsTethered = false;
                    float outAng = MathF.Atan2(ship.Z - cz, ship.X - cx) + ((float)_rng.NextDouble() - 0.5f) * 0.6f;
                    ship.TrafficGoalX = cx + MathF.Cos(outAng) * (46f + (float)_rng.NextDouble() * 12f);
                    ship.TrafficGoalY = ((float)_rng.NextDouble() - 0.5f) * 7f;
                    ship.TrafficGoalZ = cz + MathF.Sin(outAng) * (46f + (float)_rng.NextDouble() * 12f);
                    ship.AiState = 1; // FlyingOut
                }
            }
            else if (ship.AiState == 1) // FlyingOut -> initiate WarpOut at perimeter
            {
                ship.IsTethered = false;
                ship.WarpVisualProgress = 0f;
                float dx = ship.TrafficGoalX - ship.X;
                float dy = ship.TrafficGoalY - ship.Y;
                float dz = ship.TrafficGoalZ - ship.Z;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist < 2.8f)
                {
                    float outAng = MathF.Atan2(ship.Z - cz, ship.X - cx);
                    ship.WarpStartX = ship.X; ship.WarpStartY = ship.Y; ship.WarpStartZ = ship.Z;
                    ship.TrafficGoalX = cx + MathF.Cos(outAng) * 165f;
                    ship.TrafficGoalY = ship.Y + ((float)_rng.NextDouble() - 0.5f) * 10f;
                    ship.TrafficGoalZ = cz + MathF.Sin(outAng) * 165f;
                    ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                    ship.AiState = 5; // WarpingOut
                    ship.AiTimer = 0f;
                    ship.WarpDuration = 1.9f;
                    s.NpcWarpOutSfxCounter++;
                }
                else
                {
                    float desiredYaw = MathF.Atan2(dx, dz);
                    ship.HeadingYaw = NormalizeAngle(ship.HeadingYaw + NormalizeAngle(desiredYaw - ship.HeadingYaw) * Math.Clamp(dt * 2.5f, 0f, 1f));
                    ship.X += (dx / dist) * worldSpd;
                    ship.Y += (dy / dist) * worldSpd * 0.6f;
                    ship.Z += (dz / dist) * worldSpd;
                }
            }
            else if (ship.AiState == 2) // FlyingIn -> dock inside citadel or berth outside
            {
                ship.IsTethered = false;
                ship.WarpVisualProgress = 0f;
                float dx = ship.TrafficGoalX - ship.X;
                float dy = ship.TrafficGoalY - ship.Y;
                float dz = ship.TrafficGoalZ - ship.Z;
                float dist = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                if (dist < 3.2f)
                {
                    if (_rng.NextDouble() < 0.38)
                    {
                        float ang = MathF.Atan2(ship.Z - cz, ship.X - cx);
                        float berthDist = cr + (ship.ShipShapeId == 7 ? 16.5f : 12.5f);
                        ship.TrafficGoalX = cx + MathF.Cos(ang) * berthDist;
                        ship.TrafficGoalY = ((float)_rng.NextDouble() - 0.5f) * 4.5f;
                        ship.TrafficGoalZ = cz + MathF.Sin(ang) * berthDist;
                        ship.IsTethered = true;
                        ship.AiState = 0; // DockedOutside
                        ship.AiTimer = 22f + (float)_rng.NextDouble() * 24f;
                    }
                    else
                    {
                        float outAng = (float)_rng.NextDouble() * MathF.PI * 2f;
                        ship.X = cx + MathF.Cos(outAng) * (cr + 2.5f);
                        ship.Y = ((float)_rng.NextDouble() - 0.5f) * 2.5f;
                        ship.Z = cz + MathF.Sin(outAng) * (cr + 2.5f);
                        ship.TrafficGoalX = cx + MathF.Cos(outAng) * (46f + (float)_rng.NextDouble() * 12f);
                        ship.TrafficGoalY = ((float)_rng.NextDouble() - 0.5f) * 7f;
                        ship.TrafficGoalZ = cz + MathF.Sin(outAng) * (46f + (float)_rng.NextDouble() * 12f);
                        ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                        ship.AiState = 1; // FlyingOut
                    }
                }
                else
                {
                    float slowFactor = dist < 12f ? Math.Clamp(dist / 12f, 0.32f, 1f) : 1f;
                    float desiredYaw = MathF.Atan2(dx, dz);
                    ship.HeadingYaw = NormalizeAngle(ship.HeadingYaw + NormalizeAngle(desiredYaw - ship.HeadingYaw) * Math.Clamp(dt * 2.5f, 0f, 1f));
                    ship.X += (dx / dist) * worldSpd * slowFactor;
                    ship.Y += (dy / dist) * worldSpd * slowFactor * 0.6f;
                    ship.Z += (dz / dist) * worldSpd * slowFactor;
                }
            }
            else if (ship.AiState == 3) // OffGrid cooldown -> start WarpingIn from deep space
            {
                ship.WarpVisualProgress = 0f;
                ship.AiTimer -= dt;
                if (ship.AiTimer <= 0f)
                {
                    float inAng = (float)_rng.NextDouble() * MathF.PI * 2f;
                    float arrivalDist = 48f + (float)_rng.NextDouble() * 12f;
                    ship.WarpStartX = cx + MathF.Cos(inAng) * 165f;
                    ship.WarpStartY = ((float)_rng.NextDouble() - 0.5f) * 10f;
                    ship.WarpStartZ = cz + MathF.Sin(inAng) * 165f;
                    ship.X = ship.WarpStartX; ship.Y = ship.WarpStartY; ship.Z = ship.WarpStartZ;
                    ship.TrafficGoalX = cx + MathF.Cos(inAng) * arrivalDist;
                    ship.TrafficGoalY = ship.WarpStartY * 0.4f;
                    ship.TrafficGoalZ = cz + MathF.Sin(inAng) * arrivalDist;
                    ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                    ship.AiState = 4; // WarpingIn
                    ship.AiTimer = 0f;
                    ship.WarpDuration = 2.3f;
                    s.NpcWarpInSfxCounter++;
                }
            }
            else if (ship.AiState == 4) // WarpingIn deceleration
            {
                ship.AiTimer += dt;
                float u = Math.Clamp(ship.AiTimer / Math.Max(0.2f, ship.WarpDuration), 0f, 1f);
                float inv = 1f - u;
                float ease = 1f - inv * inv * inv;
                ship.X = ship.WarpStartX + (ship.TrafficGoalX - ship.WarpStartX) * ease;
                ship.Y = ship.WarpStartY + (ship.TrafficGoalY - ship.WarpStartY) * ease;
                ship.Z = ship.WarpStartZ + (ship.TrafficGoalZ - ship.WarpStartZ) * ease;
                ship.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    ship.X = ship.TrafficGoalX; ship.Y = ship.TrafficGoalY; ship.Z = ship.TrafficGoalZ;
                    ship.WarpVisualProgress = 0f;
                    float inAng = MathF.Atan2(ship.Z - cz, ship.X - cx);
                    ship.TrafficGoalX = cx + MathF.Cos(inAng) * (cr + 2.5f);
                    ship.TrafficGoalY = ((float)_rng.NextDouble() - 0.5f) * 2f;
                    ship.TrafficGoalZ = cz + MathF.Sin(inAng) * (cr + 2.5f);
                    ship.HeadingYaw = MathF.Atan2(ship.TrafficGoalX - ship.X, ship.TrafficGoalZ - ship.Z);
                    ship.AiState = 2; // FlyingIn to dock
                }
            }
            else if (ship.AiState == 5) // WarpingOut acceleration
            {
                ship.AiTimer += dt;
                float u = Math.Clamp(ship.AiTimer / Math.Max(0.2f, ship.WarpDuration), 0f, 1f);
                float ease = u * u * u;
                ship.X = ship.WarpStartX + (ship.TrafficGoalX - ship.WarpStartX) * ease;
                ship.Y = ship.WarpStartY + (ship.TrafficGoalY - ship.WarpStartY) * ease;
                ship.Z = ship.WarpStartZ + (ship.TrafficGoalZ - ship.WarpStartZ) * ease;
                ship.WarpVisualProgress = MathF.Sin(u * MathF.PI);
                if (u >= 1f)
                {
                    ship.WarpVisualProgress = 0f;
                    ship.AiState = 3; // OffGrid cooldown
                    ship.AiTimer = 3.5f + (float)_rng.NextDouble() * 5.0f;
                    ship.X = cx + 9999f;
                }
            }
        }
    }

    public void SendQuickHaggleChat()
    {
        string phrase = QuickHagglePhrases[_rng.Next(QuickHagglePhrases.Length)];
        SendChatMessage(phrase);
    }

    private void ScheduleChatReply(Action<GameState> action, int delayMs = 1900)
    {
        long deliverAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + delayMs;
        _pendingChatReplies.Add((deliverAt, action));
    }

    public void SendChatMessage(string rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText)) return;
        string text = rawText.Trim();
        string lower = text.ToLowerInvariant();

        lock (_lock)
        {
            AppendLog($"[LOCAL] You: {text}", 0xFF38BDF8);

            ScheduleChatReply(s =>
            {
                // 0. Docked Trade & Barter Chat
                if (s.FlightMode == FlightMode.Docked)
                {
                    if (TryHandleDockedTradeChat(s, text, lower))
                        return;
                }

                // 1. Check if player is seeking help
                bool askingForHelp = HelpTokens.Any(tok => lower.Contains(tok));
                if (askingForHelp)
                {
                    if (s.FlightMode == FlightMode.Docked)
                    {
                        AppendLog("[LOCAL] Local Patrol: You're safe inside the Starport hangar, pilot.", 0xFF22C55E);
                        return;
                    }
                    bool hasHostiles = s.Entities.Any(e => e.Type == EntityType.PirateRat);
                    if (hasHostiles)
                    {
                        AppendLog("[LOCAL] Cmdr. Vance (Defense Fleet): Copy that! Defense strike wing warping in now — we'll clear every hostile on grid!", 0xFF22C55E);
                        SpawnAlliedHelp(s, teamSize: 3);
                        _allyHelpActive = true;
                        _allyReinforceWavesSpawned = 1;
                        _allyReinforceTimer = 5.5f;
                    }
                    else
                    {
                        AppendLog("[LOCAL] Local Patrol: Scanners show your grid is clear, pilot. Call again if hostiles drop on you.", 0xFF22C55E);
                    }
                    return;
                }

                // 1a. Wingman Personality & Lore Chat (works Docked or Undocked when Wingman is hired)
                if (s.WingmanHired)
                {
                    if (lower.Contains("whats your name") || lower.Contains("what's your name") || lower.Contains("what is your name") || lower.Contains("your name") || lower.Contains("who is this"))
                    {
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Name's {s.WingmanName}, your contracted Wingman (Loyalty Rank {s.WingmanLoyaltyRank}/10). Ready on your frequency.", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("who are you") || lower.Contains("tell me about yourself") || lower.Contains("what do you do") || lower.Contains("your specialty") || lower.Contains("your role"))
                    {
                        string roleDesc = s.WingmanName switch
                        {
                            "Kaelen Voss" => "ex-Navy gunnery specialist (+2 Gunnery & +15% Combat DPS)",
                            "Dax Mercer" => "deep-belt industrial prospector (+2 Mining & +18% Ore Yield)",
                            "Sera Vance" => "drone & shield warfare tactician (+2 Drones & +15% Shield/Tank)",
                            _ => "Border-Sec recon & bounty hunter (+2 Navigation & +20% Bounty Payout)"
                        };
                        int pct = (int)Math.Round(s.WingmanCutRate * 100.0);
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): I'm {s.WingmanName} — {roleDesc}. I match your hull, take a {pct}% run cut, and fly on your wing.", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("where are you from") || lower.Contains("homeworld") || lower.Contains("where were you born") || lower.Contains("your origin"))
                    {
                        string origin = s.WingmanName switch
                        {
                            "Kaelen Voss" => "Raised on the orbital shipyards of Iron Reach in Core-Sec before going freelance.",
                            "Dax Mercer" => "Born in the Solaris Belt mining habitats — cut my teeth cracking Veldspar before I could walk.",
                            "Sera Vance" => "Graduated from the Aegis Orbital Defense Academy in Helios Prime, then signed on as a private escort.",
                            _ => "Grew up running recon skiffs along the Outer Border-Sec fringes. Quiet sectors make me nervous."
                        };
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): {origin}", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("status") || lower.Contains("sitrep") || lower.Contains("how are you") || lower.Contains("you good"))
                    {
                        string mode = _wingmanPassiveMode ? "Hold Fire"
                            : _wingmanKeepDistanceMode ? "Keep Distance (36 km)"
                            : _wingmanFollowMode ? "Close Formation (10 km)"
                            : _wingmanScatterMode ? "Scatter / Flank"
                            : "Standard Escort & Mining";
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Systems green. Stance: {mode} | Loyalty Rank {s.WingmanLoyaltyRank}/10 | Runs completed: {s.WingmanRunsCompleted}.", 0xFF22C55E);
                        return;
                    }
                }

                // 1b. Secret Wingman Radio Commands (when Wingman is hired & undocked)
                if (s.WingmanHired && s.FlightMode != FlightMode.Docked)
                {
                    if (lower.Contains("come here") || lower.Contains("stay close") || lower.Contains("follow me") || lower.Contains("form up") || lower.Contains("on my wing") || lower.Contains("stick with me") || lower.Contains("regroup"))
                    {
                        _wingmanFollowMode = true;
                        _wingmanKeepDistanceMode = false;
                        _wingmanTargetRockId = null;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Copy — closing in and holding tight on your wing!", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("move away") || lower.Contains("back off") || lower.Contains("stay back") || lower.Contains("keep distance") || lower.Contains("give me space") || lower.Contains("too close") || lower.Contains("get back"))
                    {
                        _wingmanKeepDistanceMode = true;
                        _wingmanFollowMode = false;
                        _wingmanTargetRockId = null;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Roger — widening orbit to 36 km and giving you room.", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("other rock") || lower.Contains("different rock") || lower.Contains("different ore") || lower.Contains("move further") || lower.Contains("mine another"))
                    {
                        _wingmanFollowMode = false;
                        _wingmanKeepDistanceMode = false;
                        var nextRock = s.Entities
                            .Where(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0 && e.Id != _wingmanTargetRockId && e.Id != s.SelectedEntityId)
                            .OrderByDescending(e => Dist(e.X, e.Y, e.Z, s.ShipX, s.ShipY, s.ShipZ))
                            .FirstOrDefault();
                        if (nextRock != null)
                        {
                            _wingmanTargetRockId = nextRock.Id;
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Copy, moving further out to mine {nextRock.Name}.", 0xFF22C55E);
                        }
                        else AppendLog($"[LOCAL] {s.WingmanName} (Wingman): No other rocks left on this grid.", 0xFFFAAD3F);
                        return;
                    }
                    if (lower.Contains("mine") || lower.Contains("harvest"))
                    {
                        _wingmanFollowMode = false;
                        _wingmanKeepDistanceMode = false;
                        var rock = s.Entities
                            .Where(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0 && e.Id != s.SelectedEntityId)
                            .OrderBy(e => Dist(e.X, e.Y, e.Z, s.ShipX, s.ShipY, s.ShipZ))
                            .FirstOrDefault() ?? s.Entities.FirstOrDefault(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0);
                        if (rock != null)
                        {
                            _wingmanTargetRockId = rock.Id;
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Copy — spooling mining lasers on {rock.Name}!", 0xFF22C55E);
                        }
                        else AppendLog($"[LOCAL] {s.WingmanName} (Wingman): No asteroids on this grid to mine.", 0xFFFAAD3F);
                        return;
                    }
                    if (lower.Contains("hold fire") || lower.Contains("stand down") || lower.Contains("cease fire") || lower.Contains("passive"))
                    {
                        _wingmanPassiveMode = true;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Weapons safed — holding fire until you say the word.", 0xFFFAAD3F);
                        return;
                    }
                    if (lower.Contains("focus fire") || lower.Contains("focus") || lower.Contains("primary") || lower.Contains("on my target"))
                    {
                        _wingmanScatterMode = false;
                        _wingmanPassiveMode = false;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Roger — focusing fire on your primary target!", 0xFF22C55E);
                        return;
                    }
                    if ((lower.Contains("kill") && !lower.Contains("kill you")) || lower.Contains("attack") || lower.Contains("engage") || lower.Contains("open fire") || lower.Contains("weapons free") || lower.Contains("shoot"))
                    {
                        _wingmanPassiveMode = false;
                        _wingmanFollowMode = false;
                        int hostileCount = s.Entities.Count(e => e.Type == EntityType.PirateRat && !e.IsPolice && e.Hull > 0f);
                        if (hostileCount > 0)
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Weapons hot! Engaging {hostileCount} hostile(s) on grid!", 0xFF22C55E);
                        else
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Weapons free — grid is clear of hostiles right now.", 0xFFA1A1AA);
                        return;
                    }
                    if (lower.Contains("spread out") || lower.Contains("scatter") || lower.Contains("split up") || lower.Contains("flank") || lower.Contains("fan out"))
                    {
                        _wingmanScatterMode = true;
                        _wingmanFollowMode = false;
                        _wingmanKeepDistanceMode = false;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Copy — spreading out to flank and engage secondary targets!", 0xFF22C55E);
                        return;
                    }
                    if (lower.Contains("warp to the moon") || lower.Contains("scout moon"))
                    {
                        s.Entities.RemoveAll(e => e.IsWingman);
                        s.NpcWarpOutSfxCounter++;
                        _wingmanMoonScoutTimer = 6.0f;
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Warping out to recon the moon — I'll be right back!", 0xFF38BDF8);
                        return;
                    }
                    if (lower.Contains("look around") || lower.Contains("scout") || lower.Contains("recon") || lower.Contains("scan") || lower.Contains("sweep"))
                    {
                        int hostiles = s.Entities.Count(e => e.Type == EntityType.PirateRat && !e.IsPolice && e.Hull > 0f);
                        int rocks = s.Entities.Count(e => e.Type == EntityType.Asteroid && e.RemainingUnits > 0);
                        int wrecks = s.Entities.Count(e => e.Type == EntityType.Wreck);
                        int stashes = s.Entities.Count(e => e.Type == EntityType.Stash);
                        AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Grid scan complete — {hostiles} hostile(s), {rocks} asteroid(s), {wrecks} wreck(s), {stashes} encrypted stash(es).", 0xFF38BDF8);
                        return;
                    }
                    if (lower.Contains("loot") || lower.Contains("scoop") || lower.Contains("salvage"))
                    {
                        var wrecks = s.Entities.Where(e => e.Type == EntityType.Wreck).ToList();
                        if (wrecks.Count > 0)
                        {
                            long totCr = 0L;
                            foreach (var w in wrecks)
                            {
                                totCr += w.LootCredits;
                                foreach (var kv in w.LootItems) s.LootHold[kv.Key] = s.LootHold.GetValueOrDefault(kv.Key) + kv.Value;
                                foreach (var kv in w.LootOres) s.OreHold[kv.Key] = s.OreHold.GetValueOrDefault(kv.Key) + kv.Value;
                                s.Entities.Remove(w);
                            }
                            s.Credits += totCr;
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Scooped {wrecks.Count} wreck(s) (+{FormatCr(totCr)}) into your hold!", 0xFF22C55E);
                            _dirty = true;
                        }
                        else AppendLog($"[LOCAL] {s.WingmanName} (Wingman): No wrecks on grid to loot.", 0xFFA1A1AA);
                        return;
                    }
                    if (lower.Contains("decrypt") || lower.Contains("hack") || lower.Contains("crack") || lower.Contains("stash"))
                    {
                        var stashes = s.Entities.Where(e => e.Type == EntityType.Stash).ToList();
                        if (stashes.Count > 0)
                        {
                            long totCr = 0L;
                            foreach (var st in stashes)
                            {
                                totCr += Math.Max(50_000L, st.LootCredits);
                                foreach (var kv in st.LootItems) s.LootHold[kv.Key] = s.LootHold.GetValueOrDefault(kv.Key) + kv.Value;
                                s.Entities.Remove(st);
                            }
                            s.Credits += totCr;
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Decrypted {stashes.Count} stash(es) (+{FormatCr(totCr)})!", 0xFF22C55E);
                            _dirty = true;
                        }
                        else AppendLog($"[LOCAL] {s.WingmanName} (Wingman): No encrypted stashes on this grid.", 0xFFA1A1AA);
                        return;
                    }
                    if (lower.Contains("warp out") || lower.Contains("warp off") || lower.Contains("bug out") || lower.Contains("evac") || lower.Contains("retreat"))
                    {
                        var safeSite = s.WarpSites.FirstOrDefault(w => w.Type == WarpSiteType.Station) ?? s.WarpSites.FirstOrDefault();
                        if (safeSite != null)
                        {
                            AppendLog($"[LOCAL] {s.WingmanName} (Wingman): Copy — warping out to {safeSite.Name}!", 0xFF38BDF8);
                            WarpToSite(safeSite.Id);
                        }
                        return;
                    }
                }

                // 2. Check if player is cussing / pushing NPCs
                bool isProvoking = ProfanityAndTauntTokens.Any(tok => lower.Contains(tok));
                if (isProvoking)
                {
                    if (_npcProvocationLevel == 0)
                    {
                        _npcProvocationLevel = 1;
                        AppendLog("[LOCAL] Vex \"Reaper\" Kane: Shut the fuck up! Keep running your mouth and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444);
                    }
                    else
                    {
                        _npcProvocationLevel = 0;
                        if (s.FlightMode == FlightMode.Docked)
                        {
                            AppendLog("[LOCAL] Vex \"Reaper\" Kane: Talking shit from inside the station? Undock and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444);
                        }
                        else if (s.IsInCitadelTether)
                        {
                            AppendLog("[LOCAL] Vex \"Reaper\" Kane: Hiding on station tether, coward?! Step off that tether and I will fucking destroy your ship and sell the scraps!", 0xFFEF4444);
                            SpawnGankSquad(s, s.ShipX, s.ShipY, s.ShipZ, targetEntityId: null);
                            if (s.Entities.Any(e => e.Type == EntityType.Station))
                            {
                                StartStationUndockWar(s);
                            }
                            else
                            {
                                ShowToast("GANK SQUAD DROPPED — SAFE ON TETHER!");
                            }
                        }
                        else
                        {
                            AppendLog("[LOCAL] Vex \"Reaper\" Kane: That's it, motherfucker! Boys, bubble and warp-scram this bastard! I will fucking destroy your ship and sell the scraps!", 0xFFEF4444);
                            SpawnGankSquad(s, s.ShipX, s.ShipY, s.ShipZ, targetEntityId: null);
                            if (s.Entities.Any(e => e.Type == EntityType.Station))
                            {
                                StartStationUndockWar(s);
                            }
                            else
                            {
                                ShowToast("GANK SQUAD DROPPED ON YOU!");
                            }
                        }
                    }
                    return;
                }

                // 3. Check if player is replying to a miner under attack
                if (_minerUnderAttackRewardPending && (lower.Contains("omw") || lower.Contains("coming") || lower.Contains("on my way") || lower.Contains("got you") || lower.Contains("hold on")))
                {
                    var victim = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcMiner);
                    string mName = victim?.Name ?? "Miner";
                    AppendLog($"[LOCAL] {mName}: Hurry! They've got me bubbled and scrammed—watch out, they're heavily tanked!", 0xFFFAAD3F);
                    return;
                }

                // 4. General local space chatter response from nearby NPC miner
                var miner = s.Entities.FirstOrDefault(e => e.Type == EntityType.NpcMiner);
                if (miner != null)
                {
                    string[] replies =
                    {
                        "o7 fly safe out there. Keep an eye on the outer rim for red gankers.",
                        "Good ore out here today, just hoping Vex's gang doesn't drop on us.",
                        "Copy that. Watch your overview—if red gankers show up, don't mess with them unless you're in a Battleship or Dreadnought!"
                    };
                    AppendLog($"[LOCAL] {miner.Name}: {replies[_rng.Next(replies.Length)]}", 0xFFA1A1AA);
                }
                else
                {
                    AppendLog("[LOCAL] Local Relay: Signal received. Watch your six out in the belts, pilot.", 0xFFA1A1AA);
                }
            }, 1900);
        }
    }

    // ===================== DOCK TRADE, BARTER CHAT, SHIP LEASING & FOREMEN =====================

    private static readonly string[] DockTraderNames =
    {
        "Maren \"Scrap\" Vex", "Kaelen Vos", "Sera \"Lowball\" Rook", "Dax Orlov",
        "Juno Halcyon", "Tarkin Crowe", "Nyla Vance", "Bram Kestrel"
    };

    private static readonly string[] DockTraderRoles =
    {
        "Salvage Broker", "Arms & Fit Dealer", "Hull Liquidator", "Freeport Quartermaster", "Surplus Outfitter"
    };

    private static readonly string[] LesseeCorpNames =
    {
        "Aurelia Mining Co.", "Helios Freight Guild", "Rimward Prospectors",
        "Vanguard Escort Wing", "Solis Ore Syndicate", "Deep-Core Contractors"
    };

    private static readonly string[] ForemanFirstNames =
    {
        "Foreman Briggs", "Foreman Talia", "Foreman Kowalski", "Foreman Rourke",
        "Foreman Vega", "Foreman Lindqvist", "Foreman Okafor", "Foreman Reyes"
    };

    private static readonly string[] BarterChatTokens =
    {
        "barter", "haggle", "discount", "cheaper", "lower", "deal", "offer",
        "negotiate", "price", "knock off", "cut me", "trade", "best you can do", "too much", "expensive"
    };

    public void EnsureDockTradeOffers(bool forceRefresh = false, string? filterShipId = null)
    {
        lock (_lock)
        {
            EnsureDockTradeOffersInternal(State, forceRefresh, filterShipId);
        }
    }

    private void EnsureDockTradeOffersInternal(GameState s, bool forceRefresh, string? filterShipId = null)
    {
        string targetShipId = string.IsNullOrEmpty(filterShipId) ? s.ActiveShipId : filterShipId;
        if (!GameCatalog.ShipById.TryGetValue(targetShipId, out var shipDef))
        {
            targetShipId = s.ActiveShipId;
            shipDef = s.ActiveShip;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        bool expired = (now - s.DockTradeLastRefreshMs) > 15 * 60 * 1000L;
        if (!forceRefresh && s.DockTradeOffers.Count > 0 && s.DockTradeSystemId == s.CurrentSystemId && s.DockTradeShipId == targetShipId && !expired)
            return;

        s.DockTradeOffers.Clear();
        s.DockTradeSystemId = s.CurrentSystemId;
        s.DockTradeShipId = targetShipId;
        s.DockTradeLastRefreshMs = now;

        // Gather all distinct base modules on the target ship (fitted modules if current ship, else ship's default loadout)
        var baseModuleIds = new List<string>();
        if (targetShipId == s.ActiveShipId && s.Modules.Count > 0)
        {
            foreach (var fm in s.Modules)
            {
                string bId = GameCatalog.GetBaseModuleId(fm.ModuleId);
                if (!baseModuleIds.Contains(bId) && GameCatalog.ModuleById.ContainsKey(bId))
                    baseModuleIds.Add(bId);
            }
        }
        if (baseModuleIds.Count == 0)
        {
            foreach (var dm in shipDef.DefaultModules)
            {
                string bId = GameCatalog.GetBaseModuleId(dm);
                if (!baseModuleIds.Contains(bId) && GameCatalog.ModuleById.ContainsKey(bId))
                    baseModuleIds.Add(bId);
            }
        }
        // Always stock illicit EWAR, Shield Siphon, and high-tier weapon tech on the Black Market
        foreach (var bmStockId in new[] { "ecm_mk1", "shield_siphon_mk1", "painter_mk1", "disruptor_mk1", "eccm_mk1", "rail_mk2", "missile_mk2", "tachyon_mk3" })
        {
            if (!baseModuleIds.Contains(bmStockId) && GameCatalog.ModuleById.ContainsKey(bmStockId))
                baseModuleIds.Add(bmStockId);
        }

        int idx = 0;
        foreach (var baseId in baseModuleIds)
        {
            var baseMod = GameCatalog.ModuleById[baseId];
            string koId = GameCatalog.GetBlackMarketVariantId(baseId, BlackMarketTier.Knockoff);
            string bmId = GameCatalog.GetBlackMarketVariantId(baseId, BlackMarketTier.Blackmarket);
            var bmMod = GameCatalog.ModuleById[bmId];
            string origin = GameCatalog.GetBlackMarketOrigin(baseId);

            // 1. Cheap Knockoff: 45% - 60% off store price, weaker stats
            s.DockTradeOffers.Add(new NpcTradeOffer
            {
                Id = $"bm_ko_{idx++}_{_rng.Next(1000, 9999)}",
                TraderName = DockTraderNames[_rng.Next(DockTraderNames.Length)],
                TraderRole = "Scrap-Yard Fence",
                IsShip = false,
                ItemId = koId,
                BaseModuleId = baseId,
                ShipId = targetShipId,
                Tier = BlackMarketTier.Knockoff,
                OriginTag = "Cheap Knockoff (-20% output, +15% cap)",
                BasePrice = Math.Max(1_000L, baseMod.Price),
                DiscountPct = _rng.Next(45, 61),
                TradeInBonusPct = 0,
                BarterAttemptsLeft = 0,
                BarterLocked = true,
                Sold = false
            });

            // 2. Normal (Store-Grade Surplus): 15% - 30% off store price, identical stats
            s.DockTradeOffers.Add(new NpcTradeOffer
            {
                Id = $"bm_nm_{idx++}_{_rng.Next(1000, 9999)}",
                TraderName = DockTraderNames[_rng.Next(DockTraderNames.Length)],
                TraderRole = "Surplus Broker",
                IsShip = false,
                ItemId = baseId,
                BaseModuleId = baseId,
                ShipId = targetShipId,
                Tier = BlackMarketTier.Normal,
                OriginTag = "Store-Grade Surplus (100% standard stats)",
                BasePrice = Math.Max(1_000L, baseMod.Price),
                DiscountPct = _rng.Next(15, 31),
                TradeInBonusPct = 0,
                BarterAttemptsLeft = 0,
                BarterLocked = true,
                Sold = false
            });

            // 3. Blackmarket (Modded Store / NPC Industry Modified): 15% - 25% off blackmarket value, +30% output
            s.DockTradeOffers.Add(new NpcTradeOffer
            {
                Id = $"bm_md_{idx++}_{_rng.Next(1000, 9999)}",
                TraderName = DockTraderNames[_rng.Next(DockTraderNames.Length)],
                TraderRole = "Syndicate Arms Dealer",
                IsShip = false,
                ItemId = bmId,
                BaseModuleId = baseId,
                ShipId = targetShipId,
                Tier = BlackMarketTier.Blackmarket,
                OriginTag = $"{origin} (+30% output, -12% cycle)",
                BasePrice = Math.Max(1_500L, bmMod.Price),
                DiscountPct = _rng.Next(15, 26),
                TradeInBonusPct = 0,
                BarterAttemptsLeft = 0,
                BarterLocked = true,
                Sold = false
            });
        }

        s.SelectedTradeOfferId = s.DockTradeOffers.FirstOrDefault()?.Id;
        _dirty = true;
    }

    public void SelectTradeOffer(string offerId)
    {
        lock (_lock)
        {
            State.SelectedTradeOfferId = offerId;
        }
    }

    public long GetTradeInValue(bool isShip, string itemId, int bonusPct = 0)
    {
        long baseVal = isShip
            ? (GameCatalog.ShipById.TryGetValue(itemId, out var sh) ? sh.Price : 0L)
            : (GameCatalog.ModuleById.TryGetValue(itemId, out var mod) ? mod.Price : 0L);
        double pct = Math.Clamp(0.75 + bonusPct / 100.0, 0.75, 0.92);
        return (long)(baseVal * pct);
    }

    public void BarterWithTrader(string? offerId = null, string? customMessage = null)
    {
        lock (_lock)
        {
            var s = State;
            if (s.FlightMode != FlightMode.Docked)
            {
                ShowToast("Dock at a Starport to barter with NPC traders.");
                return;
            }
            EnsureDockTradeOffersInternal(s, false);
            var offer = ResolveTradeOffer(s, offerId);
            if (offer == null)
            {
                ShowToast("No active trader offers available. Refresh the Trade Floor.");
                return;
            }
            BarterWithTraderInternal(s, offer, customMessage);
        }
    }

    private NpcTradeOffer? ResolveTradeOffer(GameState s, string? offerId)
    {
        if (!string.IsNullOrEmpty(offerId))
        {
            var exact = s.DockTradeOffers.FirstOrDefault(o => o.Id == offerId && !o.Sold);
            if (exact != null) return exact;
        }
        if (!string.IsNullOrEmpty(s.SelectedTradeOfferId))
        {
            var sel = s.DockTradeOffers.FirstOrDefault(o => o.Id == s.SelectedTradeOfferId && !o.Sold);
            if (sel != null) return sel;
        }
        return s.DockTradeOffers.FirstOrDefault(o => !o.Sold);
    }

    private string GetOfferItemName(NpcTradeOffer offer)
    {
        if (offer.IsShip)
            return GameCatalog.ShipById.TryGetValue(offer.ItemId, out var sh) ? sh.Name : offer.ItemId;
        return GameCatalog.ModuleById.TryGetValue(offer.ItemId, out var mod) ? mod.Name : offer.ItemId;
    }

    private void BarterWithTraderInternal(GameState s, NpcTradeOffer offer, string? chatText)
    {
        s.SelectedTradeOfferId = offer.Id;
        string itemName = GetOfferItemName(offer);

        if (offer.Sold)
        {
            AppendLog($"[DOCK TRADE] {offer.TraderName}: Already sold that {itemName}, pilot.", 0xFFA1A1AA);
            return;
        }
        if (offer.BarterLocked || offer.BarterAttemptsLeft <= 0)
        {
            AppendLog($"[DOCK TRADE] {offer.TraderName}: Price on {itemName} is final at {FormatCr(offer.FinalPrice)} CR ({offer.DiscountPct}% off). Take it or leave it.", 0xFFFAAD3F);
            ShowToast($"{offer.TraderName}: Price locked at {offer.DiscountPct}% off.");
            return;
        }

        offer.BarterAttemptsLeft--;
        double standingBonus = Math.Clamp(s.AgentStanding * 0.03, 0.0, 0.18);
        bool polite = !string.IsNullOrEmpty(chatText) &&
                      (chatText.Contains("please") || chatText.Contains("deal") || chatText.Contains("fair") || chatText.Contains("cash"));
        double successChance = 0.72 + standingBonus + (polite ? 0.10 : 0.0);

        if (_rng.NextDouble() <= successChance)
        {
            int addDisc = _rng.Next(6, 13);
            int addTrade = _rng.Next(3, 6);
            offer.DiscountPct = Math.Min(35, offer.DiscountPct + addDisc);
            offer.TradeInBonusPct = Math.Min(15, offer.TradeInBonusPct + addTrade);
            if (offer.DiscountPct >= 35) offer.BarterLocked = true;

            string[] lines =
            {
                $"Alright, you drive a hard bargain. {offer.DiscountPct}% off on {itemName} — now {FormatCr(offer.FinalPrice)} CR.",
                $"Fine, pilot. I'll shave it down to {FormatCr(offer.FinalPrice)} CR ({offer.DiscountPct}% off) and bump your trade-in value +{offer.TradeInBonusPct}%.",
                $"Deal! For you, {itemName} drops to {FormatCr(offer.FinalPrice)} CR ({offer.DiscountPct}% off)."
            };
            AppendLog($"[DOCK TRADE] {offer.TraderName}: {lines[_rng.Next(lines.Length)]}", 0xFF22C55E);
            ShowToast($"Barter success! {offer.DiscountPct}% OFF {itemName}");
        }
        else
        {
            if (offer.BarterAttemptsLeft <= 0) offer.BarterLocked = true;
            AppendLog($"[DOCK TRADE] {offer.TraderName}: Too low! I've got dock fees to pay. {itemName} stays at {FormatCr(offer.FinalPrice)} CR ({offer.BarterAttemptsLeft} tries left).", 0xFFFAAD3F);
            ShowToast($"Barter rejected ({offer.BarterAttemptsLeft} tries left)");
        }
        _dirty = true;
    }

    private bool TryHandleDockedTradeChat(GameState s, string text, string lower)
    {
        EnsureDockTradeOffersInternal(s, false);

        if (lower.StartsWith("buy ") || lower.Contains("i'll take") || lower.Contains("ill take") || lower == "buy")
        {
            NpcTradeOffer? match = null;
            foreach (var o in s.DockTradeOffers.Where(x => !x.Sold))
            {
                string nm = GetOfferItemName(o).ToLowerInvariant();
                if (lower.Contains(nm) || lower.Contains(o.TraderName.Split(' ')[0].ToLowerInvariant()))
                {
                    match = o;
                    break;
                }
            }
            match ??= ResolveTradeOffer(s, null);
            if (match != null)
            {
                BuyOrTradeNpcOfferInternal(s, match.Id, null, null);
                return true;
            }
        }

        bool isBarter = BarterChatTokens.Any(tok => lower.Contains(tok));
        if (!isBarter) return false;

        NpcTradeOffer? target = null;
        foreach (var o in s.DockTradeOffers.Where(x => !x.Sold))
        {
            string nm = GetOfferItemName(o).ToLowerInvariant();
            string traderFirst = o.TraderName.Split(' ')[0].ToLowerInvariant();
            if (lower.Contains(nm) || lower.Contains(traderFirst))
            {
                target = o;
                break;
            }
        }
        target ??= ResolveTradeOffer(s, null);
        if (target == null)
        {
            AppendLog("[DOCK TRADE] Dock Broker: Floor is sold out right now. Hit REFRESH FLOOR in the Trade tab for new arrivals.", 0xFFA1A1AA);
            return true;
        }

        BarterWithTraderInternal(s, target, lower);
        return true;
    }

    public void BuyOrTradeNpcOffer(string offerId, string? tradeInShipId = null, string? tradeInModuleId = null)
    {
        lock (_lock)
        {
            BuyOrTradeNpcOfferInternal(State, offerId, tradeInShipId, tradeInModuleId);
        }
    }

    private void BuyOrTradeNpcOfferInternal(GameState s, string offerId, string? tradeInShipId, string? tradeInModuleId)
    {
        if (s.FlightMode != FlightMode.Docked)
        {
            ShowToast("You must be docked to trade with NPCs.");
            return;
        }

        var offer = s.DockTradeOffers.FirstOrDefault(o => o.Id == offerId);
        if (offer == null || offer.Sold)
        {
            ShowToast("This trade offer is no longer available.");
            return;
        }

        if (offer.IsShip && s.OwnedShipIds.Contains(offer.ItemId))
        {
            ShowToast("You already own this ship hull.");
            return;
        }

        long tradeInCredit = 0L;
        string tradeInDesc = "";

        if (!string.IsNullOrEmpty(tradeInShipId))
        {
            if (tradeInShipId == s.ActiveShipId)
            {
                ShowToast("Cannot trade in your active ship. Board another ship first.");
                return;
            }
            if (tradeInShipId == "corvette_drifter" && s.OwnedShipIds.Count <= 1)
            {
                ShowToast("Cannot trade in your last starter ship.");
                return;
            }
            if (s.LeasedShips.ContainsKey(tradeInShipId))
            {
                ShowToast("Cannot trade in a ship that is currently leased out.");
                return;
            }
            if (!s.OwnedShipIds.Contains(tradeInShipId) || !GameCatalog.ShipById.TryGetValue(tradeInShipId, out var tiShip))
            {
                ShowToast("Selected trade-in ship is not owned.");
                return;
            }
            tradeInCredit = GetTradeInValue(true, tradeInShipId, offer.TradeInBonusPct);
            tradeInDesc = tiShip.Name;
        }
        else if (!string.IsNullOrEmpty(tradeInModuleId))
        {
            if (!s.OwnedModuleIds.Contains(tradeInModuleId) || !GameCatalog.ModuleById.TryGetValue(tradeInModuleId, out var tiMod))
            {
                ShowToast("Selected trade-in module is not in your vault.");
                return;
            }
            tradeInCredit = GetTradeInValue(false, tradeInModuleId, offer.TradeInBonusPct);
            tradeInDesc = tiMod.Name;
        }

        long netCost = offer.FinalPrice - tradeInCredit;
        if (netCost > 0 && s.Credits < netCost)
        {
            ShowToast($"Need {FormatCr(netCost)} CR (have {FormatCr(s.Credits)} CR). Try bartering in chat!");
            AppendLog($"[DOCK TRADE] {offer.TraderName}: You're short {FormatCr(netCost - s.Credits)} CR. Try haggling or trading in gear!", 0xFFEF4444);
            return;
        }

        s.Credits -= netCost;

        if (!string.IsNullOrEmpty(tradeInShipId))
        {
            s.OwnedShipIds.Remove(tradeInShipId);
            s.InsuredShipIds.Remove(tradeInShipId);
            s.ShipFittings.Remove(tradeInShipId);
        }
        else if (!string.IsNullOrEmpty(tradeInModuleId))
        {
            s.OwnedModuleIds.Remove(tradeInModuleId);
        }

        string itemName = GetOfferItemName(offer);
        if (offer.IsShip && GameCatalog.ShipById.TryGetValue(offer.ItemId, out var newShip))
        {
            s.OwnedShipIds.Add(newShip.Id);
            if (!s.ShipFittings.ContainsKey(newShip.Id))
                s.ShipFittings[newShip.Id] = newShip.DefaultModules.ToList();
        }
        else if (!offer.IsShip)
        {
            s.OwnedModuleIds.Add(offer.ItemId);
        }

        if (offer.IsShip)
            offer.Sold = true;
        string tradeNote = string.IsNullOrEmpty(tradeInDesc)
            ? $"for {FormatCr(offer.FinalPrice)} CR"
            : $"trading {tradeInDesc} ({(netCost >= 0 ? $"paid {FormatCr(netCost)}" : $"received +{FormatCr(-netCost)}")} CR)";
        AppendLog($"[DOCK TRADE] Acquired {itemName} from {offer.TraderName} {tradeNote} ({offer.DiscountPct}% off).", 0xFF22C55E);
        ShowToast($"Traded for {itemName}!");
        _dirty = true;
    }

    public long GetShipLeasePayout(GameState s, string shipId, int durationMinutes)
    {
        if (!GameCatalog.ShipById.TryGetValue(shipId, out var sh)) return 0L;
        long effectiveHullVal = Math.Max(150_000L, sh.Price);
        // 60m base = 62.5% of hull value (Harvester Mk II 2.4M -> 10m: 500K, 30m: 1.0M, 60m: 1.5M)
        long base60m = Math.Max(30_000L, (long)(effectiveHullVal * 0.625 * s.IncomeMultiplier));
        if (durationMinutes <= 10) return base60m / 3L;
        if (durationMinutes <= 30) return (base60m * 2L) / 3L;
        return (long)(base60m * (durationMinutes / 60.0));
    }

    public long GetShipLeaseHourlyRate(GameState s, string shipId, int durationMinutes = 60)
    {
        int dur = Math.Clamp(durationMinutes, 10, 120);
        long payout = GetShipLeasePayout(s, shipId, dur);
        return Math.Max(1_000L, (long)(payout * (60.0 / dur)));
    }

    public void LeaseShip(string shipId, int durationMinutes)
    {
        lock (_lock)
        {
            var s = State;
            if (shipId == "corvette_drifter")
            {
                ShowToast("Drifter Mk I is a free station ship and cannot be leased.");
                return;
            }
            if (!s.OwnedShipIds.Contains(shipId) || !GameCatalog.ShipById.TryGetValue(shipId, out var sh))
            {
                ShowToast("Ship not owned.");
                return;
            }
            if (shipId == s.ActiveShipId)
            {
                ShowToast("Board another ship before leasing your active ship.");
                return;
            }
            if (s.LeasedShips.ContainsKey(shipId))
            {
                ShowToast($"{sh.Name} is already leased out.");
                return;
            }

            durationMinutes = Math.Clamp(durationMinutes, 10, 120);
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long payout = GetShipLeasePayout(s, shipId, durationMinutes);
            long rate = GetShipLeaseHourlyRate(s, shipId, durationMinutes);
            string lessee = LesseeCorpNames[_rng.Next(LesseeCorpNames.Length)];

            s.LeasedShips[shipId] = new ShipLeaseState
            {
                ShipId = shipId,
                LesseeName = lessee,
                StartedAtMs = now,
                EndsAtMs = now + durationMinutes * 60_000L,
                RatePerHourCr = rate,
                AccruedCr = 0L,
                LastTickMs = now
            };

            AppendLog($"[LEASE] Leased {sh.Name} to {lessee} for {durationMinutes}m (Est. {FormatCr(payout)} total).", 0xFF38BDF8);
            ShowToast($"Leased {sh.Name} for {durationMinutes}m ({FormatCr(payout)})");
            _dirty = true;
        }
    }

    public void RecallLeasedShip(string shipId)
    {
        lock (_lock)
        {
            var s = State;
            if (!s.LeasedShips.TryGetValue(shipId, out var lease)) return;
            long payout = lease.AccruedCr;
            if (payout > 0)
            {
                s.Credits += payout;
                s.Wealth.LifetimeIndustryCr += payout;
                s.Wealth.SessionEarnedCr += payout;
            }
            s.LeasedShips.Remove(shipId);
            string name = GameCatalog.ShipById.TryGetValue(shipId, out var sh) ? sh.Name : shipId;
            AppendLog($"[LEASE] Recalled {name} from {lease.LesseeName}. Collected {FormatCr(payout)} CR.", 0xFF22C55E);
            ShowToast($"Recalled {name} (+{FormatCr(payout)} CR)");
            _dirty = true;
        }
    }

    public void CollectAllLeasePayouts()
    {
        lock (_lock)
        {
            var s = State;
            long total = 0L;
            foreach (var lease in s.LeasedShips.Values)
            {
                total += lease.AccruedCr;
                lease.AccruedCr = 0L;
            }
            if (total <= 0)
            {
                ShowToast("No lease payouts ready to collect yet.");
                return;
            }
            s.Credits += total;
            s.Wealth.LifetimeIndustryCr += total;
            s.Wealth.SessionEarnedCr += total;
            AppendLog($"[LEASE] Collected {FormatCr(total)} CR in ship lease payouts.", 0xFF22C55E);
            ShowToast($"Collected +{FormatCr(total)} CR from leases!");
            _dirty = true;
        }
    }

    public void HireForemanCrew(string tierId, OreType? targetOre = null)
    {
        lock (_lock)
        {
            var s = State;
            if (!ForemanCatalog.ById.TryGetValue(tierId, out var tier)) return;
            long cost = (long)(tier.HireCostCr * s.ReplacementCostMultiplier);
            if (s.Credits < cost)
            {
                ShowToast($"Need {FormatCr(cost)} CR to hire {tier.Title}.");
                return;
            }

            s.Credits -= cost;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var crew = new HiredForemanCrew
            {
                Id = $"foreman_{now}_{_rng.Next(100, 999)}",
                TierId = tier.Id,
                ForemanName = ForemanFirstNames[_rng.Next(ForemanFirstNames.Length)],
                CrewTitle = tier.Title,
                SystemId = s.CurrentSystemId,
                TargetOre = targetOre ?? tier.DefaultOre,
                Active = true,
                UnitsPerMinute = tier.UnitsPerMinute,
                UpkeepPerMinuteCr = tier.UpkeepPerMinuteCr,
                TotalUnitsMined = 0,
                LastTickMs = now
            };
            s.HiredForemen.Add(crew);
            AppendLog($"[FOREMAN] Hired {crew.ForemanName} ({crew.CrewTitle}) for {FormatCr(cost)} CR! Mining {ResourceCatalog.Ore(crew.TargetOre).DisplayName} into your hangar.", 0xFF22C55E);
            ShowToast($"Hired {crew.ForemanName}!");
            _dirty = true;
        }
    }

    public void ToggleForemanCrew(string crewId)
    {
        lock (_lock)
        {
            var crew = State.HiredForemen.FirstOrDefault(c => c.Id == crewId);
            if (crew == null) return;
            crew.Active = !crew.Active;
            crew.LastTickMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            ShowToast(crew.Active ? $"{crew.ForemanName} resumed mining." : $"{crew.ForemanName} paused.");
            _dirty = true;
        }
    }

    public void SetForemanTargetOre(string crewId, OreType ore)
    {
        lock (_lock)
        {
            var crew = State.HiredForemen.FirstOrDefault(c => c.Id == crewId);
            if (crew == null) return;
            crew.TargetOre = ore;
            ShowToast($"{crew.ForemanName} now mining {ResourceCatalog.Ore(ore).DisplayName}.");
            _dirty = true;
        }
    }

    public void DismissForemanCrew(string crewId)
    {
        lock (_lock)
        {
            var crew = State.HiredForemen.FirstOrDefault(c => c.Id == crewId);
            if (crew == null) return;
            State.HiredForemen.Remove(crew);
            AppendLog($"[FOREMAN] Dismissed {crew.ForemanName} ({crew.CrewTitle}).", 0xFFFAAD3F);
            ShowToast($"Dismissed {crew.ForemanName}.");
            _dirty = true;
        }
    }

    private void TickShipLeasesAndForemen(GameState s, long now)
    {
        if (s.LeasedShips.Count > 0)
        {
            var completedIds = new List<string>();
            foreach (var kv in s.LeasedShips)
            {
                var lease = kv.Value;
                long effectiveNow = Math.Min(now, lease.EndsAtMs);
                long deltaMs = Math.Max(0L, effectiveNow - lease.LastTickMs);
                if (deltaMs >= 1000L)
                {
                    long earned = (long)(lease.RatePerHourCr * (deltaMs / 3_600_000.0));
                    if (earned > 0)
                    {
                        lease.AccruedCr += earned;
                        lease.LastTickMs = effectiveNow;
                        _dirty = true;
                    }
                }
                if (now >= lease.EndsAtMs)
                    completedIds.Add(kv.Key);
            }

            foreach (var shipId in completedIds)
            {
                var lease = s.LeasedShips[shipId];
                if (lease.AccruedCr > 0)
                {
                    s.Credits += lease.AccruedCr;
                    s.Wealth.LifetimeIndustryCr += lease.AccruedCr;
                    s.Wealth.SessionEarnedCr += lease.AccruedCr;
                }
                string name = GameCatalog.ShipById.TryGetValue(shipId, out var sh) ? sh.Name : shipId;
                AppendLog($"[LEASE] Lease completed for {name} ({lease.LesseeName}). Auto-credited {FormatCr(lease.AccruedCr)} CR.", 0xFF22C55E);
                s.LeasedShips.Remove(shipId);
                _dirty = true;
            }
        }

        foreach (var crew in s.HiredForemen)
        {
            if (!crew.Active)
            {
                crew.LastTickMs = now;
                continue;
            }
            long deltaMs = Math.Max(0L, now - crew.LastTickMs);
            if (deltaMs < 1000L) continue;

            double elapsedMin = Math.Min(deltaMs / 60_000.0, 480.0);
            long upkeepDue = (long)(crew.UpkeepPerMinuteCr * elapsedMin);
            if (upkeepDue > 0 && s.Credits < upkeepDue)
            {
                crew.Active = false;
                crew.LastTickMs = now;
                AppendLog($"[FOREMAN] {crew.ForemanName} paused: insufficient credits for crew upkeep ({FormatCr(crew.UpkeepPerMinuteCr)} CR/min).", 0xFFEF4444);
                _dirty = true;
                continue;
            }

            if (upkeepDue > 0) s.Credits -= upkeepDue;
            double minedExact = crew.UnitsPerMinute * elapsedMin * s.IncomeMultiplier + crew.PartialUnitCarry;
            int wholeUnits = (int)Math.Floor(minedExact);
            crew.PartialUnitCarry = minedExact - wholeUnits;
            crew.LastTickMs = now;

            if (wholeUnits > 0)
            {
                s.HangarOres[crew.TargetOre] = s.HangarOres.GetValueOrDefault(crew.TargetOre) + wholeUnits;
                crew.TotalUnitsMined += wholeUnits;
                _dirty = true;
            }
        }
    }
}
