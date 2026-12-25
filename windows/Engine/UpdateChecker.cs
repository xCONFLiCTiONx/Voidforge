using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace Voidforge.Engine;

public sealed class UpdateInfo
{
    public string CurrentVersion { get; init; } = "1.0.0";
    public string LatestVersion { get; init; } = "";
    public bool UpdateAvailable { get; init; }
    public string DownloadUrl { get; init; } = "";
    public string ReleasePageUrl { get; init; } = "";
    public string ReleaseNotes { get; init; } = "";
    public string StatusText { get; init; } = "Not checked yet";
    public bool IsChecking { get; init; }
    public bool IsDownloading { get; init; }
}

public sealed class UpdateChecker
{
    public const string RepoOwner = "xCONFLiCTiONx";
    public const string RepoName = "Voidforge";
    public static readonly string LatestReleaseApiUrl =
        $"https://api.github.com/repos/{RepoOwner}/{RepoName}/releases/latest";

    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(12)
    };

    static UpdateChecker()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("Voidforge-Updater/1.0");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    private readonly object _lock = new();
    private UpdateInfo _status;

    public UpdateChecker()
    {
        _status = new UpdateInfo
        {
            CurrentVersion = GetCurrentVersion(),
            StatusText = $"v{GetCurrentVersion()} (Click Check for Updates)"
        };
    }

    public UpdateInfo Status
    {
        get { lock (_lock) return _status; }
    }

    public static string GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        if (v == null) return "1.0.0";
        return $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
    }

    public static bool IsNewerVersion(string remoteTag, string currentVersion)
    {
        var remote = ParseVersionParts(remoteTag);
        var current = ParseVersionParts(currentVersion);
        int len = Math.Max(remote.Length, current.Length);
        for (int i = 0; i < len; i++)
        {
            int r = i < remote.Length ? remote[i] : 0;
            int c = i < current.Length ? current[i] : 0;
            if (r > c) return true;
            if (r < c) return false;
        }
        return false;
    }

    private static int[] ParseVersionParts(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new[] { 0 };
        string cleaned = raw.Trim();
        if (cleaned.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[1..];
        int dash = cleaned.IndexOf('-');
        if (dash >= 0) cleaned = cleaned[..dash];
        var parts = cleaned.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var nums = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            int.TryParse(parts[i], out nums[i]);
        return nums.Length > 0 ? nums : new[] { 0 };
    }

    public async Task CheckForUpdateAsync(bool silent = false)
    {
        string current = GetCurrentVersion();
        lock (_lock)
        {
            if (_status.IsChecking || _status.IsDownloading) return;
            _status = new UpdateInfo
            {
                CurrentVersion = current,
                StatusText = "Checking GitHub Releases...",
                IsChecking = true
            };
        }

        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                string msg = silent
                    ? $"v{current}"
                    : $"Update check failed (HTTP {(int)resp.StatusCode})";
                lock (_lock)
                {
                    _status = new UpdateInfo { CurrentVersion = current, StatusText = msg };
                }
                return;
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tagName = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? "") : "";
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? "") : "";
            string body = root.TryGetProperty("body", out var bodyEl) ? (bodyEl.GetString() ?? "") : "";

            string exeUrl = "";
            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    string dl = asset.TryGetProperty("browser_download_url", out var dEl) ? (dEl.GetString() ?? "") : "";
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(dl))
                    {
                        exeUrl = dl;
                        if (name.Contains("Setup", StringComparison.OrdinalIgnoreCase))
                            break;
                    }
                }
            }

            bool newer = IsNewerVersion(tagName, current);
            string normalizedTag = tagName.TrimStart('v', 'V');
            lock (_lock)
            {
                _status = new UpdateInfo
                {
                    CurrentVersion = current,
                    LatestVersion = normalizedTag,
                    UpdateAvailable = newer,
                    DownloadUrl = exeUrl,
                    ReleasePageUrl = htmlUrl,
                    ReleaseNotes = body,
                    StatusText = newer
                        ? $"Update available: v{normalizedTag} (current: v{current})"
                        : $"Up to date (v{current})"
                };
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                _status = new UpdateInfo
                {
                    CurrentVersion = current,
                    StatusText = silent ? $"v{current}" : $"Update check error: {ex.Message}"
                };
            }
        }
    }

    public async Task DownloadAndInstallAsync(Action saveAndSyncBeforeExit, Action requestExit)
    {
        UpdateInfo snap;
        lock (_lock)
        {
            if (_status.IsDownloading || !_status.UpdateAvailable) return;
            snap = _status;
            _status = new UpdateInfo
            {
                CurrentVersion = snap.CurrentVersion,
                LatestVersion = snap.LatestVersion,
                UpdateAvailable = true,
                DownloadUrl = snap.DownloadUrl,
                ReleasePageUrl = snap.ReleasePageUrl,
                ReleaseNotes = snap.ReleaseNotes,
                StatusText = "Downloading update installer...",
                IsDownloading = true
            };
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(snap.DownloadUrl))
            {
                string safeVer = string.IsNullOrWhiteSpace(snap.LatestVersion) ? "latest" : snap.LatestVersion;
                string tempPath = Path.Combine(Path.GetTempPath(), $"Voidforge-Setup-{safeVer}.exe");

                using var dlClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                dlClient.DefaultRequestHeaders.UserAgent.ParseAdd("Voidforge-Updater/1.0");
                using var resp = await dlClient.GetAsync(snap.DownloadUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                resp.EnsureSuccessStatusCode();
                await using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                await using (var dst = File.Create(tempPath))
                {
                    await src.CopyToAsync(dst).ConfigureAwait(false);
                }

                // CRITICAL: Save and sync player progress BEFORE launching installer and closing!
                lock (_lock)
                {
                    _status = new UpdateInfo
                    {
                        CurrentVersion = snap.CurrentVersion,
                        LatestVersion = snap.LatestVersion,
                        UpdateAvailable = true,
                        DownloadUrl = snap.DownloadUrl,
                        ReleasePageUrl = snap.ReleasePageUrl,
                        StatusText = "Saving progress & launching installer...",
                        IsDownloading = true
                    };
                }

                saveAndSyncBeforeExit();

                Process.Start(new ProcessStartInfo(tempPath) { UseShellExecute = true });
                requestExit();
            }
            else if (!string.IsNullOrWhiteSpace(snap.ReleasePageUrl))
            {
                saveAndSyncBeforeExit();
                Process.Start(new ProcessStartInfo(snap.ReleasePageUrl) { UseShellExecute = true });
                requestExit();
            }
        }
        catch (Exception ex)
        {
            lock (_lock)
            {
                _status = new UpdateInfo
                {
                    CurrentVersion = snap.CurrentVersion,
                    LatestVersion = snap.LatestVersion,
                    UpdateAvailable = true,
                    DownloadUrl = snap.DownloadUrl,
                    ReleasePageUrl = snap.ReleasePageUrl,
                    StatusText = $"Download failed: {ex.Message}"
                };
            }
        }
    }
}
