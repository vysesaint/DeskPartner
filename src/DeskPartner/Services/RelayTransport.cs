using System.Net.WebSockets;

namespace DeskPartner.Services;

/// <summary>
/// Builds relay endpoints from the configured base URL. The relay only moves
/// opaque bytes; TLS still terminates at each device, so the relay operator
/// never sees plaintext.
/// </summary>
public static class RelayTransport
{
    public const string DefaultUrl = "https://deskpartner-relay.deskpartner.workers.dev";

    public static string BaseUrl
    {
        get
        {
            var configured = AppState.I.S.RelayUrl.Trim();
            return (configured.Length > 0 ? configured : DefaultUrl).TrimEnd('/');
        }
    }

    public static bool IsConfigured =>
        AppState.I.S.RelayEnabled && BaseUrl.Length >= 8;

    public static Uri HostUri(string deviceId) => Build("room/" + deviceId + "?role=host");

    public static Uri ViewUri(string deviceId) => Build("room/" + deviceId + "?role=view");

    public static WebSocketStream ConnectViewer(string deviceId, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        ws.Options.Proxy = new System.Net.WebProxy(); // relay goes direct
        ws.ConnectAsync(ViewUri(deviceId), ct).GetAwaiter().GetResult();
        return new WebSocketStream(ws);
    }

    private static Uri Build(string path)
    {
        var b = BaseUrl;
        if (b.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            b = "wss://" + b[8..];
        else if (b.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            b = "ws://" + b[7..];
        else if (!b.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) &&
                 !b.StartsWith("wss://", StringComparison.OrdinalIgnoreCase))
            b = "wss://" + b;
        return new Uri(b + "/" + path);
    }
}
