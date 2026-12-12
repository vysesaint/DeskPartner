using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Windows;
using DeskPartner.Protocol;

namespace DeskPartner.Services;

public sealed class PendingConnection
{
    public string ClientName { get; init; } = "";
    public string Address { get; init; } = "";
    public string DeviceId { get; init; } = "";
    public bool WantsControl { get; init; } = true;
    public TaskCompletionSource<bool> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

public sealed class ActiveSession
{
    public string Id { get; init; } = "";
    public string ClientName { get; init; } = "";
    public string Address { get; init; } = "";
    public bool ControlGranted { get; init; }
    public DateTime StartedAt { get; init; } = DateTime.Now;
    public bool IsFilesOnly => !ControlGranted;
    internal Action? CloseAction { get; init; }
    public void Disconnect() => CloseAction?.Invoke();
    public string StartedText => StartedAt.ToString("HH:mm:ss");
}

public sealed class HostService : IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private readonly List<ActiveSession> _sessions = new();
    private readonly object _sessionSync = new();

    public DiscoveryService Discovery { get; } = new();
    public bool IsRunning { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler<string>? Status;
    public event EventHandler? SessionsChanged;
    public Func<PendingConnection, Task<bool>>? ApprovalRequested;

    public IReadOnlyList<ActiveSession> Sessions
    {
        get { lock (_sessionSync) return _sessions.ToList(); }
    }

    public void Start()
    {
        if (IsRunning) return;
        try
        {
            var cert = CertificateService.GetOrCreate();
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Any, AppState.I.S.Port);
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start(8);
            IsRunning = true;
            LastError = null;
            Discovery.Enabled = AppState.I.S.DiscoveryEnabled;
            Discovery.Start();
            _ = Task.Run(() => AcceptLoopAsync(_cts.Token));
            if (RelayTransport.IsConfigured)
                _ = Task.Run(() => RelayLoopAsync(_cts.Token));
            AuditLog.Write("host.start", "listening on port " + AppState.I.S.Port);
            Status?.Invoke(this, "Listening on port " + AppState.I.S.Port);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            IsRunning = false;
            AuditLog.Write("host.error", ex.Message);
            Status?.Invoke(this, "Cannot listen: " + ex.Message);
        }
    }

    public void Restart()
    {
        Stop();
        Start();
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        IsRunning = false;
        lock (_sessionSync)
        {
            foreach (var s in _sessions.ToList()) { try { s.Disconnect(); } catch { } }
            _sessions.Clear();
        }
        Discovery.Dispose();
        AuditLog.Write("host.stop", "listener stopped");
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            TcpClient client;
            try { client = await _listener.AcceptTcpClientAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { LastError = ex.Message; continue; }

            _ = Task.Run(() => HandleClientAsync(client, ct), ct);
        }
    }

