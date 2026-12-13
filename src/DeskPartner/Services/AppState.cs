using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskPartner.Services;

public sealed class Settings
{
    public string ProfileName { get; set; } = Environment.UserName;
    public string DeviceId { get; set; } = "";
    public string DeviceName { get; set; } = Environment.MachineName;
    public string TempPassword { get; set; } = "";
    public string SecurityPasswordSalt { get; set; } = "";
    public string SecurityPasswordHash { get; set; } = "";
    public bool HasSecurityPassword => !string.IsNullOrEmpty(SecurityPasswordHash);

    public bool AllowAccess { get; set; } = true;
    public bool RequireApproval { get; set; } = true;
    public bool VerifySystemPassword { get; set; } = false;
    public string AuthMode { get; set; } = "temp"; // temp | security | either
    public bool RotateTempAfterSession { get; set; } = true;
    public bool SavePastPasswords { get; set; } = false;

    public int Port { get; set; } = 7420;
    public bool DiscoveryEnabled { get; set; } = true;

    // Internet relay: device-ID connections through the WebSocket relay worker.
    // Internet relay: device-ID connections through the DeskPartner relay worker.
    // Enabled by default; there is no UI. RelayUrl can override the built-in URL.
    public bool RelayEnabled { get; set; } = true;
    public string RelayUrl { get; set; } = "";

    public string QualityPreset { get; set; } = "balanced"; // smooth | balanced | high
    public int MaxFps { get; set; } = 60;
    public int MaxWidth { get; set; } = 1600;
    public int JpegQuality { get; set; } = 70;
    public bool ClipboardSync { get; set; } = true;
    public bool MouseRelative { get; set; } = false;
    public bool StartWithWindows { get; set; } = false;
    public bool PlaySoundOnConnect { get; set; } = true;
    public string RecordingsDir { get; set; } = "";
    public string Language { get; set; } = "en-US";

    public string TlsThumbprint { get; set; } = "";

    // Release channel. Empty means the built-in publisher feed.
    public bool AutoUpdateCheck { get; set; } = true;
    public string UpdateFeed { get; set; } = "";
}

public sealed class DeviceRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; } = 7420;
    public string Note { get; set; } = "";
    public bool Pinned { get; set; } = false;
    public bool HasPassword { get; set; } = false;
    public string PasswordBlob { get; set; } = ""; // DPAPI protected, base64
    public string Thumbprint { get; set; } = ""; // last verified TLS certificate (TOFU pin)
    public DateTime LastConnected { get; set; } = DateTime.MinValue;
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public bool EverConnected { get; set; } = false;
}

public sealed class PersistedState
{
    public Settings Settings { get; set; } = new();
    public List<DeviceRecord> Devices { get; set; } = new();
    public List<string> RecentIds { get; set; } = new();
}

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskPartner");
    public static string StateFile => Path.Combine(Root, "state.json");
    public static string AuditFile => Path.Combine(Root, "audit.log");
    public static string CertFile => Path.Combine(Root, "identity.pfx");
    public static string DownDir => Path.Combine(Root, "Downloads");
    public static string LogDir => Path.Combine(Root, "Logs");
    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(DownDir);
        Directory.CreateDirectory(LogDir);
    }
}

public sealed class AppState
{
    private static readonly Lazy<AppState> _lazy = new(() => new AppState());
    public static AppState I => _lazy.Value;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public PersistedState Data { get; private set; } = new();
    public Settings S => Data.Settings;
    public event EventHandler? Changed;

    private AppState()
    {
        AppPaths.Ensure();
        Load();
        if (string.IsNullOrEmpty(S.DeviceId))
        {
            var bytes = RandomNumberGenerator.GetBytes(4);
            var num = BitConverter.ToUInt32(bytes) % 900_000_000u + 100_000_000u;
            S.DeviceId = num.ToString();
            S.TempPassword = GeneratePassword();
            S.RecordingsDir = Path.Combine(AppPaths.Root, "Recordings");
            Save();
            Directory.CreateDirectory(S.RecordingsDir);
        }
        if (string.IsNullOrEmpty(S.TempPassword)) { S.TempPassword = GeneratePassword(); Save(); }
        if (string.IsNullOrEmpty(S.RecordingsDir)) { S.RecordingsDir = Path.Combine(AppPaths.Root, "Recordings"); Directory.CreateDirectory(S.RecordingsDir); }
    }

    public static string GeneratePassword()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        Span<char> buf = stackalloc char[8];
        Span<byte> rnd = stackalloc byte[8];
        RandomNumberGenerator.Fill(rnd);
        for (int i = 0; i < 8; i++) buf[i] = alphabet[rnd[i] % alphabet.Length];
        return new string(buf);
    }

    public void Load()
    {
        try
        {
            if (File.Exists(AppPaths.StateFile))
            {
                var json = File.ReadAllText(AppPaths.StateFile);
                var st = JsonSerializer.Deserialize<PersistedState>(json, JsonOpts);
                if (st != null) Data = st;
            }
        }
        catch { Data = new PersistedState(); }
    }

    public void Save()
    {
        try
        {
            var tmp = AppPaths.StateFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, JsonOpts));
            File.Move(tmp, AppPaths.StateFile, true);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    public DeviceRecord GetOrAdd(string id, string name = "")
    {
        var d = Data.Devices.FirstOrDefault(x => x.Id == id);
        if (d == null)
        {
            d = new DeviceRecord { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name };
            Data.Devices.Add(d);
        }
        return d;
    }

    public void TouchRecent(string id)
    {
        Data.RecentIds.Remove(id);
        Data.RecentIds.Insert(0, id);
        if (Data.RecentIds.Count > 12) Data.RecentIds.RemoveRange(12, Data.RecentIds.Count - 12);
        Save();
    }

    public static string FormatId(string id) =>
        id.Length == 9 ? id.Substring(0, 3) + " " + id.Substring(3, 3) + " " + id.Substring(6) : id;
}
