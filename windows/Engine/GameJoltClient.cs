using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Voidforge.Model;

namespace Voidforge.Engine;

/// <summary>
/// Game Jolt Game API v1.2 client for Voidforge (Game ID: 1136707).
/// Handles user authentication, session heartbeat, and trophy synchronization.
/// Private key is loaded from gitignored local settings, environment variable, or local key file.
/// </summary>
public sealed class GameJoltClient
{
    private const string BaseUrl = "https://api.gamejolt.com/api/game/v1_2/";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };

    private string _gameId = TrophyCatalog.GameJoltGameId;
    private string _privateKey = "";
    private string _username = "";
    private string _userToken = "";

    private readonly Dictionary<string, int> _remoteTrophyIdsByTitle = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _remoteAchievedIds = new();
    private readonly Dictionary<string, int> _remoteTableIdsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _lastSubmittedScores = new(StringComparer.OrdinalIgnoreCase);
    private int? _primaryTableId;

    public bool IsAuthenticated { get; private set; }
    public bool SessionOpen { get; private set; }
    public string StatusText { get; private set; } = "Not signed in";
    public string SignedInUsername => IsAuthenticated ? _username : "";
    public int RemoteTrophyCount => _remoteTrophyIdsByTitle.Count;
    public int RemoteTableCount => _remoteTableIdsByName.Count;

    public static string ResolvePrivateKey(GameSettings settings)
    {
        if (!string.IsNullOrWhiteSpace(settings.GameJoltPrivateKey))
            return settings.GameJoltPrivateKey.Trim();

        var env = Environment.GetEnvironmentVariable("VOIDFORGE_GAMEJOLT_KEY");
        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();

        try
        {
            var appDataKey = Path.Combine(SaveManager.AppDataDir, "gamejolt.key");
            if (File.Exists(appDataKey))
            {
                var txt = File.ReadAllText(appDataKey).Trim();
                if (!string.IsNullOrWhiteSpace(txt)) return txt;
            }
            var localKey = Path.Combine(AppContext.BaseDirectory, "gamejolt.key");
            if (File.Exists(localKey))
            {
                var txt = File.ReadAllText(localKey).Trim();
                if (!string.IsNullOrWhiteSpace(txt)) return txt;
            }
        }
        catch { }

        return "";
    }

    public async Task<(bool Ok, string Message)> SignInAsync(
        string username,
        string userToken,
        string privateKey,
        IEnumerable<string> locallyUnlockedIds)
    {
        _username = (username ?? "").Trim();
        _userToken = (userToken ?? "").Trim();
        _privateKey = (privateKey ?? "").Trim();
        IsAuthenticated = false;
        SessionOpen = false;

        if (string.IsNullOrWhiteSpace(_privateKey))
        {
            StatusText = "Private key not configured";
            return (false, StatusText);
        }
        if (string.IsNullOrWhiteSpace(_username) || string.IsNullOrWhiteSpace(_userToken))
        {
            StatusText = "Enter Game Jolt username and token";
            return (false, StatusText);
        }

        StatusText = "Authenticating...";
        var (authOk, authMsg, _) = await GetJsonAsync(
            $"users/auth/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}");

        if (!authOk)
        {
            StatusText = $"Auth failed: {authMsg}";
            return (false, StatusText);
        }

        IsAuthenticated = true;
        StatusText = $"Signed in as {_username}";

        // Open Game Jolt session
        var (sessOk, _, _) = await GetJsonAsync(
            $"sessions/open/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}");
        SessionOpen = sessOk;

        // Fetch trophies & scoreboard tables from Game Jolt dashboard
        await FetchRemoteTrophiesAsync();
        await FetchScoreboardTablesAsync();

        // Sync any already-unlocked local trophies
        int synced = 0;
        foreach (var localId in locallyUnlockedIds)
        {
            if (await SyncTrophyAsync(localId))
                synced++;
        }

        StatusText = synced > 0
            ? $"Connected as {_username} ({synced} synced)"
            : $"Connected as {_username}";

        return (true, StatusText);
    }

    public async Task FetchRemoteTrophiesAsync()
    {
        if (!IsAuthenticated) return;
        var (ok, _, root) = await GetJsonAsync(
            $"trophies/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}");
        if (!ok || root == null) return;

        _remoteTrophyIdsByTitle.Clear();
        _remoteAchievedIds.Clear();

        if (root.Value.TryGetProperty("response", out var resp) &&
            resp.TryGetProperty("trophies", out var trophies) &&
            trophies.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in trophies.EnumerateArray())
            {
                int id = 0;
                if (item.TryGetProperty("id", out var idProp))
                {
                    if (idProp.ValueKind == JsonValueKind.Number) idProp.TryGetInt32(out id);
                    else if (idProp.ValueKind == JsonValueKind.String) int.TryParse(idProp.GetString(), out id);
                }
                string title = item.TryGetProperty("title", out var tProp) ? (tProp.GetString() ?? "").Trim() : "";
                if (id > 0 && !string.IsNullOrEmpty(title))
                {
                    _remoteTrophyIdsByTitle[title] = id;
                    if (item.TryGetProperty("achieved", out var achProp))
                    {
                        bool achieved = achProp.ValueKind == JsonValueKind.String
                            ? !string.Equals(achProp.GetString(), "false", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(achProp.GetString())
                            : achProp.ValueKind == JsonValueKind.True;
                        if (achieved) _remoteAchievedIds.Add(id);
                    }
                }
            }
        }
    }

    public async Task<bool> SyncTrophyAsync(string localTrophyId)
    {
        if (!IsAuthenticated || !TrophyCatalog.ById.TryGetValue(localTrophyId, out var def))
            return false;

        int? gjId = def.GameJoltTrophyId;
        if (gjId == null && _remoteTrophyIdsByTitle.TryGetValue(def.Title, out int mapped))
            gjId = mapped;

        if (gjId == null || gjId <= 0)
            return false;

        if (_remoteAchievedIds.Contains(gjId.Value))
            return false;

        var (ok, _, _) = await GetJsonAsync(
            $"trophies/add-achieved/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}&trophy_id={gjId.Value}");
        if (ok)
        {
            _remoteAchievedIds.Add(gjId.Value);
            return true;
        }
        return false;
    }

    public async Task FetchScoreboardTablesAsync()
    {
        if (string.IsNullOrWhiteSpace(_privateKey)) return;
        var (ok, _, root) = await GetJsonAsync($"scores/tables/?game_id={Uri.EscapeDataString(_gameId)}");
        if (!ok || root == null) return;

        _remoteTableIdsByName.Clear();
        _primaryTableId = null;

        if (root.Value.TryGetProperty("response", out var resp) &&
            resp.TryGetProperty("tables", out var tables) &&
            tables.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in tables.EnumerateArray())
            {
                int id = ParseIntProp(item, "id");
                string name = item.TryGetProperty("name", out var nProp) ? (nProp.GetString() ?? "").Trim() : "";
                bool isPrimary = false;
                if (item.TryGetProperty("primary", out var pProp))
                {
                    isPrimary = pProp.ValueKind == JsonValueKind.True ||
                                (pProp.ValueKind == JsonValueKind.String && (pProp.GetString() == "1" || string.Equals(pProp.GetString(), "true", StringComparison.OrdinalIgnoreCase))) ||
                                (pProp.ValueKind == JsonValueKind.Number && pProp.TryGetInt32(out int pi) && pi == 1);
                }
                if (id > 0)
                {
                    if (!string.IsNullOrEmpty(name))
                        _remoteTableIdsByName[name] = id;
                    if (isPrimary || _primaryTableId == null)
                        _primaryTableId = id;
                }
            }
        }
    }

    private int? ResolveTableId(ScoreboardDef def)
    {
        if (def.GameJoltTableId is > 0) return def.GameJoltTableId;
        if (_remoteTableIdsByName.TryGetValue(def.Name, out int mapped) && mapped > 0) return mapped;
        if (def.IsPrimary && _primaryTableId is > 0) return _primaryTableId;
        return null;
    }

    public async Task<bool> SubmitScoreAsync(ScoreboardDef def, long sortValue, string displayScore, bool force = false)
    {
        if (!IsAuthenticated || sortValue <= 0) return false;
        if (_remoteTableIdsByName.Count == 0 && _primaryTableId == null)
            await FetchScoreboardTablesAsync();

        int? tableId = ResolveTableId(def);
        if (tableId == null || tableId <= 0) return false;

        if (!force && _lastSubmittedScores.TryGetValue(def.Id, out long prev) && prev == sortValue)
            return false;

        var (ok, _, _) = await GetJsonAsync(
            $"scores/add/?game_id={Uri.EscapeDataString(_gameId)}" +
            $"&username={Uri.EscapeDataString(_username)}" +
            $"&user_token={Uri.EscapeDataString(_userToken)}" +
            $"&score={Uri.EscapeDataString(displayScore)}" +
            $"&sort={sortValue}" +
            $"&table_id={tableId.Value}");

        if (ok)
        {
            _lastSubmittedScores[def.Id] = sortValue;
            return true;
        }
        return false;
    }

    public async Task<int> SyncAllScoresAsync(IReadOnlyList<(ScoreboardDef Def, long Sort, string Display)> scores, bool force = false)
    {
        if (!IsAuthenticated) return 0;
        if (_remoteTableIdsByName.Count == 0 && _primaryTableId == null)
            await FetchScoreboardTablesAsync();

        int submitted = 0;
        foreach (var (def, sort, display) in scores)
        {
            if (await SubmitScoreAsync(def, sort, display, force))
                submitted++;
        }
        return submitted;
    }

    public async Task<(bool Ok, string Message, List<ScoreboardEntry> Entries)> FetchScoresAsync(string boardId, int limit = 25)
    {
        var list = new List<ScoreboardEntry>();
        if (string.IsNullOrWhiteSpace(_privateKey))
            return (false, "Private key not configured", list);

        if (!ScoreboardCatalog.ById.TryGetValue(boardId, out var def))
            return (false, "Unknown scoreboard", list);

        if (_remoteTableIdsByName.Count == 0 && _primaryTableId == null)
            await FetchScoreboardTablesAsync();

        int? tableId = ResolveTableId(def);
        if (tableId == null || tableId <= 0)
            return (false, $"Scoreboard '{def.Name}' not created on Game Jolt yet", list);

        var (ok, msg, root) = await GetJsonAsync(
            $"scores/?game_id={Uri.EscapeDataString(_gameId)}&table_id={tableId.Value}&limit={Math.Clamp(limit, 1, 100)}");
        if (!ok || root == null)
            return (false, msg, list);

        if (root.Value.TryGetProperty("response", out var resp) &&
            resp.TryGetProperty("scores", out var scores) &&
            scores.ValueKind == JsonValueKind.Array)
        {
            int rank = 1;
            foreach (var item in scores.EnumerateArray())
            {
                string user = item.TryGetProperty("user", out var uProp) ? (uProp.GetString() ?? "").Trim() : "";
                string guest = item.TryGetProperty("guest", out var gProp) ? (gProp.GetString() ?? "").Trim() : "";
                string player = !string.IsNullOrEmpty(user) ? user : (!string.IsNullOrEmpty(guest) ? guest : "Pilot");
                string scoreText = item.TryGetProperty("score", out var sProp) ? (sProp.GetString() ?? "") : "";
                long sortVal = ParseLongProp(item, "sort");
                string stored = item.TryGetProperty("stored", out var stProp) ? (stProp.GetString() ?? "") : "";
                list.Add(new ScoreboardEntry(rank++, player, scoreText, sortVal, stored));
            }
        }
        return (true, list.Count > 0 ? $"Loaded {list.Count} scores" : "No scores recorded yet", list);
    }

    private static int ParseIntProp(JsonElement item, string propName)
    {
        if (!item.TryGetProperty(propName, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out int v)) return v;
        if (p.ValueKind == JsonValueKind.String && int.TryParse(p.GetString(), out int sv)) return sv;
        return 0;
    }

    private static long ParseLongProp(JsonElement item, string propName)
    {
        if (!item.TryGetProperty(propName, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out long v)) return v;
        if (p.ValueKind == JsonValueKind.String && long.TryParse(p.GetString(), out long sv)) return sv;
        return 0;
    }

    public async Task PingSessionAsync()
    {
        if (!IsAuthenticated || !SessionOpen) return;
        await GetJsonAsync(
            $"sessions/ping/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}&status=active");
    }

    public async Task SignOutAsync()
    {
        if (IsAuthenticated && SessionOpen)
        {
            try
            {
                await GetJsonAsync(
                    $"sessions/close/?game_id={Uri.EscapeDataString(_gameId)}&username={Uri.EscapeDataString(_username)}&user_token={Uri.EscapeDataString(_userToken)}");
            }
            catch { }
        }
        IsAuthenticated = false;
        SessionOpen = false;
        _remoteTrophyIdsByTitle.Clear();
        _remoteAchievedIds.Clear();
        _remoteTableIdsByName.Clear();
        _lastSubmittedScores.Clear();
        _primaryTableId = null;
        StatusText = "Not signed in";
    }

    private async Task<(bool Ok, string Message, JsonElement? Root)> GetJsonAsync(string endpointAndQuery)
    {
        try
        {
            string unsignedUrl = BaseUrl + endpointAndQuery;
            string signature = ComputeMd5Hex(unsignedUrl + _privateKey);
            string signedUrl = unsignedUrl + "&signature=" + signature;

            using var resp = await Http.GetAsync(signedUrl);
            string body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                return (false, $"HTTP {(int)resp.StatusCode}", null);

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement.Clone();
            if (root.TryGetProperty("response", out var r) && r.TryGetProperty("success", out var succ))
            {
                bool ok = succ.ValueKind == JsonValueKind.True ||
                          (succ.ValueKind == JsonValueKind.String && string.Equals(succ.GetString(), "true", StringComparison.OrdinalIgnoreCase));
                string msg = r.TryGetProperty("message", out var m) ? (m.GetString() ?? "") : "";
                return (ok, ok ? "OK" : (string.IsNullOrWhiteSpace(msg) ? "Request failed" : msg), root);
            }
            return (false, "Invalid Game Jolt response", root);
        }
        catch (Exception ex)
        {
            return (false, ex.Message, null);
        }
    }

    private static string ComputeMd5Hex(string input)
    {
        byte[] hash = MD5.HashData(Encoding.UTF8.GetBytes(input));
        var sb = new StringBuilder(hash.Length * 2);
        foreach (byte b in hash) sb.Append(b.ToString("x2"));
        return sb.ToString();
    }
}