    private async Task RelayLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var id = AppState.I.S.DeviceId;
            try
            {
                var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                await ws.ConnectAsync(RelayTransport.HostUri(id), ct);
                AuditLog.Write("relay.host", "joined relay room " + id);
                Status?.Invoke(this, "Relay ready · " + AppState.FormatId(id));

                using var stream = new WebSocketStream(ws);
                using var monitorCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var monitor = Task.Run(async () =>
                {
                    // The room pings every 20 s; silence past 90 s means the
                    // socket died without a close frame reaching this side.
                    while (!monitorCts.IsCancellationRequested)
                    {
                        try { await Task.Delay(15000, monitorCts.Token); }
                        catch { return; }
                        if (DateTime.UtcNow - stream.LastReceivedUtc > TimeSpan.FromSeconds(90))
                        {
                            AuditLog.Write("relay.stale", "no frame in 90 s, reconnecting");
                            try { ws.Abort(); } catch { }
                            return;
                        }
                    }
                }, monitorCts.Token);
                try
                {
                    await HandleStreamAsync(stream, "relay", ct);
                }
                finally
                {
                    monitorCts.Cancel();
                    try { await monitor; } catch { }
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                AuditLog.Write("relay.error", ex.GetType().Name + ": " + ex.Message);
            }
            try { await Task.Delay(2000, ct); } catch { break; }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken hostCt)
    {
        string address = (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        try
        {
            client.NoDelay = true;
            client.ReceiveTimeout = 0;

            using var _ = client;
            await HandleStreamAsync(client.GetStream(), address, hostCt);
        }
        catch (Exception ex)
        {
            if (ex is not EndOfStreamException && ex is not IOException && ex is not OperationCanceledException)
                AuditLog.Write("session.error", ex.GetType().Name + ": " + ex.Message, address);
        }
    }

    private async Task HandleStreamAsync(Stream rawStream, string address, CancellationToken hostCt)
    {
        try
        {
            using var ssl = new SslStream(rawStream, false);
            var cert = CertificateService.GetOrCreate();
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = cert,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                ClientCertificateRequired = false,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            }, hostCt);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(hostCt);
            var ct = linked.Token;

            // ---- Hello ----
            var hello = await Frames.ReadAsync(ssl, ct);
            if (hello.Type != MsgType.Hello) return;

            string clientName = "Unknown device";
            bool wantsControl = true;
            int proto = 0;
            using (var r = new BinaryReader(new MemoryStream(hello.Payload)))
            {
                proto = r.ReadInt32();
                clientName = r.ReadString();
                wantsControl = r.ReadBoolean();
            }
            if (proto != 1) return;

            await Frames.SendAsync(ssl, MsgType.HelloAck, Buf.Build(w =>
            {
                w.Write(1);                     // protocol version
                w.Write(AppState.I.S.DeviceName);
                w.Write(AppState.I.S.DeviceId);
                w.Write(CertificateService.Thumbprint);
                w.Write(AppState.I.S.AllowAccess);
            }), ct);

            if (!AppState.I.S.AllowAccess)
            {
                await SendAuthResult(ssl, false, "Access to this device is turned off.", ct);
                AuditLog.Write("auth.denied", "access disabled for " + clientName + " from " + address, address);
                return;
            }

            // ---- Auth ----
            var auth = await Frames.ReadAsync(ssl, ct);
            if (auth.Type != MsgType.Auth) return;
            string password;
            using (var r = new BinaryReader(new MemoryStream(auth.Payload))) password = r.ReadString();

            await Task.Delay(120, ct); // mild brute-force damper

            bool ok = VerifyPassword(password);
            if (AppState.I.S.VerifySystemPassword && ok)
                ok = VerifyWindowsLogon(password);

            if (!ok)
            {
                await SendAuthResult(ssl, false, "Please enter a correct password", ct);
                AuditLog.Write("auth.failed", clientName + " from " + address, address);
                return;
            }

            // ---- Consent ----
            bool requireApproval = AppState.I.S.RequireApproval;
            if (requireApproval)
            {
                var pending = new PendingConnection
                {
                    ClientName = clientName,
                    Address = address,
                    WantsControl = wantsControl
                };
                var handler = ApprovalRequested;
                if (handler == null)
                {
                    await SendAuthResult(ssl, false, "This device did not respond to the access request.", ct);
                    return;
                }

                var approved = await handler(pending);
                if (!approved)
                {
                    await SendAuthResult(ssl, false, "The connection request was rejected on the remote device.", ct);
                    AuditLog.Write("auth.rejected", clientName + " from " + address, address);
                    return;
                }
            }

            string sessionId = Guid.NewGuid().ToString("N").Substring(0, 10);
            await SendAuthResult(ssl, true, "Connected", ct);
            await Frames.SendAsync(ssl, MsgType.SessionInfo, Buf.Build(w =>
            {
                w.Write(sessionId);
                w.Write(Environment.MachineName);
                w.Write(wantsControl);
            }), ct);

            AuditLog.Write("session.open", $"{clientName} from {address}, control={wantsControl}", address);

            var session = new HostSession(this, ssl, ct, clientName, address, sessionId, wantsControl);
            var active = new ActiveSession
            {
                Id = sessionId,
                ClientName = clientName,
                Address = address,
                ControlGranted = wantsControl,
                CloseAction = session.RequestClose
            };
            lock (_sessionSync) _sessions.Add(active);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            Status?.Invoke(this, $"{clientName} connected from {address}");

            try
            {
                await session.RunAsync();
            }
            finally
            {
                lock (_sessionSync) _sessions.Remove(active);
                SessionsChanged?.Invoke(this, EventArgs.Empty);
                AuditLog.Write("session.close", $"{clientName} from {address}", address);
                if (AppState.I.S.RotateTempAfterSession && AppState.I.S.AuthMode != "security")
                {
                    AppState.I.S.TempPassword = AppState.GeneratePassword();
                    AppState.I.Save();
                }
            }
        }
        catch (Exception ex)
        {
            if (ex is not EndOfStreamException && ex is not IOException && ex is not OperationCanceledException)
                AuditLog.Write("session.error", ex.GetType().Name + ": " + ex.Message, address);
        }
    }

    private static Task SendAuthResult(Stream s, bool ok, string message, CancellationToken ct) =>
        Frames.SendAsync(s, MsgType.AuthResult, Buf.Build(w => { w.Write(ok); w.Write(message); }), ct);

    private static bool VerifyPassword(string password)
    {
        var s = AppState.I.S;
        bool tempOk = !string.IsNullOrEmpty(s.TempPassword) &&
                      string.Equals(password.Trim(), s.TempPassword, StringComparison.OrdinalIgnoreCase);
        bool secOk = s.HasSecurityPassword && PasswordHasher.Verify(password, s.SecurityPasswordSalt, s.SecurityPasswordHash);
        return s.AuthMode switch
        {
            "security" => secOk,
            "either" => secOk || tempOk,
            _ => tempOk
        };
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LogonUser(string user, string domain, string password,
        int logonType, int logonProvider, out IntPtr token);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    private static bool VerifyWindowsLogon(string password)
    {
        try
        {
            bool ok = LogonUser(Environment.UserName, Environment.UserDomainName, password, 2, 0, out var token);
            if (token != IntPtr.Zero) CloseHandle(token);
            return ok;
        }
        catch { return false; }
    }

    public void Dispose() => Stop();
}

