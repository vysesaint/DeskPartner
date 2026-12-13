using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskPartner.Services;
using Microsoft.Win32;

namespace DeskPartner.Views;

public partial class SessionWindow : Window
{
    private readonly ViewerClient _client = new();
    private readonly string _host;
    private readonly int _port;
    private readonly string _password;
    private readonly bool _control;
    private readonly string? _fingerprint;
    private readonly string? _deviceId;
    private readonly string? _relayId;
    private readonly string _displayName;

    private bool _connected;
    private bool _fullscreen;
    private bool _wasMaximized;
    private int _frameW;
    private int _frameH;
    private long _frames;
    private DateTime _fpsStamp = DateTime.UtcNow;
    private int _fps;
    private long _bytesSince;
    private DateTime _trafficStamp = DateTime.UtcNow;
    private int _kbps;
    private long _applied;
    private long _decodeMs;
    private long _applyMs;
    private long _ageSum;
    private long _ageN;
    private DateTime _lastMove = DateTime.MinValue;
    private int _lastNx = -1, _lastNy = -1;
    private readonly HashSet<int> _pressedKeys = new();
    private readonly DispatcherTimer _clipTimer;
    private readonly DispatcherTimer _statsTimer;
    private string _lastClip = "";
    private bool _applyingRemoteClip;
    private string _remotePath = "";
    private List<FileEntry> _entries = new();
    private DispatcherTimer? _slowHint;

    public SessionWindow(string host, int port, string password, bool wantsControl,
        string? fingerprint, string? deviceId, string displayName, string? relayId = null)
    {
        InitializeComponent();
        _host = host;
        _port = port;
        _password = password;
        _control = wantsControl;
        _fingerprint = fingerprint;
        _deviceId = deviceId;
        _relayId = relayId;
        _displayName = displayName;

        DeviceNameText.Text = displayName;
        Title = "DeskPartner — " + displayName;
        QualityCombo.Items.Add("Smooth");
        QualityCombo.Items.Add("Balanced");
        QualityCombo.Items.Add("High");
        QualityCombo.SelectedIndex = AppState.I.S.QualityPreset switch
        {
            "smooth" => 0,
            "high" => 2,
            _ => 1
        };
        ClipToggle.IsChecked = AppState.I.S.ClipboardSync;
        FilePanel.Visibility = _control ? Visibility.Collapsed : Visibility.Visible;
        FilesOnlyHint.Visibility = _control ? Visibility.Collapsed : Visibility.Visible;
        if (!_control)
        {
            StreamControls.Visibility = Visibility.Collapsed;
            FilesBtn.Visibility = Visibility.Collapsed;
            ShotBtn.Visibility = Visibility.Collapsed;
            FullBtn.Visibility = Visibility.Collapsed;
            TopBar.Background = (Brush)new BrushConverter().ConvertFromString("#F5F8FDFF")!;
        }

        _client.FrameReceived += OnFrame;
        _client.PatchReceived += OnPatch;
        _client.MonitorsReceived += OnMonitors;
        _client.ClipboardReceived += OnRemoteClipboard;
        _client.FileListReceived += OnFileList;
        _client.TransferProgress += OnTransferProgress;
        _client.TransferCompleted += OnTransferCompleted;
        _client.Disconnected += OnDisconnected;

        _clipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _clipTimer.Tick += (_, _) => SyncLocalClipboard();

        // Keep the stats pill live even when the screen is static and no
        // patches are flowing.
        _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _statsTimer.Tick += (_, _) => UpdateStatus();
        _statsTimer.Start();

        Loaded += async (_, _) => await ConnectAsync();
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += OnPreviewKeyUp;
        Deactivated += (_, _) => ReleaseKeys();
        Closing += (_, _) => { _clipTimer.Stop(); _statsTimer.Stop(); ReleaseKeys(); _closing = true; try { _client.Dispose(); } catch { } };
        _renderTask = Task.Run(RenderLoopAsync);
    }

