using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using DeskPartner.Services;
using Microsoft.Win32;

namespace DeskPartner.Views;

public partial class SettingsView : UserControl
{
    private bool _loading = true;

    public SettingsView()
    {
        InitializeComponent();
        _loading = true;
        LoadValues();
        _loading = false;
    }

    private void LoadValues()
    {
        var s = AppState.I.S;
        NameBox.Text = s.ProfileName;
        StartWindowsCheck.IsChecked = IsAutostartEnabled();
        VersionText.Text = "DeskPartner " + AppInfo.VersionText;
        AboutVersionText.Text = "DeskPartner " + AppInfo.VersionText + " · independent build";
        AutoUpdateCheck.IsChecked = s.AutoUpdateCheck;
        DownloadDirBox.Text = AppPaths.DownDir;
        RecordingsBox.Text = s.RecordingsDir;

        QualitySmooth.IsChecked = s.QualityPreset == "smooth";
        QualityBalanced.IsChecked = s.QualityPreset == "balanced";
        QualityHigh.IsChecked = s.QualityPreset == "high";
        FpsSlider.Value = s.MaxFps;
        QualitySlider.Value = s.JpegQuality;
        FpsValue.Text = s.MaxFps + " fps";
        JpegValue.Text = s.JpegQuality.ToString();
        foreach (ComboBoxItem item in WidthCombo.Items)
        {
            if ((string)item.Tag == s.MaxWidth.ToString()) { WidthCombo.SelectedItem = item; break; }
        }
        if (WidthCombo.SelectedItem == null) WidthCombo.SelectedIndex = 1;

        ClipboardCheck.IsChecked = s.ClipboardSync;
        SoundCheck.IsChecked = s.PlaySoundOnConnect;

        AllowAccessCheck.IsChecked = s.AllowAccess;
        ApprovalCheck.IsChecked = s.RequireApproval;
        VerifySystemCheck.IsChecked = s.VerifySystemPassword;
        AuthTemp.IsChecked = s.AuthMode == "temp";
        AuthSecurity.IsChecked = s.AuthMode == "security";
        AuthEither.IsChecked = s.AuthMode == "either";
        RotateCheck.IsChecked = s.RotateTempAfterSession;
        SavePasswordsCheck.IsChecked = s.SavePastPasswords;
        UpdateSecurityStatus();

        PortBox.Text = s.Port.ToString();
        DiscoveryCheck.IsChecked = s.DiscoveryEnabled;
        RelayCheck.IsChecked = s.RelayEnabled;
        RelayUrlBox.Text = s.RelayUrl;
        FingerprintText.Text = CertificateService.Thumbprint;
        AuditPathText.Text = AppPaths.AuditFile;
        UpdateAddresses();
    }