internal sealed class HostSession
{
    private readonly HostService _host;
    private readonly Stream _stream;
    private readonly CancellationToken _outer;
    private readonly string _clientName;
    private readonly string _address;
    private readonly string _id;
    private readonly bool _allowControl;
    private readonly CancellationTokenSource _cts;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private int _monitor = 0;
    private int _maxWidth;
    private int _fps;
    private int _jpegQuality;
    private DateTime _lastSent = DateTime.MinValue;
    private string _lastClipboard = "";
    private bool _applyingRemoteClipboard;
    private long _bytesSent;
    private int _frameCount;

    public HostSession(HostService host, Stream stream, CancellationToken outer,
        string clientName, string address, string id, bool allowControl)
    {
        _host = host;
        _stream = stream;
        _outer = outer;
        _clientName = clientName;
        _address = address;
        _id = id;
        _allowControl = allowControl;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var s = AppState.I.S;
        _maxWidth = s.MaxWidth;
        _fps = s.MaxFps;
        _jpegQuality = s.JpegQuality;
    }

    public void RequestClose()
    {
        try { _cts.Cancel(); } catch { }
    }

    public async Task RunAsync()
    {
        var ct = _cts.Token;
        var monitors = ScreenCapture.GetMonitors();
        await Send(MsgType.Monitors, Encoding.UTF8.GetBytes(JsonSerializer.Serialize(monitors)), ct);
        await SendQuality(ct);

        var capture = _allowControl ? Task.Run(() => CaptureLoopAsync(ct), ct) : Task.CompletedTask;
        var clipboard = AppState.I.S.ClipboardSync ? Task.Run(() => ClipboardLoopAsync(ct), ct) : Task.CompletedTask;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var p = await Frames.ReadAsync(_stream, ct);
                switch (p.Type)
                {
                    case MsgType.Mouse: HandleMouse(p.Payload); break;
                    case MsgType.Wheel:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                            InputInjector.Wheel(r.ReadInt32(), r.ReadBoolean());
                        break;
                    case MsgType.Key: HandleKey(p.Payload); break;
                    case MsgType.SelectMonitor:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                            _monitor = Math.Max(0, r.ReadInt32());
                        break;
                    case MsgType.Quality:
                        using (var r = new BinaryReader(new MemoryStream(p.Payload)))
                        {
                            _maxWidth = Math.Clamp(r.ReadInt32(), 320, 7680);
                            _fps = Math.Clamp(r.ReadInt32(), 1, 60);
                            _jpegQuality = Math.Clamp(r.ReadInt32(), 20, 95);
                        }
                        break;
                    case MsgType.RequestKey: _lastSent = DateTime.MinValue; break;
                    case MsgType.Clipboard: ApplyClipboard(Frames.ReadText(p.Payload)); break;
                    case MsgType.FileListReq: _ = HandleFileListAsync(p.Payload, ct); break;
                    case MsgType.FileGetReq: _ = HandleFileGetAsync(p.Payload, ct); break;
                    case MsgType.FilePutReq: _ = HandleFilePutAsync(p.Payload, ct); break;
                    case MsgType.FileChunk: break; // inbound chunks handled by put task
                    case MsgType.FileEnd: break;
                    case MsgType.Ping: await Send(MsgType.Pong, Array.Empty<byte>(), ct); break;
                    case MsgType.Disconnect: _cts.Cancel(); break;
                }
            }
        }
        catch (Exception ex)
        {
            if (ex is not EndOfStreamException && ex is not IOException && ex is not OperationCanceledException)
                AuditLog.Write("session.stream", ex.GetType().Name + ": " + ex.Message, _address);
        }
        finally
        {
            _cts.Cancel();
            try { await Task.WhenAll(capture, clipboard); } catch { }
            try
            {
                using var timeout = new CancellationTokenSource(500);
                await Frames.SendAsync(_stream, MsgType.Disconnect,
                    Encoding.UTF8.GetBytes("The remote device ended the session."), timeout.Token);
            }
            catch { }
        }
    }

    private void HandleMouse(byte[] payload)
    {
        if (!_allowControl) return;
        try
        {
            using var r = new BinaryReader(new MemoryStream(payload));
            byte kind = r.ReadByte();
            int nx = r.ReadInt32();
            int ny = r.ReadInt32();
            int data = r.ReadInt32();

            if (kind == 7 || kind == 8) { InputInjector.Wheel(data, kind == 8); return; }

            if (kind == 0)
            {
                var monitors = ScreenCapture.GetMonitors();
                if (_monitor < 0 || _monitor >= monitors.Count) _monitor = 0;
                var m = monitors[_monitor];
                int px = m.X + (int)(nx / 10000.0 * m.Width);
                int py = m.Y + (int)(ny / 10000.0 * m.Height);
                InputInjector.MoveTo(px, py);
                return;
            }

            var button = kind switch { 3 or 4 => "right", 5 or 6 => "middle", _ => "left" };
            InputInjector.MouseButton(button, kind is 1 or 3 or 5);
        }
        catch { }
    }

    private void HandleKey(byte[] payload)
    {
        if (!_allowControl) return;
        try
        {
            using var r = new BinaryReader(new MemoryStream(payload));
            int vk = r.ReadInt32();
            bool down = r.ReadBoolean();
            InputInjector.Key(vk, down);
        }
        catch { }
    }

    private async Task SendQuality(CancellationToken ct)
    {
        await Send(MsgType.Quality, Buf.Build(w =>
        {
            w.Write(_maxWidth); w.Write(_fps); w.Write(_jpegQuality);
        }), ct);
    }

    private async Task CaptureLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var started = DateTime.UtcNow;
            try
            {
                int fps = Math.Max(1, _fps);
                var interval = TimeSpan.FromMilliseconds(1000.0 / fps);
                if (DateTime.UtcNow - _lastSent >= interval)
                {
                    if (await _sendLock.WaitAsync(0, ct))
                    {
                        try
                        {
                            var jpeg = ScreenCapture.CaptureJpeg(_monitor, _maxWidth, _jpegQuality, true, out int w, out int h);
                            if (jpeg != null)
                            {
                                var payload = new byte[12 + jpeg.Length];
                                BitConverter.TryWriteBytes(payload.AsSpan(0, 4), w);
                                BitConverter.TryWriteBytes(payload.AsSpan(4, 4), h);
                                BitConverter.TryWriteBytes(payload.AsSpan(8, 4), _monitor);
                                Buffer.BlockCopy(jpeg, 0, payload, 12, jpeg.Length);
                                await Frames.SendAsync(_stream, MsgType.Frame, payload, ct);
                                _lastSent = DateTime.UtcNow;
                                _bytesSent += jpeg.Length;
                                _frameCount++;
                            }
                        }
                        finally { _sendLock.Release(); }
                    }
                }
                var elapsed = DateTime.UtcNow - started;
                var wait = interval - elapsed;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            }
            catch (OperationCanceledException) { break; }
            catch { await Task.Delay(50, ct); }
        }
    }

    private async Task ClipboardLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!_applyingRemoteClipboard)
                {
                    string text = GetLocalClipboard();
                    if (!string.IsNullOrEmpty(text) && text != _lastClipboard)
                    {
                        _lastClipboard = text;
                        await Send(MsgType.Clipboard, Encoding.UTF8.GetBytes(text), ct);
                    }
                }
            }
            catch { }
            try { await Task.Delay(600, ct); } catch { break; }
        }
    }

    private static string GetLocalClipboard()
    {
        try
        {
            var app = Application.Current;
            if (app == null) return "";
            return app.Dispatcher.Invoke(() => Clipboard.ContainsText() ? Clipboard.GetText() : "");
        }
        catch { return ""; }
    }

    private void ApplyClipboard(string text)
    {
        if (!AppState.I.S.ClipboardSync) return;
        try
        {
            _lastClipboard = text;
            _applyingRemoteClipboard = true;
            var app = Application.Current;
            app?.Dispatcher.Invoke(() => { try { Clipboard.SetText(text); } catch { } });
            _lastClipboard = text;
        }
        catch { }
        finally
        {
            Task.Delay(120).ContinueWith(_ => _applyingRemoteClipboard = false);
        }
    }

    private async Task Send(byte type, byte[] payload, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct);
        try { await Frames.SendAsync(_stream, type, payload, ct); }
        finally { _sendLock.Release(); }
    }

    // ---------- File transfer ----------

    private async Task HandleFileListAsync(byte[] payload, CancellationToken ct)
    {
        string path = Frames.ReadText(payload);
        try
        {
            var entries = new List<object>();
            string resolved;
            if (string.IsNullOrWhiteSpace(path))
            {
                resolved = "";
                foreach (var drive in DriveInfo.GetDrives())
                {
                    if (!drive.IsReady) continue;
                    entries.Add(new { name = drive.Name.TrimEnd('\\'), dir = true, size = 0L, modified = 0L, path = drive.Name });
                }
            }
            else
            {
                resolved = Path.GetFullPath(path);
                var di = new DirectoryInfo(resolved);
                foreach (var d in di.GetDirectories())
                {
                    try { entries.Add(new { name = d.Name, dir = true, size = 0L, modified = d.LastWriteTimeUtc.Ticks, path = d.FullName }); }
                    catch { }
                }
                foreach (var f in di.GetFiles())
                {
                    try { entries.Add(new { name = f.Name, dir = false, size = f.Length, modified = f.LastWriteTimeUtc.Ticks, path = f.FullName }); }
                    catch { }
                }
            }

            var response = Buf.Build(w =>
            {
                w.Write(resolved);
                w.Write(JsonSerializer.Serialize(entries));
            });
            await Send(MsgType.FileListRes, response, ct);
        }
        catch (Exception ex)
        {
            await Send(MsgType.FileErr, Buf.Build(w => { w.Write(-1); w.Write(ex.Message); }), ct);
        }
    }

    private async Task HandleFileGetAsync(byte[] payload, CancellationToken ct)
    {
        int tid; string path;
        using (var r = new BinaryReader(new MemoryStream(payload))) { tid = r.ReadInt32(); path = r.ReadString(); }
        FileStream? fs = null;
        try
        {
            var fi = new FileInfo(path);
            if (!fi.Exists) throw new FileNotFoundException("File not found");
            fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024, true);

            await Send(MsgType.FileGetRes, Buf.Build(w =>
            {
                w.Write(tid); w.Write(true); w.Write(fi.Length); w.Write(fi.Name);
            }), ct);

            var buffer = new byte[64 * 1024];
            int read;
            while ((read = await fs.ReadAsync(buffer, ct)) > 0)
            {
                var chunk = new byte[4 + read];
                BitConverter.TryWriteBytes(chunk.AsSpan(0, 4), tid);
                Buffer.BlockCopy(buffer, 0, chunk, 4, read);
                await Send(MsgType.FileChunk, chunk, ct);
            }
            await Send(MsgType.FileEnd, Buf.Build(w => { w.Write(tid); w.Write(true); w.Write(""); }), ct);
        }
        catch (Exception ex)
        {
            await Send(MsgType.FileEnd, Buf.Build(w => { w.Write(tid); w.Write(false); w.Write(ex.Message); }), ct);
        }
        finally { fs?.Dispose(); }
    }

    private async Task HandleFilePutAsync(byte[] payload, CancellationToken ct)
    {
        int tid; string path; long size;
        using (var r = new BinaryReader(new MemoryStream(payload)))
        {
            tid = r.ReadInt32(); path = r.ReadString(); size = r.ReadInt64();
        }
        try
        {
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full) ?? ".");
            using var fs = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024, true);
            await Send(MsgType.FilePutRes, Buf.Build(w => { w.Write(tid); w.Write(true); w.Write(""); }), ct);

            long written = 0;
            while (written < size && !ct.IsCancellationRequested)
            {
                var p = await Frames.ReadAsync(_stream, ct);
                if (p.Type == MsgType.FileEnd)
                {
                    using var er = new BinaryReader(new MemoryStream(p.Payload));
                    if (er.ReadInt32() == tid) break;
                    continue;
                }
                if (p.Type != MsgType.FileChunk) continue;
                using var r = new BinaryReader(new MemoryStream(p.Payload));
                if (r.ReadInt32() != tid) continue;
                var data = r.ReadBytes(p.Payload.Length - 4);
                await fs.WriteAsync(data, ct);
                written += data.Length;
            }
            await fs.FlushAsync(ct);
            await Send(MsgType.FileEnd, Buf.Build(w => { w.Write(tid); w.Write(true); w.Write(written.ToString()); }), ct);
        }
        catch (Exception ex)
        {
            await Send(MsgType.FileErr, Buf.Build(w => { w.Write(tid); w.Write(ex.Message); }), ct);
        }
    }
}
