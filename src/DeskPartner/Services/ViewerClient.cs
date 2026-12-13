using System.Collections.Concurrent;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using DeskPartner.Protocol;

namespace DeskPartner.Services;

public sealed class FileEntry
{
    public string Name { get; set; } = "";
    public bool Dir { get; set; }
    public long Size { get; set; }
    public long Modified { get; set; }
    public string Path { get; set; } = "";
    public string SizeText => Dir ? "" : FormatSize(Size);
    public string ModifiedText => Modified <= 0 ? "" : new DateTime(Modified, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    public static string FormatSize(long b)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = b; int i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{b} B" : $"{v:0.#} {units[i]}";
    }
}

public sealed class ViewerClient : IDisposable
{
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    private TcpClient? _tcp;
    private ClientWebSocket? _ws;
    private SslStream? _ssl;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<int, DownloadState> _downloads = new();
    private CancellationTokenSource? _cts;
    private Task? _readTask;
    private Task? _pingTask;
    private DateTime _lastReceived = DateTime.UtcNow;
    private int _tidSeed = 1;

    public string HostAddress { get; private set; } = "";
    public string HostDeviceName { get; private set; } = "";
    public string HostDeviceId { get; private set; } = "";
    public string HostThumbprint { get; private set; } = "";
    public bool AllowAccess { get; private set; }
    public bool WantsControl { get; private set; }
    public bool IsConnected => _ssl != null;

    public event Action<byte[], int, int, int>? FrameReceived;
    /// <summary>Patch: JPEG bytes, frame width/height, then patch x/y.</summary>
    public event Action<byte[], int, int, int, int>? PatchReceived;
    public event Action<List<MonitorInfo>>? MonitorsReceived;
    public event Action<string>? ClipboardReceived;
    public event Action<string, List<FileEntry>>? FileListReceived;
    public event Action<int, long, long, string, bool>? TransferProgress;
    public event Action<int, bool, string, string>? TransferCompleted;
    public event Action<string>? Disconnected;

    private sealed class DownloadState
    {
        public FileStream? Stream;
        public long Total;
        public long Received;
        public string Name = "";
        public string LocalPath = "";
    }

    public async Task ConnectAsync(string host, int port, string expectedThumbprint, string password,
        bool wantsControl, CancellationToken ct, string? relayId = null)
    {
        bool viaRelay = !string.IsNullOrEmpty(relayId);
        HostAddress = viaRelay ? "relay/" + relayId : $"{host}:{port}";
        WantsControl = wantsControl;

        if (viaRelay)
        {
            var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            // Never route relay traffic through the system HTTP proxy. A local
            // proxy answers the WebSocket upgrade with 502 ("proxy tunnel
            // request failed"), so sessions that work direct die after the
            // relay reconnect. An empty WebProxy means "no proxy".
            ws.Options.Proxy = new System.Net.WebProxy();
            await ws.ConnectAsync(RelayTransport.ViewUri(relayId!), ct);
            _ws = ws;
            _ssl = new SslStream(new WebSocketStream(ws), false, (sender, cert, chain, errors) =>
            {
                if (cert is X509Certificate2 x2)
                    return CertificateService.MatchesPin(x2, string.IsNullOrWhiteSpace(expectedThumbprint) ? null : expectedThumbprint);
                return string.IsNullOrEmpty(expectedThumbprint);
            });
        }
        else
        {
            _tcp = new TcpClient { NoDelay = true };
            await _tcp.ConnectAsync(host, port, ct);
            _ssl = new SslStream(_tcp.GetStream(), false, (sender, cert, chain, errors) =>
            {
                if (cert is X509Certificate2 x2)
                    return CertificateService.MatchesPin(x2, string.IsNullOrWhiteSpace(expectedThumbprint) ? null : expectedThumbprint);
                return string.IsNullOrEmpty(expectedThumbprint);
            });
        }

        await _ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = viaRelay ? "deskpartner-relay" : host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            CertificateRevocationCheckMode = X509RevocationMode.NoCheck
        }, ct);

        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        await Frames.SendAsync(_ssl, MsgType.Hello, Buf.Build(w =>
        {
            w.Write(1);
            w.Write(AppState.I.S.DeviceName);
            w.Write(wantsControl);
        }), ct);

        var ack = await Frames.ReadAsync(_ssl, ct);
        if (ack.Type != MsgType.HelloAck) throw new InvalidDataException("Unexpected handshake reply");
        using (var r = new BinaryReader(new MemoryStream(ack.Payload)))
        {
            r.ReadInt32();
            HostDeviceName = r.ReadString();
            HostDeviceId = r.ReadString();
            HostThumbprint = r.ReadString();
            AllowAccess = r.ReadBoolean();
        }

        await Frames.SendAsync(_ssl, MsgType.Auth, Buf.Build(w => w.Write(password.Trim())), ct);

        var res = await Frames.ReadAsync(_ssl, ct);
        if (res.Type != MsgType.AuthResult) throw new InvalidDataException("Unexpected auth reply");
        bool ok; string message;
        using (var r = new BinaryReader(new MemoryStream(res.Payload))) { ok = r.ReadBoolean(); message = r.ReadString(); }
        if (!ok) throw new UnauthorizedAccessException(message);

