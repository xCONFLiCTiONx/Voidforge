using System;
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Voidforge.Engine;

public sealed record SyncHealthResult(bool Ok, string Message, long LatencyMs = 0L);

public sealed record RemoteSaveEnvelope(
    bool Exists,
    string ProfileId,
    int Revision = 0,
    long SavedAtMs = 0L,
    string DeviceId = "",
    long ProgressScore = 0L,
    JsonObject? StateJson = null,
    string? Error = null);

public sealed record UploadResult(
    bool Ok,
    int Revision = 0,
    string? ConflictReason = null,
    RemoteSaveEnvelope? ServerEnvelope = null,
    string? Error = null);

public static class CloudSyncClient
{
    private static readonly Regex Ipv4Regex = new(@"^\d{1,3}(\.\d{1,3}){3}(:\d+)?(/.*)?$", RegexOptions.Compiled);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

    public static string NormalizeServerUrl(string raw)
    {
        var trimmed = (raw ?? "").Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(trimmed)) return "";
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }
        var lower = trimmed.ToLowerInvariant();
        bool isLocal = Ipv4Regex.IsMatch(trimmed) ||
                       lower == "localhost" ||
                       lower.StartsWith("localhost:") ||
                       lower.StartsWith("[");
        return (isLocal ? "http://" : "https://") + trimmed;
    }

    public static string SanitizeProfileId(string raw)
    {
        var cleaned = Regex.Replace((raw ?? "").Trim(), @"[^a-zA-Z0-9_-]", "_");
        if (string.IsNullOrWhiteSpace(cleaned)) cleaned = "default";
        return cleaned.Length > 48 ? cleaned[..48] : cleaned;
    }

    public static async Task<SyncHealthResult> TestHealthAsync(string rawUrl, string syncKey)
    {
        var baseUrl = NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(baseUrl))
            return new SyncHealthResult(false, "Enter a server hostname or IP");

        var sw = Stopwatch.StartNew();
        try
        {
            using var req = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/health", syncKey);
            using var resp = await Http.SendAsync(req).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            sw.Stop();
            if ((int)resp.StatusCode is >= 200 and <= 299)
            {
                var node = JsonNode.Parse(body) as JsonObject;
                if (node?["ok"]?.GetValue<bool>() == true)
                    return new SyncHealthResult(true, $"Connected ({sw.ElapsedMilliseconds}ms)", sw.ElapsedMilliseconds);
                return new SyncHealthResult(false, "Unexpected response", sw.ElapsedMilliseconds);
            }
            return new SyncHealthResult(false, $"HTTP {(int)resp.StatusCode}", sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            return new SyncHealthResult(false, ex.Message);
        }
    }

    public static async Task<RemoteSaveEnvelope?> FetchRemoteAsync(string rawUrl, string profileId, string syncKey)
    {
        var baseUrl = NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(baseUrl)) return null;
        var cleanProfile = SanitizeProfileId(profileId);
        var encoded = Uri.EscapeDataString(cleanProfile);

        try
        {
            using var req = CreateRequest(HttpMethod.Get, $"{baseUrl}/api/save?profile={encoded}", syncKey);
            using var resp = await Http.SendAsync(req).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            if ((int)resp.StatusCode is < 200 or > 299)
            {
                return new RemoteSaveEnvelope(false, cleanProfile, Error: $"HTTP {(int)resp.StatusCode}");
            }
            var node = JsonNode.Parse(body) as JsonObject;
            return node != null
                ? ParseEnvelope(node, cleanProfile)
                : new RemoteSaveEnvelope(false, cleanProfile, Error: "Invalid JSON");
        }
        catch (Exception ex)
        {
            return new RemoteSaveEnvelope(false, cleanProfile, Error: ex.Message);
        }
    }

    public static async Task<UploadResult> UploadSaveAsync(
        string rawUrl,
        string profileId,
        string syncKey,
        string deviceId,
        int baseRevision,
        long savedAtMs,
        JsonObject stateJson,
        bool force = false)
    {
        var baseUrl = NormalizeServerUrl(rawUrl);
        if (string.IsNullOrEmpty(baseUrl))
            return new UploadResult(false, Error: "No sync server URL");

        var cleanProfile = SanitizeProfileId(profileId);
        var encoded = Uri.EscapeDataString(cleanProfile);

        try
        {
            var payload = new JsonObject
            {
                ["savedAtMs"] = savedAtMs,
                ["deviceId"] = deviceId,
                ["baseRevision"] = baseRevision,
                ["force"] = force,
                ["state"] = stateJson
            };

            using var req = CreateRequest(HttpMethod.Put, $"{baseUrl}/api/save?profile={encoded}", syncKey);
            req.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            var json = JsonNode.Parse(body) as JsonObject;

            if ((int)resp.StatusCode is >= 200 and <= 299 && json?["ok"]?.GetValue<bool>() == true)
            {
                int rev = json["revision"] != null ? Convert.ToInt32(json["revision"]!.GetValue<double>()) : baseRevision + 1;
                return new UploadResult(true, Revision: rev);
            }

            if ((int)resp.StatusCode == 409 && json != null)
            {
                var reason = json["reason"]?.GetValue<string>() ?? "conflict";
                RemoteSaveEnvelope? serverEnv = null;
                if (json["server"] is JsonObject srvObj)
                {
                    srvObj["exists"] = true;
                    serverEnv = ParseEnvelope(srvObj, cleanProfile);
                }
                return new UploadResult(false, ConflictReason: reason, ServerEnvelope: serverEnv, Error: reason);
            }

            var err = json?["error"]?.GetValue<string>() ?? $"HTTP {(int)resp.StatusCode}";
            return new UploadResult(false, Error: err);
        }
        catch (Exception ex)
        {
            return new UploadResult(false, Error: ex.Message);
        }
    }

    private static RemoteSaveEnvelope ParseEnvelope(JsonObject json, string fallbackProfile)
    {
        bool exists = json["exists"] != null
            ? json["exists"]!.GetValue<bool>()
            : json["state"] != null;
        var profile = json["profileId"]?.GetValue<string>() ?? fallbackProfile;
        int rev = json["revision"] != null ? Convert.ToInt32(json["revision"]!.GetValue<double>()) : 0;
        long savedAt = json["savedAtMs"] != null ? json["savedAtMs"]!.GetValue<long>() : 0L;
        var dev = json["deviceId"]?.GetValue<string>() ?? "";
        long score = json["progressScore"] != null ? json["progressScore"]!.GetValue<long>() : 0L;
        var err = json["error"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(err)) err = null;

        return new RemoteSaveEnvelope(
            Exists: exists,
            ProfileId: profile,
            Revision: rev,
            SavedAtMs: savedAt,
            DeviceId: dev,
            ProgressScore: score,
            StateJson: json["state"] as JsonObject,
            Error: err);
    }

    private static HttpRequestMessage CreateRequest(HttpMethod method, string url, string syncKey)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (!string.IsNullOrWhiteSpace(syncKey))
            req.Headers.TryAddWithoutValidation("X-Sync-Key", syncKey.Trim());
        return req;
    }
}
