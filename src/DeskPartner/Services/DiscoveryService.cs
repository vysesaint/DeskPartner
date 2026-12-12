using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace DeskPartner.Services;

public sealed class Peer
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public int Port { get; set; }
    public string Thumbprint { get; set; } = "";
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;
    public bool Online => (DateTime.UtcNow - LastSeen).TotalSeconds < 12;
}

public sealed class DiscoveryService : IDisposable
{
    public const int DiscoveryPort = 7421;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;
    private readonly Dictionary<string, Peer> _peers = new();
    private readonly object _sync = new();
    private DateTime _lastAnnounce = DateTime.MinValue;

    public event EventHandler? PeersChanged;
    public bool Enabled { get; set; } = true;

    public IReadOnlyList<Peer> Peers
    {
        get { lock (_sync) return _peers.Values.Where(p => p.Online).OrderBy(p => p.Name).ToList(); }
    }

    public void Start()
    {
        if (_udp != null) return;
        try
        {
            _udp = new UdpClient();
            _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udp.EnableBroadcast = true;
            _udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => ReceiveLoopAsync(_cts.Token));
            _ = Task.Run(() => AnnounceLoopAsync(_cts.Token));
        }
        catch
        {
            _udp?.Dispose();
            _udp = null;
        }
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (Enabled)
                {
                    var s = AppState.I.S;
                    if (PortInUse()) { /* listener owns the port */ }
                    var payload = JsonSerializer.Serialize(new
                    {
                        t = "dp.announce",
                        v = 1,
                        id = s.DeviceId,
                        name = s.DeviceName,
                        port = s.Port,
                        fp = s.TlsThumbprint
                    });
                    var bytes = Encoding.UTF8.GetBytes(payload);
                    if (_udp != null)
                        await _udp.SendAsync(bytes, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort), ct);
                }
            }
            catch { }
            try { await Task.Delay(3000, ct); } catch { break; }
        }
    }

    private bool PortInUse() => false;

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp != null)
        {
            try
            {
                var res = await _udp.ReceiveAsync(ct);
                var json = Encoding.UTF8.GetString(res.Buffer);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (!root.TryGetProperty("t", out var t) || t.GetString() != "dp.announce") continue;
                var id = root.GetProperty("id").GetString() ?? "";
                if (id == AppState.I.S.DeviceId) continue;
                var peer = new Peer
                {
                    Id = id,
                    Name = root.GetProperty("name").GetString() ?? id,
                    Port = root.GetProperty("port").GetInt32(),
                    Thumbprint = root.TryGetProperty("fp", out var fp) ? fp.GetString() ?? "" : "",
                    Address = res.RemoteEndPoint.Address.ToString(),
                    LastSeen = DateTime.UtcNow
                };
                bool changed;
                lock (_sync)
                {
                    if (_peers.TryGetValue(id, out var old) &&
                        old.Address == peer.Address && old.Name == peer.Name && old.Port == peer.Port)
                    {
                        old.LastSeen = peer.LastSeen;
                        changed = false;
                    }
                    else
                    {
                        _peers[id] = peer;
                        changed = true;
                    }
                }
                if (changed) PeersChanged?.Invoke(this, EventArgs.Empty);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _udp?.Dispose();
        _udp = null;
    }
}