    private async Task ConnectAsync()
    {
        OverlayTitle.Text = "Connecting…";
        OverlaySub.Text = string.IsNullOrEmpty(_relayId)
            ? "Opening an encrypted channel to " + _host
            : "Opening an encrypted relay channel…";
        OverlayBar.Visibility = Visibility.Visible;
        OverlayCloseBtn.Visibility = Visibility.Collapsed;

        _slowHint = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1800) };
        _slowHint.Tick += (_, _) =>
        {
            _slowHint!.Stop();
            if (!_connected) OverlaySub.Text = "Waiting for approval on the remote device if required…";
        };
        _slowHint.Start();

        try
        {
            await _client.ConnectAsync(_host, _port, _fingerprint ?? "", _password, _control, CancellationToken.None, _relayId);
            _connected = true;
            if (_deviceId != null && !string.IsNullOrEmpty(_client.HostThumbprint))
            {
                var rec = AppState.I.GetOrAdd(_deviceId, _displayName);
                if (!string.Equals(rec.Thumbprint, _client.HostThumbprint, StringComparison.OrdinalIgnoreCase))
                {
                    rec.Thumbprint = _client.HostThumbprint;
                    AppState.I.Save();
                }
            }
            _slowHint?.Stop();
            Overlay.Visibility = Visibility.Collapsed;
            StatusPill.Visibility = Visibility.Visible;
            ConnDot.Fill = (Brush)FindResource("Green");
            ConnStateText.Text = "Connected · E2E";
            DeviceNameText.Text = _displayName;
            _clipTimer.Start();
            ApplyQuality();
            _client.RequestKeyFrame();
            if (!_control)
                RefreshFiles(string.Empty);
            if (AppState.I.S.PlaySoundOnConnect)
            {
                try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
            }
            if (!_control)
            {
                Overlay.Visibility = Visibility.Collapsed;
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            Fail("Access denied", ex.Message);
        }
        catch (Exception ex)
        {
            Fail("Could not connect", Describe(ex));
        }
    }

    private static string Describe(Exception ex)
    {
        var msg = ex.Message;
        if (ex.InnerException != null) msg += " — " + ex.InnerException.Message;
        return msg + "\n\nCheck the address and port, that DeskPartner is running on the other device, and that the password is current.";
    }

    private void Fail(string title, string message)
    {
        _slowHint?.Stop();
        Overlay.Visibility = Visibility.Visible;
        OverlayTitle.Text = title;
        OverlaySub.Text = message;
        OverlayBar.Visibility = Visibility.Collapsed;
        OverlayCloseBtn.Visibility = Visibility.Visible;
        ConnDot.Fill = Brushes.IndianRed;
        ConnStateText.Text = "Not connected";
        StatusPill.Visibility = Visibility.Collapsed;
        AuditLog.Write("session.failed", title + ": " + message.Replace("\n", " "));
    }

    private void OnFrame(byte[] jpeg, int w, int h, int monitor)
    {
        Interlocked.Increment(ref _frames);
        Interlocked.Add(ref _bytesSince, jpeg.Length);
        _jobs.Enqueue(new FrameJob(jpeg, 0, 0, true, w, h, DateTime.UtcNow));
        _jobSignal.Release();
    }

    private void OnPatch(byte[] jpeg, int fw, int fh, int x, int y)
    {
        Interlocked.Increment(ref _frames);
        Interlocked.Add(ref _bytesSince, jpeg.Length);
        _jobs.Enqueue(new FrameJob(jpeg, x, y, false, fw, fh, DateTime.UtcNow));
        _jobSignal.Release();
    }

    private readonly record struct FrameJob(byte[] Jpeg, int X, int Y, bool Full, int W, int H, DateTime At);

    private readonly System.Collections.Concurrent.ConcurrentQueue<FrameJob> _jobs = new();
    private readonly SemaphoreSlim _jobSignal = new(0);
    private WriteableBitmap? _bitmap;
    private volatile bool _closing;
    private Task? _renderTask;

    // One decoder, in arrival order: patches must be applied in sequence or
    // the composited image shows stale rectangles.
    private async Task RenderLoopAsync()
    {
        while (!_closing)
        {
            try { await _jobSignal.WaitAsync(); } catch { return; }
            while (_jobs.TryDequeue(out var job))
            {
                try
                {
                    var decWatch = Stopwatch.StartNew();
                    if (!TryDecode(job.Jpeg, out var px, out int pw, out int ph)) continue;
                    Interlocked.Add(ref _decodeMs, decWatch.ElapsedMilliseconds);
                    await Dispatcher.InvokeAsync(() => ApplyFrame(job, px, pw, ph));
                }
                catch { }
            }
        }
    }

    private static bool TryDecode(byte[] jpeg, out byte[] pixels, out int w, out int h)
    {
        pixels = Array.Empty<byte>();
        w = h = 0;
        try
        {
            using var ms = new MemoryStream(jpeg, false);
            using var bmp = new System.Drawing.Bitmap(ms);
            w = bmp.Width;
            h = bmp.Height;
            var data = bmp.LockBits(new System.Drawing.Rectangle(0, 0, w, h),
                System.Drawing.Imaging.ImageLockMode.ReadOnly,
                System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                int stride = w * 3;
                pixels = new byte[stride * h];
                if (data.Stride == stride)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
                }
                else
                {
                    for (int y = 0; y < h; y++)
                        System.Runtime.InteropServices.Marshal.Copy(
                            data.Scan0 + y * data.Stride, pixels, y * stride, stride);
                }
            }
            finally { bmp.UnlockBits(data); }
            return true;
        }
        catch { return false; }
    }

    private void ApplyFrame(FrameJob job, byte[] pixels, int pw, int ph)
    {
        var applyWatch = Stopwatch.StartNew();
        try
        {
            if (job.Full)
            {
                EnsureBitmap(pw, ph);
                if (_bitmap != null)
                    _bitmap.WritePixels(new Int32Rect(0, 0, pw, ph), pixels, pw * 3, 0);
                _frameW = pw;
                _frameH = ph;
                return;
            }

            if (_bitmap == null || _frameW != job.W || _frameH != job.H)
            {
                _client.RequestKeyFrame();
                return;
            }

            int x = Math.Clamp(job.X, 0, _frameW - 1);
            int y = Math.Clamp(job.Y, 0, _frameH - 1);
            int cw = Math.Min(pw, _frameW - x);
            int ch = Math.Min(ph, _frameH - y);
            if (cw <= 0 || ch <= 0) return;
            _bitmap.WritePixels(new Int32Rect(x, y, cw, ch), pixels, pw * 3, 0);
        }
        catch { }
        finally
        {
            Interlocked.Increment(ref _applied);
            Interlocked.Add(ref _applyMs, applyWatch.ElapsedMilliseconds);
            Interlocked.Add(ref _ageSum, (long)(DateTime.UtcNow - job.At).TotalMilliseconds);
            Interlocked.Increment(ref _ageN);
        }
    }

    private void EnsureBitmap(int w, int h)
    {
        if (_bitmap != null && _frameW == w && _frameH == h) return;
        _bitmap = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr24, null);
        ScreenImage.Source = _bitmap;
    }

    private void UpdateStatus()
    {
        var now = DateTime.UtcNow;
        if ((now - _fpsStamp).TotalSeconds >= 0.9)
        {
            _fps = (int)(_frames / (now - _fpsStamp).TotalSeconds);
            _frames = 0;
            _fpsStamp = now;
            _kbps = (int)(_bytesSince / 1024.0 / Math.Max(0.5, (now - _trafficStamp).TotalSeconds));
            _bytesSince = 0;
            _trafficStamp = now;

            if (Diag.Enabled)
            {
                long applied = Interlocked.Exchange(ref _applied, 0);
                long dec = Interlocked.Exchange(ref _decodeMs, 0);
                long app = Interlocked.Exchange(ref _applyMs, 0);
                long age = Interlocked.Exchange(ref _ageSum, 0);
                long ageN = Interlocked.Exchange(ref _ageN, 0);
                Diag.Note("vdiag",
                    $"recv={_fps} applied={applied} q={_jobs.Count} dec={dec}ms apply={app}ms age={(ageN > 0 ? age / ageN : 0)}ms kb={_kbps}");
            }
        }
        if (_frameW > 0)
        {
            var rate = _fps > 0 ? $"{_fps} fps" : "idle";
            StatusText.Text = $"{rate} · {_frameW}×{_frameH} · {_kbps} KB/s · TLS";
        }
    }

    private void OnMonitors(List<MonitorInfo> monitors)
    {
        Dispatcher.InvokeAsync(() =>
        {
            MonitorCombo.Items.Clear();
            foreach (var m in monitors)
                MonitorCombo.Items.Add(new ComboBoxItem { Content = m.Label, Tag = m.Index });
            if (MonitorCombo.Items.Count > 0) MonitorCombo.SelectedIndex = 0;
        });
    }

    private void ApplyQuality()
    {
        var s = AppState.I.S;
        int w = s.MaxWidth, fps = s.MaxFps, q = s.JpegQuality;
        if (QualityCombo.SelectedIndex == 0) { w = 1280; fps = 30; q = 55; }
        else if (QualityCombo.SelectedIndex == 2) { w = 1920; fps = 60; q = 80; }
        else { w = 1600; fps = 45; q = 70; }
        _client.SetQuality(w, fps, q);
    }

    private void Quality_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_connected) return;
        ApplyQuality();
    }

    private void Monitor_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_connected || MonitorCombo.SelectedItem is not ComboBoxItem item) return;
        if (item.Tag is int idx) { _client.SelectMonitor(idx); _client.RequestKeyFrame(); }
    }

    // ---------------- input ----------------

    private bool ShouldForwardInput()
    {
        if (!_connected || !_control) return false;
        if (Keyboard.FocusedElement is TextBox || Keyboard.FocusedElement is ComboBox) return false;
        return true;
    }

    private (int nx, int ny) Normalize(Point p)
    {
        double iw = ScreenImage.ActualWidth, ih = ScreenImage.ActualHeight;
        if (iw <= 0 || ih <= 0 || _frameW <= 0 || _frameH <= 0) return (-1, -1);
        double scale = Math.Min(iw / _frameW, ih / _frameH);
        double dw = _frameW * scale, dh = _frameH * scale;
        double ox = (iw - dw) / 2, oy = (ih - dh) / 2;
        double rx = (p.X - ox) / dw, ry = (p.Y - oy) / dh;
        if (rx < 0 || rx > 1 || ry < 0 || ry > 1) return (-1, -1);
        return ((int)(rx * 10000), (int)(ry * 10000));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!ShouldForwardInput()) return;
        var (nx, ny) = Normalize(e.GetPosition(ScreenImage));
        if (nx < 0) return;
        if (nx == _lastNx && ny == _lastNy) return;
        var now = DateTime.UtcNow;
        if ((now - _lastMove).TotalMilliseconds < 12) return;
        _lastMove = now;
        _lastNx = nx; _lastNy = ny;
        _client.SendMouseMove(nx, ny);
    }

    private void ScreenImage_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!ShouldForwardInput()) return;
        ScreenImage.CaptureMouse();
        ScreenImage.Focus();
        int kind = e.ChangedButton switch { MouseButton.Right => 3, MouseButton.Middle => 5, _ => 1 };
        _client.SendMouseButton(kind);
        e.Handled = true;
    }

    private void ScreenImage_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_connected || !_control) return;
        ScreenImage.ReleaseMouseCapture();
        int kind = e.ChangedButton switch { MouseButton.Right => 4, MouseButton.Middle => 6, _ => 2 };
        _client.SendMouseButton(kind);
        e.Handled = true;
    }

    private void ScreenImage_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!ShouldForwardInput()) return;
        _client.SendWheel(e.Delta);
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat && e.Key != Key.LeftShift && e.Key != Key.RightShift) { }

        if (e.Key == Key.F11) { ToggleFullscreen(); e.Handled = true; return; }
        if (e.Key == Key.Escape && _fullscreen) { ToggleFullscreen(); e.Handled = true; return; }
        if (e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ToggleFiles();
            e.Handled = true;
            return;
        }
        if (!ShouldForwardInput()) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;
        if (_pressedKeys.Add(vk)) _client.SendKey(vk, true);
        e.Handled = true;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!_connected || !_control) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        int vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) return;
        if (_pressedKeys.Remove(vk)) _client.SendKey(vk, false);
        e.Handled = true;
    }

    private void ReleaseKeys()
    {
        foreach (var vk in _pressedKeys.ToList())
        {
            try { _client.SendKey(vk, false); } catch { }
        }
        _pressedKeys.Clear();
    }

    // ---------------- clipboard ----------------

    private void Clip_Toggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        AppState.I.S.ClipboardSync = ClipToggle.IsChecked == true;
        AppState.I.Save();
    }

    private void SyncLocalClipboard()
    {
        if (!_connected || !AppState.I.S.ClipboardSync || _applyingRemoteClip) return;
        try
        {
            string text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
            if (!string.IsNullOrEmpty(text) && text != _lastClip)
            {
                _lastClip = text;
                _client.SendClipboard(text);
            }
        }
        catch { }
    }

    private void OnRemoteClipboard(string text)
    {
        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                if (text == _lastClip) return;
                _applyingRemoteClip = true;
                Clipboard.SetText(text);
                _lastClip = text;
            }
            catch { }
            finally
            {
                Task.Delay(200).ContinueWith(_ => Dispatcher.InvokeAsync(() => _applyingRemoteClip = false));
            }
        });
    }

    // ---------------- files ----------------

    private void ToggleFiles_Click(object sender, RoutedEventArgs e) => ToggleFiles();

    private void ToggleFiles()
    {
        if (!_connected) return;
        FilePanel.Visibility = FilePanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (FilePanel.Visibility == Visibility.Visible && _entries.Count == 0)
            RefreshFiles(_remotePath);
    }

    private void CloseFiles_Click(object sender, RoutedEventArgs e) => FilePanel.Visibility = Visibility.Collapsed;

    private void RefreshFiles_Click(object sender, RoutedEventArgs e) => RefreshFiles(_remotePath);

    private void RefreshFiles(string path)
    {
        _client.RequestFileList(path);
    }

    private void OnFileList(string path, List<FileEntry> entries)
    {
        Dispatcher.InvokeAsync(() =>
        {
            _remotePath = path;
            _entries = entries.OrderByDescending(x => x.Dir).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            RemotePathBox.Text = string.IsNullOrEmpty(path) ? "This PC" : path;
            RemoteList.ItemsSource = null;
            RemoteList.ItemsSource = _entries.Select(e => new FileListItem
            {
                Name = e.Name,
                SizeText = e.SizeText,
                Dir = e.Dir,
                Path = e.Path,
                IconGlyph = e.Dir ? "\uE8B7" : "\uE8A5"
            }).ToList();
        });
    }

    private void RemoteList_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RemoteList.SelectedItem is not FileListItem item) return;
        if (item.Dir)
        {
            RefreshFiles(item.Path);
        }
        else
        {
            TransferLabel.Text = "Downloading " + item.Name + "…";
            TransferBar.Value = 0;
            _client.DownloadFile(item.Path);
        }
    }

    private void FileUp_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_remotePath)) return;
        try
        {
            var parent = Directory.GetParent(_remotePath)?.FullName ?? "";
            RefreshFiles(parent);
        }
        catch { RefreshFiles(""); }
    }

    private void RemotePath_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { RefreshFiles(RemotePathBox.Text.Trim()); e.Handled = true; }
    }

    private async void Upload_Click(object sender, RoutedEventArgs e)
    {
        if (!_connected) return;
        var dlg = new OpenFileDialog { Title = "Upload to remote device", CheckFileExists = true };
        if (dlg.ShowDialog() != true) return;
        var name = Path.GetFileName(dlg.FileName);
        string remote;
        try { remote = Path.Combine(_remotePath, name); }
        catch { remote = name; }
        TransferLabel.Text = "Uploading " + name + "…";
        TransferBar.Value = 0;
        try
        {
            await _client.UploadFileAsync(dlg.FileName, remote,
                (tid, done, total) => Dispatcher.InvokeAsync(() =>
                {
                    TransferBar.Value = total > 0 ? done * 100.0 / total : 0;
                    TransferPct.Text = total > 0 ? (done * 100 / total) + "%" : "";
                }));
            TransferLabel.Text = "Upload finished: " + name;
            TransferPct.Text = "100%";
            RefreshFiles(_remotePath);
        }
        catch (Exception ex)
        {
            TransferLabel.Text = "Upload failed";
            MainWindow.Toast("Upload failed: " + ex.Message);
        }
    }

    private void OnTransferProgress(int tid, long done, long total, string name, bool upload)
    {
        Dispatcher.InvokeAsync(() =>
        {
            TransferLabel.Text = (upload ? "Uploading " : "Downloading ") + Path.GetFileName(name) + "…";
            TransferBar.Value = total > 0 ? done * 100.0 / total : 0;
            TransferPct.Text = total > 0 ? (done * 100 / total) + "%" : "";
        });
    }

    private void OnTransferCompleted(int tid, bool ok, string pathOrMsg, string message)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (ok)
            {
                TransferLabel.Text = "Saved: " + pathOrMsg;
                TransferPct.Text = "100%";
                TransferBar.Value = 100;
                MainWindow.Toast("Transfer complete");
                if (!string.IsNullOrEmpty(_remotePath)) _client.RequestFileList(_remotePath);
            }
            else
            {
                TransferLabel.Text = "Transfer failed";
                TransferPct.Text = "";
                MainWindow.Toast("Transfer failed: " + (string.IsNullOrEmpty(message) ? pathOrMsg : message));
            }
        });
    }

    private void OpenDownloads_Click(object sender, RoutedEventArgs e)
    {
        try { Directory.CreateDirectory(AppPaths.DownDir); Process.Start("explorer.exe", AppPaths.DownDir); } catch { }
    }

    // ---------------- window ----------------

    private void Bar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { ToggleFullscreen(); return; }
        try { DragMove(); } catch { }
    }

    private void ToggleFullscreen()
    {
        if (!_fullscreen)
        {
            _wasMaximized = WindowState == WindowState.Maximized;
            _fullscreen = true;
            TopBar.Visibility = Visibility.Collapsed;
            WindowState = WindowState.Maximized;
        }
        else
        {
            _fullscreen = false;
            TopBar.Visibility = Visibility.Visible;
            WindowState = _wasMaximized ? WindowState.Maximized : WindowState.Normal;
        }
    }

    private void Fullscreen_Click(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Screenshot_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ScreenImage.Source is not BitmapSource src) return;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "DeskPartner");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(src));
            using var fs = File.Create(file);
            encoder.Save(fs);
            MainWindow.Toast("Screenshot saved: " + Path.GetFileName(file));
        }
        catch (Exception ex) { MainWindow.Toast("Screenshot failed: " + ex.Message); }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Disconnect_Click(object sender, RoutedEventArgs e) => Close();

    private void OnDisconnected(string reason)
    {
        Dispatcher.InvokeAsync(() =>
        {
            if (!_connected) return;
            _connected = false;
            _clipTimer.Stop();
            ConnDot.Fill = Brushes.IndianRed;
            ConnStateText.Text = "Disconnected";
            Fail("Session ended", reason);
            OverlayCloseBtn.Content = "Close";
        });
    }
}