    public void SelectTab(string tab)
    {
        switch (tab)
        {
            case "display": TabDisplay.IsChecked = true; break;
            case "kbm": TabKbm.IsChecked = true; break;
            case "security": TabSecurity.IsChecked = true; break;
            case "network": TabNetwork.IsChecked = true; break;
            default: TabGeneral.IsChecked = true; break;
        }
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PanelGeneral == null) return;
        PanelGeneral.Visibility = TabGeneral.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelDisplay.Visibility = TabDisplay.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelKbm.Visibility = TabKbm.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelSecurity.Visibility = TabSecurity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PanelNetwork.Visibility = TabNetwork.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SaveProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (string.IsNullOrEmpty(name)) { MainWindow.Toast("Please enter a name"); return; }
        AppState.I.S.ProfileName = name;
        AppState.I.Save();
        MainWindow.Toast("Profile saved");
    }

    private static string RunKey => @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static bool IsAutostartEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("DeskPartner") != null;
        }
        catch { return false; }
    }

    private void StartWindows_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (StartWindowsCheck.IsChecked == true)
            {
                var exe = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                key.SetValue("DeskPartner", "\"" + exe + "\"");
            }
            else
            {
                key.DeleteValue("DeskPartner", false);
            }
            AppState.I.S.StartWithWindows = StartWindowsCheck.IsChecked == true;
            AppState.I.Save();
        }
        catch (Exception ex)
        {
            MainWindow.Toast("Could not update autostart: " + ex.Message);
        }
    }

    private void OpenDownloads_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.DownDir);
    private void OpenRecordings_Click(object sender, RoutedEventArgs e) => OpenFolder(AppState.I.S.RecordingsDir);

    private static void OpenFolder(string path)
    {
        try { Directory.CreateDirectory(path); Process.Start("explorer.exe", path); } catch { }
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var w = new AboutWindow { Owner = Window.GetWindow(this) };
        w.ShowDialog();
    }

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        CheckNowBtn.IsEnabled = false;
        try
        {
            var m = await VersionGate.CheckAsync(true);
            if (m == null)
            {
                MainWindow.Toast("Update check failed: no response from the release feed");
                return;
            }
            if (VersionGate.IsLocked)
            {
                MainWindow.Toast("This build is locked. Install " +
                    (string.IsNullOrWhiteSpace(m.Latest) ? "the latest release" : m.Latest) + ".");
                return;
            }
            MainWindow.Toast(VersionGate.IsNewer(m.Latest)
                ? "Update available: " + m.Latest
                : "You are on the latest version (" + AppInfo.VersionText + ")");
        }
        finally { CheckNowBtn.IsEnabled = true; }
    }

    private void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.AutoUpdateCheck = AutoUpdateCheck.IsChecked == true;
        AppState.I.Save();
        if (AppState.I.S.AutoUpdateCheck) _ = VersionGate.CheckAsync(true);
    }

    // ---------------- Display ----------------

    private void Quality_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = AppState.I.S;
        if (QualitySmooth.IsChecked == true) { s.QualityPreset = "smooth"; s.MaxFps = 15; s.MaxWidth = 1280; s.JpegQuality = 55; }
        else if (QualityHigh.IsChecked == true) { s.QualityPreset = "high"; s.MaxFps = 30; s.MaxWidth = 1920; s.JpegQuality = 72; }
        else { s.QualityPreset = "balanced"; s.MaxFps = 24; s.MaxWidth = 1600; s.JpegQuality = 62; }
        _loading = true;
        FpsSlider.Value = s.MaxFps;
        QualitySlider.Value = s.JpegQuality;
        foreach (ComboBoxItem item in WidthCombo.Items)
            if ((string)item.Tag == s.MaxWidth.ToString()) WidthCombo.SelectedItem = item;
        _loading = false;
        FpsValue.Text = s.MaxFps + " fps";
        JpegValue.Text = s.JpegQuality.ToString();
        AppState.I.Save();
    }

    private void Fps_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = (int)FpsSlider.Value;
        FpsValue.Text = v + " fps";
        AppState.I.S.MaxFps = v;
        AppState.I.S.QualityPreset = "custom";
        AppState.I.Save();
    }

    private void Jpeg_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading) return;
        var v = (int)QualitySlider.Value;
        JpegValue.Text = v.ToString();
        AppState.I.S.JpegQuality = v;
        AppState.I.S.QualityPreset = "custom";
        AppState.I.Save();
    }

    private void Width_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (WidthCombo.SelectedItem is ComboBoxItem item && int.TryParse((string)item.Tag, out var w))
        {
            AppState.I.S.MaxWidth = w;
            AppState.I.S.QualityPreset = "custom";
            AppState.I.Save();
        }
    }

    // ---------------- Keyboard & mouse ----------------

    private void Clipboard_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.ClipboardSync = ClipboardCheck.IsChecked == true;
        AppState.I.Save();
    }

    private void Sound_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.PlaySoundOnConnect = SoundCheck.IsChecked == true;
        AppState.I.Save();
    }

    // ---------------- Security ----------------

    private void AllowAccess_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.AllowAccess = AllowAccessCheck.IsChecked == true;
        AppState.I.Save();
        MainWindow.Toast(AppState.I.S.AllowAccess ? "Access enabled" : "Access disabled for incoming sessions");
    }

    private void Approval_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.RequireApproval = ApprovalCheck.IsChecked == true;
        AppState.I.Save();
    }

    private void VerifySystem_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.VerifySystemPassword = VerifySystemCheck.IsChecked == true;
        AppState.I.Save();
    }

    private void AuthMode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = AppState.I.S;
        if (AuthSecurity.IsChecked == true) s.AuthMode = "security";
        else if (AuthEither.IsChecked == true) s.AuthMode = "either";
        else s.AuthMode = "temp";
        AppState.I.Save();
    }

    private void SetSecurityPassword_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new InputDialog("Security password",
            "A permanent password for this device. Windows verifies it with PBKDF2 and never shows it again.",
            "New password", password: true, confirm: true, label2: "Repeat password")
        { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        if (dlg.Value1.Length < 6) { MainWindow.Toast("Use at least 6 characters"); return; }
        var (salt, hash) = PasswordHasher.Create(dlg.Value1);
        AppState.I.S.SecurityPasswordSalt = salt;
        AppState.I.S.SecurityPasswordHash = hash;
        if (AppState.I.S.AuthMode == "temp") AppState.I.S.AuthMode = "either";
        AppState.I.Save();
        UpdateSecurityStatus();
        AuditLog.Write("security.password", "security password set");
        MainWindow.Toast("Security password saved");
    }

    private void UpdateSecurityStatus()
    {
        var s = AppState.I.S;
        SecurityPwdStatus.Text = s.HasSecurityPassword ? "Security password is set" : "No security password set";
        SecurityPwdBtn.Content = s.HasSecurityPassword ? "Change" : "Set password";
    }

    private void Rotate_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.RotateTempAfterSession = RotateCheck.IsChecked == true;
        AppState.I.Save();
    }

    private void SavePasswords_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.SavePastPasswords = SavePasswordsCheck.IsChecked == true;
        AppState.I.Save();
    }

    private void OpenAudit_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AppPaths.Ensure();
            if (!File.Exists(AppPaths.AuditFile)) File.WriteAllText(AppPaths.AuditFile, "");
            Process.Start("notepad.exe", AppPaths.AuditFile);
        }
        catch { }
    }

    // ---------------- Network ----------------

    private void ApplyPort_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port < 1024 || port > 65535)
        {
            PortStatus.Text = "Use a port between 1024 and 65535";
            return;
        }
        AppState.I.S.Port = port;
        AppState.I.Save();
        App.Host.Restart();
        PortStatus.Text = App.Host.IsRunning ? "Listener restarted on " + port : "Could not bind port " + port;
    }

    private void Discovery_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.DiscoveryEnabled = DiscoveryCheck.IsChecked == true;
        AppState.I.Save();
        App.Host.Discovery.Enabled = AppState.I.S.DiscoveryEnabled;
    }

    private void Relay_Click(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        AppState.I.S.RelayEnabled = RelayCheck.IsChecked == true;
        AppState.I.Save();
        App.Host.Restart();
        RelayStatus.Text = AppState.I.S.RelayEnabled && !RelayTransport.IsConfigured
            ? "Add the relay URL"
            : AppState.I.S.RelayEnabled ? "Relay on" : "Relay off";
    }

    private void ApplyRelay_Click(object sender, RoutedEventArgs e)
    {
        var url = RelayUrlBox.Text.Trim();
        if (url.Length > 0 &&
            !url.StartsWith("wss://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("ws://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            RelayStatus.Text = "Use a wss:// worker URL";
            return;
        }
        AppState.I.S.RelayUrl = url;
        AppState.I.Save();
        App.Host.Restart();
        RelayStatus.Text = RelayTransport.IsConfigured
            ? "Relay restarted"
            : string.IsNullOrEmpty(url) ? "Relay URL cleared" : "Tick the relay to use it";
    }

    private void CopyFingerprint_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(CertificateService.Thumbprint); MainWindow.Toast("Fingerprint copied"); } catch { }
    }

    private void UpdateAddresses()
    {
        try
        {
            var lines = new List<string>();
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork)
                        lines.Add(ua.Address + ":" + AppState.I.S.Port + "  (" + ni.Name + ")");
                }
            }
            AddressesText.Text = lines.Count > 0 ? string.Join("\n", lines) : "No IPv4 address found";
        }
        catch { AddressesText.Text = "Unavailable"; }
    }
}