        _readTask = Task.Run(() => ReadLoopAsync(_cts.Token));
        _pingTask = Task.Run(() => PingLoopAsync(_cts.Token));

        // Announce patch support. Hosts that predate this ignore the message
        // and keep sending whole frames.
        try { await Frames.SendAsync(_ssl, MsgType.Media, new byte[] { 1 }, ct); } catch { }
    }

    private async Task PingLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var sent = DateTime.UtcNow;
                await Send(MsgType.Ping, Array.Empty<byte>(), ct);
                if ((DateTime.UtcNow - _lastReceived).TotalSeconds > 25)
                {
                    Disconnected?.Invoke("Connection timed out.");
                    Close();
                    return;
                }
            }
            catch { }
            try { await Task.Delay(5000, ct); } catch { break; }
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        string reason = "Connection closed.";
        try
        {
            while (!ct.IsCancellationRequested && _ssl != null)
            {
                var p = await Frames.ReadAsync(_ssl, ct);
                _lastReceived = DateTime.UtcNow;
                switch (p.Type)
                {
                    case MsgType.Frame:
                        if (p.Payload.Length > 12)
                        {
                            int w = BitConverter.ToInt32(p.Payload, 0);
                            int h = BitConverter.ToInt32(p.Payload, 4);
                            int mon = BitConverter.ToInt32(p.Payload, 8);
                            var jpeg = new byte[p.Payload.Length - 12];
                            Buffer.BlockCopy(p.Payload, 12, jpeg, 0, jpeg.Length);
                            FrameReceived?.Invoke(jpeg, w, h, mon);
                        }
                        break;
                    case MsgType.Patch:
                        if (p.Payload.Length > 20)
                        {
                            int fw = BitConverter.ToInt32(p.Payload, 0);
                            int fh = BitConverter.ToInt32(p.Payload, 4);
                            int px = BitConverter.ToInt32(p.Payload, 8);
                            int py = BitConverter.ToInt32(p.Payload, 12);
                            var jpeg = new byte[p.Payload.Length - 20];
                            Buffer.BlockCopy(p.Payload, 20, jpeg, 0, jpeg.Length);
                            PatchReceived?.Invoke(jpeg, fw, fh, px, py);
                        }
                        break;
                    case MsgType.Monitors:
                        try
                        {
                            var list = JsonSerializer.Deserialize<List<MonitorInfo>>(Frames.ReadText(p.Payload));
                            if (list != null) MonitorsReceived?.Invoke(list);
                        }
                        catch { }
                        break;
                    case MsgType.Clipboard:
                        if (AppState.I.S.ClipboardSync) ClipboardReceived?.Invoke(Frames.ReadText(p.Payload));
                        break;
                    case MsgType.FileListRes:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            var path = r.ReadString();
                            var json = r.ReadString();
                            try
                            {
                                var list = JsonSerializer.Deserialize<List<FileEntry>>(json, JsonOpts) ?? new List<FileEntry>();
                                FileListReceived?.Invoke(path, list);
                            }
                            catch { }
                        }
                        break;
                    case MsgType.FileGetRes:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            int tid = r.ReadInt32();
                            bool ok = r.ReadBoolean();
                            long size = r.ReadInt64();
                            string name = r.ReadString();
                            if (ok)
                            {
                                var dir = Path.Combine(AppPaths.DownDir, name);
                                var state = new DownloadState
                                {
                                    Total = size,
                                    Name = name,
                                    LocalPath = UniquePath(dir)
                                };
                                state.Stream = new FileStream(state.LocalPath, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, true);
                                _downloads[tid] = state;
                                TransferProgress?.Invoke(tid, 0, size, name, false);
                            }
                            else
                            {
                                TransferCompleted?.Invoke(tid, false, name, "");
                            }
                        }
                        break;
                    case MsgType.FileChunk:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            int tid = r.ReadInt32();
                            if (_downloads.TryGetValue(tid, out var st) && st.Stream != null)
                            {
                                var data = r.ReadBytes(p.Payload.Length - 4);
                                await st.Stream.WriteAsync(data, ct);
                                st.Received += data.Length;
                                TransferProgress?.Invoke(tid, st.Received, st.Total, st.Name, false);
                            }
                        }
                        break;
                    case MsgType.FileEnd:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            int tid = r.ReadInt32();
                            bool ok = r.ReadBoolean();
                            string msg = r.ReadString();
                            if (_downloads.TryRemove(tid, out var st))
                            {
                                try { st.Stream?.Dispose(); } catch { }
                                TransferCompleted?.Invoke(tid, ok, st.LocalPath, msg);
                            }
                            else if (!ok)
                            {
                                TransferCompleted?.Invoke(tid, false, msg, msg);
                            }
                        }
                        break;
                    case MsgType.FilePutRes:
                        break;
                    case MsgType.FileErr:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            int tid = r.ReadInt32();
                            string msg = r.ReadString();
                            if (tid > 0)
                            {
                                if (_downloads.TryRemove(tid, out var st)) { try { st.Stream?.Dispose(); } catch { } }
                                TransferCompleted?.Invoke(tid, false, msg, msg);
                            }
                        }
                        break;
                    case MsgType.Pong:
                        break;
                    case MsgType.Disconnect:
                        reason = "The remote device ended the session.";
                        goto done;
                }
            }
        }
        catch (OperationCanceledException) { reason = "Disconnected."; }
        catch (IOException) { reason = "Connection lost."; }
        catch (Exception ex) { reason = ex.Message; }

    done:
        Close();
        Disconnected?.Invoke(reason);
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return path;
    }

    private async Task Send(byte type, byte[] payload, CancellationToken ct)
    {
        var ssl = _ssl;
        if (ssl == null) return;
        await _sendLock.WaitAsync(ct);
        try { await Frames.SendAsync(ssl, type, payload, ct); }
        finally { _sendLock.Release(); }
    }

    public void SendMouseMove(int nx, int ny)
    {
        Send(MsgType.Mouse, Buf.Build(w => { w.Write((byte)0); w.Write(nx); w.Write(ny); w.Write(0); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
    }

    public void SendMouseButton(int kind)
    {
        Send(MsgType.Mouse, Buf.Build(w => { w.Write((byte)kind); w.Write(0); w.Write(0); w.Write(0); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
    }

    public void SendWheel(int delta, bool horizontal = false)
    {
        Send(MsgType.Wheel, Buf.Build(w => { w.Write(delta); w.Write(horizontal); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
    }

    public void SendKey(int vk, bool down)
    {
        Send(MsgType.Key, Buf.Build(w => { w.Write(vk); w.Write(down); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
    }

    public void SendClipboard(string text)
    {
        if (!AppState.I.S.ClipboardSync) return;
        Send(MsgType.Clipboard, Encoding.UTF8.GetBytes(text), _cts?.Token ?? default).ContinueWith(_ => { });
    }

    public void SelectMonitor(int index)
    {
        Send(MsgType.SelectMonitor, Buf.Build(w => w.Write(index)), _cts?.Token ?? default).ContinueWith(_ => { });
    }

    public void SetQuality(int maxWidth, int fps, int jpegQuality)
    {
        Send(MsgType.Quality, Buf.Build(w => { w.Write(maxWidth); w.Write(fps); w.Write(jpegQuality); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
    }

    public void RequestKeyFrame()
    {
        Send(MsgType.RequestKey, Array.Empty<byte>(), _cts?.Token ?? default).ContinueWith(_ => { });
    }

    public void RequestFileList(string path)
    {
        Send(MsgType.FileListReq, Encoding.UTF8.GetBytes(path), _cts?.Token ?? default).ContinueWith(_ => { });
    }

    public int DownloadFile(string remotePath)
    {
        int tid = Interlocked.Increment(ref _tidSeed);
        Send(MsgType.FileGetReq, Buf.Build(w => { w.Write(tid); w.Write(remotePath); }), _cts?.Token ?? default)
            .ContinueWith(_ => { });
        return tid;
    }

    public async Task UploadFileAsync(string localPath, string remotePath, Action<int, long, long>? progress = null)
    {
        int tid = Interlocked.Increment(ref _tidSeed);
        var fi = new FileInfo(localPath);
        await Send(MsgType.FilePutReq, Buf.Build(w =>
        {
            w.Write(tid); w.Write(remotePath); w.Write(fi.Length);
        }), _cts?.Token ?? default);

        using var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, true);
        var buffer = new byte[64 * 1024];
        long done = 0;
        int read;
        while ((read = await fs.ReadAsync(buffer, _cts?.Token ?? default)) > 0)
        {
            var chunk = new byte[4 + read];
            BitConverter.TryWriteBytes(chunk.AsSpan(0, 4), tid);
            Buffer.BlockCopy(buffer, 0, chunk, 4, read);
            await Send(MsgType.FileChunk, chunk, _cts?.Token ?? default);
            done += read;
            progress?.Invoke(tid, done, fi.Length);
        }
        await Send(MsgType.FileEnd, Buf.Build(w => { w.Write(tid); w.Write(true); w.Write(""); }), _cts?.Token ?? default);
        TransferCompleted?.Invoke(tid, true, remotePath, "Upload finished.");
    }

    public void Disconnect()
    {
        try { Send(MsgType.Disconnect, Array.Empty<byte>(), _cts?.Token ?? default).Wait(300); } catch { }
        Close();
    }

    private void Close()
    {
        try { _cts?.Cancel(); } catch { }
        try { _ssl?.Dispose(); } catch { }
        try { _tcp?.Dispose(); } catch { }
        try { _ws?.Dispose(); } catch { }
        _ssl = null;
        _tcp = null;
        _ws = null;
        foreach (var d in _downloads.Values) { try { d.Stream?.Dispose(); } catch { } }
        _downloads.Clear();
    }

    public void Dispose() => Close();
}
