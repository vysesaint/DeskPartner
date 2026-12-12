using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskPartner.Services;

/// <summary>Release manifest fetched from the publisher feed.</summary>
public sealed class VersionManifest
{
    public string Latest { get; set; } = "";
    public string Min { get; set; } = "";
    public bool Locked { get; set; }
    public string LockBelow { get; set; } = "";
    public string Url { get; set; } = "";
    public string Message { get; set; } = "";
    public string Published { get; set; } = "";
}

public static class AppInfo
{
    public static Version Version { get; } =
        typeof(AppInfo).Assembly.GetName().Version ?? new Version(1, 0, 0);

    public static string VersionText =>
        Version.Revision > 0
            ? $"{Version.Major}.{Version.Minor}.{Version.Build}.{Version.Revision}"
            : $"{Version.Major}.{Version.Minor}.{Version.Build}";

    // Publisher controls: push version.json to this path to raise `min`
    // (retires older builds) or set `locked` + `lockBelow` for a hard stop.
    public const string DefaultFeed =
        "https://raw.githubusercontent.com/vysesaint/DeskPartner/main/version.json";

    public const string ReleasesUrl =
        "https://github.com/vysesaint/DeskPartner/releases/latest";
}

/// <summary>
/// Version gate and publisher kill-switch. The manifest is checked at startup
/// and every six hours. A cached manifest is enforced offline, so once a build
/// has been retired it stays retired until a newer manifest clears it.
/// </summary>
public static class VersionGate
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions ReadJson = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly object Gate = new();
    private static VersionManifest? _last;
    private static bool _locked;
    private static bool _busy;
    private static string _signature = "";
    private static DateTime _lastCheck = DateTime.MinValue;
    private static Timer? _timer;

    public static event Action<VersionManifest>? UpdateAvailable;
    public static event Action<VersionManifest, string>? Locked;
    public static event Action? Unlocked;

    public static bool IsLocked { get { lock (Gate) return _locked; } }
    public static VersionManifest? Last { get { lock (Gate) return _last; } }
    public static string CurrentVersion => AppInfo.VersionText;
    public static string Feed =>
        string.IsNullOrWhiteSpace(AppState.I.S.UpdateFeed) ? AppInfo.DefaultFeed : AppState.I.S.UpdateFeed.Trim();

    public static string DownloadUrl =>
        !string.IsNullOrWhiteSpace(_last?.Url) ? _last!.Url : AppInfo.ReleasesUrl;

    public static void Start()
    {
        LoadCache();
        _timer = new Timer(_ => _ = CheckAsync(false), null,
            TimeSpan.FromSeconds(4), TimeSpan.FromHours(6));
    }

    /// <summary>True when <paramref name="text"/> parses to a version above this build.</summary>
    public static bool IsNewer(string? text)
    {
        var v = Parse(text);
        return v != null && v > AppInfo.Version;
    }

    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().TrimStart('v', 'V');
        var cut = s.IndexOfAny(new[] { '-', '+' });
        if (cut > 0) s = s[..cut];
        return Version.TryParse(s, out var v) ? v : null;
    }

    public static async Task<VersionManifest?> CheckAsync(bool force)
    {
        lock (Gate)
        {
            if (_busy) return _last;
        }
        if (!force && !AppState.I.S.AutoUpdateCheck) return Last;
        if (!force && DateTime.UtcNow - _lastCheck < TimeSpan.FromMinutes(3)) return Last;

        lock (Gate) _busy = true;
        try
        {
            var url = Feed + (Feed.Contains('?') ? "&" : "?") + "t=" +
                      DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            req.Headers.UserAgent.ParseAdd("DeskPartner/" + AppInfo.VersionText);

            using var res = await Http.SendAsync(req).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                throw new HttpRequestException("HTTP " + (int)res.StatusCode);

            var body = (await res.Content.ReadAsStringAsync().ConfigureAwait(false)).TrimStart('\uFEFF');
            var manifest = JsonSerializer.Deserialize<VersionManifest>(body, ReadJson)
                           ?? throw new InvalidDataException("empty manifest");

            Apply(manifest, "remote");
            SaveCache(manifest);
            return manifest;
        }
        catch (Exception ex)
        {
            AuditLog.Write("version.offline", ex.Message);
            return Last;
        }
        finally
        {
            lock (Gate) _busy = false;
        }
    }

    private static void Apply(VersionManifest m, string source)
    {
        Action<VersionManifest, string>? lockHandler = null;
        Action? unlockHandler = null;
        Action<VersionManifest>? updateHandler = null;
        string reason = "";

        lock (Gate)
        {
            _last = m;
            _lastCheck = DateTime.UtcNow;

            var current = AppInfo.Version;
            bool lockNow = false;

            if (m.Locked)
            {
                var below = Parse(m.LockBelow) ?? Parse(m.Latest);
                if (below == null || current < below)
                {
                    lockNow = true;
                    reason = m.Message;
                }
            }

            var min = Parse(m.Min);
            if (min != null && current < min)
            {
                lockNow = true;
                if (string.IsNullOrWhiteSpace(reason))
                    reason = "This build is older than the minimum supported version.";
            }

            bool update = IsNewer(m.Latest) && !lockNow;

            var sig = $"{m.Latest}|{m.Min}|{m.Locked}|{m.LockBelow}|{lockNow}|{update}";
            if (sig != _signature)
            {
                _signature = sig;
                AuditLog.Write("version.check",
                    $"current={AppInfo.VersionText} latest={m.Latest} min={m.Min} " +
                    $"hardLock={m.Locked} locked={lockNow} update={update} via={source}");
            }

            if (lockNow && !_locked)
            {
                _locked = true;
                AuditLog.Write("version.locked",
                    $"current={AppInfo.VersionText} reason={reason}");
                lockHandler = Locked;
            }
            else if (!lockNow && _locked)
            {
                _locked = false;
                AuditLog.Write("version.unlocked", "manifest permits this build");
                unlockHandler = Unlocked;
            }

            if (update) updateHandler = UpdateAvailable;
        }

        if (!string.IsNullOrWhiteSpace(reason) || lockHandler != null)
        {
            try { lockHandler?.Invoke(m, string.IsNullOrWhiteSpace(reason)
                ? "The publisher has retired this build." : reason); } catch { }
        }
        try { unlockHandler?.Invoke(); } catch { }
        try { updateHandler?.Invoke(m); } catch { }
    }

    private static string CacheFile => Path.Combine(AppPaths.Root, "version.cache.json");

    private static void LoadCache()
    {
        try
        {
            if (!File.Exists(CacheFile)) return;
            var m = JsonSerializer.Deserialize<VersionManifest>(
                File.ReadAllText(CacheFile).TrimStart('\uFEFF'), ReadJson);
            if (m != null) Apply(m, "cache");
        }
        catch { }
    }

    private static void SaveCache(VersionManifest m)
    {
        try { File.WriteAllText(CacheFile, JsonSerializer.Serialize(m, WriteJson)); }
        catch { }
    }
}
