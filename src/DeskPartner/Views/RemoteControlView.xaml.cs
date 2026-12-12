using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskPartner.Services;

namespace DeskPartner.Views;

public partial class RemoteControlView : UserControl
{
    private bool _showPassword = true;

    public RemoteControlView()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
        AppState.I.Changed += (_, _) => Dispatcher.InvokeAsync(Refresh);
        App.Host.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(RefreshStatus);
        App.Host.Status += (_, _) => Dispatcher.InvokeAsync(RefreshStatus);
        ConnectInput.TextChanged += (_, _) => UpdatePlaceholder();
        ConnectInput.KeyDown += ConnectInput_KeyDown;
        VersionGate.UpdateAvailable += m => Dispatcher.InvokeAsync(() => ShowUpdate(m));
        UpdatePlaceholder();
        if (VersionGate.Last is { } cached && VersionGate.IsNewer(cached.Latest))
            ShowUpdate(cached);
    }

    private void ShowUpdate(VersionManifest m)
    {
        if (VersionGate.IsLocked || !VersionGate.IsNewer(m.Latest))
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
            return;
        }
        UpdateTitle.Text = "DeskPartner " + m.Latest + " is available";
        UpdateSub.Text = string.IsNullOrWhiteSpace(m.Message)
            ? "Install the new release to stay current. Your device ID and settings are kept."
            : m.Message;
        UpdateBanner.Visibility = Visibility.Visible;
    }

    private void UpdateDownload_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(VersionGate.DownloadUrl)
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MainWindow.Toast("Could not open the download page: " + ex.Message);
        }
    }

    private void Refresh()
    {
        var s = AppState.I.S;
        DeviceIdValue.Text = AppState.FormatId(s.DeviceId);
        PwdValue.Text = _showPassword ? SpaceOut(s.TempPassword) : new string('·', 8);
        PwdSwitch.IsChecked = s.AuthMode != "security";
        VerifySysCheck.IsChecked = s.VerifySystemPassword;
        BannerSub.Text = "Share ID " + AppState.FormatId(s.DeviceId) + " and your temporary password";
        RefreshStatus();
    }

    private static string SpaceOut(string pwd)
    {
        if (string.IsNullOrEmpty(pwd)) return pwd;
        return string.Join(" ", pwd.ToCharArray());
    }

    private void RefreshStatus()
    {
        var sessions = App.Host.Sessions.Count;
        if (sessions > 0)
        {
            ReadyText.Text = sessions == 1
                ? "1 active session — " + App.Host.Sessions[0].ClientName
                : sessions + " active sessions";
            ReadyDot.Fill = (Brush)FindResource("Accent");
        }
        else if (App.Host.IsRunning)
        {
            ReadyText.Text = "Ready to connect (E2E encryption active)";
            ReadyDot.Fill = (Brush)FindResource("Green");
        }
        else
        {
            ReadyText.Text = "Listener stopped — check Settings › Network";
            ReadyDot.Fill = (Brush)FindResource("Amber");
        }
    }

    private void UpdatePlaceholder()
    {
        ConnectPlaceholder.Visibility = string.IsNullOrEmpty(ConnectInput.Text) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void CopyId_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(AppState.I.S.DeviceId);
            MainWindow.Toast("Device ID copied to clipboard");
        }
        catch { }
    }

    private void TogglePwd_Click(object sender, RoutedEventArgs e)
    {
        _showPassword = !_showPassword;
        PwdValue.Text = _showPassword ? SpaceOut(AppState.I.S.TempPassword) : new string('·', 8);
        PwdEye.Content = _showPassword ? "\uE890" : "\uE7B3";
    }

    private void RegenPwd_Click(object sender, RoutedEventArgs e)
    {
        if (AppState.I.S.AuthMode == "security")
        {
            MainWindow.Toast("Temporary password is disabled in Security settings");
            return;
        }
        AppState.I.S.TempPassword = AppState.GeneratePassword();
        AppState.I.Save();
        _showPassword = true;
        PwdValue.Text = SpaceOut(AppState.I.S.TempPassword);
        MainWindow.Toast("New temporary password generated");
        AuditLog.Write("password.rotate", "manual rotation");
    }

    private void PwdSwitch_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        var s = AppState.I.S;
        if (PwdSwitch.IsChecked == true)
        {
            s.AuthMode = s.HasSecurityPassword ? "either" : "temp";
            AppState.I.Save();
            MainWindow.Toast(s.HasSecurityPassword ? "Temporary and security passwords accepted" : "Temporary password enabled");
        }
        else
        {
            if (!s.HasSecurityPassword)
            {
                MainWindow.Toast("Set a security password first (Settings › Security)");
                PwdSwitch.IsChecked = true;
                return;
            }
            s.AuthMode = "security";
            AppState.I.Save();
            MainWindow.Toast("Temporary password disabled");
        }
    }

    private void VerifySys_Click(object sender, RoutedEventArgs e)
    {
        AppState.I.S.VerifySystemPassword = VerifySysCheck.IsChecked == true;
        AppState.I.Save();
        if (AppState.I.S.VerifySystemPassword)
            MainWindow.Toast("Windows account password will also be required");
    }

    private void Star_Click(object sender, RoutedEventArgs e)
    {
        var input = ConnectInput.Text.Trim().Replace(" ", "");
        if (string.IsNullOrEmpty(input)) { MainWindow.Toast("Enter a device ID first"); return; }
        var rec = AppState.I.GetOrAdd(input);
        rec.Pinned = !rec.Pinned;
        AppState.I.Save();
        MainWindow.Toast(rec.Pinned ? "Device saved" : "Device unpinned");
    }

    private void Recent_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var recents = AppState.I.Data.RecentIds
            .Select(id => AppState.I.Data.Devices.FirstOrDefault(d => d.Id == id))
            .Where(d => d != null).Cast<DeviceRecord>().ToList();
        if (recents.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "No recent devices yet", IsEnabled = false });
        }
        else
        {
            foreach (var d in recents)
            {
                var item = new MenuItem { Header = AppState.FormatId(d.Id) + "  " + d.Name };
                item.Click += (_, _) => { ConnectInput.Text = d.Id; ConnectInput.Focus(); };
                menu.Items.Add(item);
            }
        }
        menu.PlacementTarget = RecentBtn;
        menu.IsOpen = true;
    }

    private void ConnectInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Connect_Click(sender, e);
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        var raw = ConnectInput.Text.Trim().Replace(" ", "").Replace("\u00A0", "");
        if (string.IsNullOrEmpty(raw)) { MainWindow.Toast("Please enter device ID"); ConnectInput.Focus(); return; }

        string host;
        int port = AppState.I.S.Port;
        string? fingerprint = null;
        string? deviceId = null;
        string displayName = raw;

        if (raw.Contains(':'))
        {
            var parts = raw.Split(':');
            host = parts[0];
            if (!int.TryParse(parts[1], out port)) { MainWindow.Toast("Invalid port number"); return; }
        }
        else if (raw.Length == 9 && raw.All(char.IsDigit))
        {
            deviceId = raw;
            var peer = App.Host.Discovery.Peers.FirstOrDefault(p => p.Id == raw);
            if (peer != null) { host = peer.Address; port = peer.Port; fingerprint = peer.Thumbprint; displayName = peer.Name; }
            else if (RelayTransport.IsConfigured)
            {
                host = "";
                port = 0;
                displayName = "Device " + AppState.FormatId(raw);
            }
            else
            {
                var rec = AppState.I.Data.Devices.FirstOrDefault(d => d.Id == raw && !string.IsNullOrEmpty(d.Address));
                if (rec == null)
                {
                    MainWindow.Toast("Device not found on your network — enter its IP address instead");
                    return;
                }
                host = rec.Address; port = rec.Port; displayName = rec.Name;
            }
        }
        else
        {
            host = raw;
        }

        if (deviceId == AppState.I.S.DeviceId)
        {
            MainWindow.Toast("That is this device");
            return;
        }

        bool wantsControl = ModeControl.IsChecked == true;
        if (deviceId != null) AppState.I.TouchRecent(deviceId);

        ConnectFlow.Start(host, port, fingerprint, deviceId, displayName, wantsControl, Window.GetWindow(this),
            relayId: deviceId != null && string.IsNullOrEmpty(host) ? deviceId : null);
    }
}
