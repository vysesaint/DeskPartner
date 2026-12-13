using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskPartner.Services;
using DeskPartner.Views;

namespace DeskPartner;

public partial class MainWindow : Window
{
    public static MainWindow? Current { get; private set; }

    private readonly Dictionary<string, UserControl> _pages = new();
    private DispatcherTimer? _toastTimer;

    public MainWindow()
    {
        InitializeComponent();
        Current = this;
        VersionTag.Text = "V" + AppInfo.VersionText;
        AppState.I.Changed += (_, _) => Dispatcher.InvokeAsync(UpdateProfile);
        UpdateProfile();

        VersionGate.Locked += (m, reason) => Dispatcher.InvokeAsync(() => ShowLock(m, reason));
        VersionGate.Unlocked += () => Dispatcher.InvokeAsync(HideLock);

        App.Host.Status += (_, msg) => Dispatcher.InvokeAsync(() => UpdateStatus(msg));
        App.Host.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(() => UpdateStatus());
        Loaded += async (_, _) =>
        {
            Navigate("remote");
            UpdateStatus();
            if (VersionGate.IsLocked)
            {
                if (VersionGate.Last is { } m) ShowLock(m, m.Message);
            }
            else
            {
                await VersionGate.CheckAsync(false);
            }
        };
        Closing += (_, _) => { if (SessionWindows.Count > 0) { /* sessions close with app */ } };
    }

    /// <summary>
    /// The X button hides the window; the host keeps listening and the tray
    /// icon stays. Exit lives in the tray menu, which sets App.IsExiting first.
    /// </summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!App.IsExiting)
        {
            e.Cancel = true;
            HideToTray();
        }
        base.OnClosing(e);
    }

    public void HideToTray()
    {
        Hide();
        ShowInTaskbar = false;
        App.Tray?.NotifyHidden();
    }

    private void ShowLock(VersionManifest m, string reason)
    {
        LockReason.Text = string.IsNullOrWhiteSpace(reason)
            ? "The publisher has retired this build. Install the current release to continue."
            : reason;
        LockVersion.Text = "Installed " + AppInfo.VersionText +
                           (string.IsNullOrWhiteSpace(m.Latest) ? "" : "   ·   Latest " + m.Latest);
        LockLayer.Visibility = Visibility.Visible;
        try { App.Host.Stop(); } catch { }
        UpdateStatus();
    }

    private void HideLock()
    {
        LockLayer.Visibility = Visibility.Collapsed;
        try { if (!App.Host.IsRunning) App.Host.Start(); } catch { }
        UpdateStatus();
    }

    private void LockDownload_Click(object sender, RoutedEventArgs e)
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
            Toast("Could not open the download page: " + ex.Message);
        }
    }

    private async void LockRetry_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        btn.IsEnabled = false;
        try
        {
            var m = await VersionGate.CheckAsync(true);
            if (!VersionGate.IsLocked)
            {
                HideLock();
                Toast("This build is allowed again");
            }
            else if (m != null)
            {
                ShowLock(m, m.Message);
                Toast("Still locked. Install " + (string.IsNullOrWhiteSpace(m.Latest) ? "the latest release" : m.Latest) + ".");
            }
            else
            {
                Toast("Could not reach the update service");
            }
        }
        finally { btn.IsEnabled = true; }
    }

    private void LockQuit_Click(object sender, RoutedEventArgs e) => App.ExitApplication();

    private void UpdateProfile()
    {
        ProfileNameText.Text = string.IsNullOrWhiteSpace(AppState.I.S.ProfileName)
            ? Environment.UserName : AppState.I.S.ProfileName;
    }

    public void UpdateStatus(string? message = null)
    {
        if (App.Host.IsRunning)
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("Green");
            StatusText.Text = message != null && message.Length < 40 ? message : "Listening :" + AppState.I.S.Port;
            StatusChip.ToolTip = "Listening on TCP " + AppState.I.S.Port + " — TLS 1.2+";
        }
        else
        {
            StatusDot.Fill = (System.Windows.Media.Brush)FindResource("Amber");
            StatusText.Text = "Host off";
            StatusChip.ToolTip = App.Host.LastError ?? "Listener is stopped";
        }
    }

    private void Navigate(string key)
    {
        if (PageHost == null) return;
        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "devices" => new DeviceListView(),
                "settings" => new SettingsView(),
                "screen" => new ScreenMgtView(),
                "agent" => new AgentView(),
                _ => (UserControl)new RemoteControlView()
            };
            _pages[key] = page;
        }
        PageHost.Content = page;
    }

    private void NavRemote_Checked(object sender, RoutedEventArgs e) => Navigate("remote");
    private void NavDevices_Checked(object sender, RoutedEventArgs e) => Navigate("devices");
    private void NavSettings_Checked(object sender, RoutedEventArgs e) => Navigate("settings");
    private void NavScreen_Checked(object sender, RoutedEventArgs e) => Navigate("screen");
    private void NavAgent_Checked(object sender, RoutedEventArgs e) => Navigate("agent");

    public void GoSettings(string tab = "general")
    {
        NavSettings.IsChecked = true;
        if (_pages.TryGetValue("settings", out var p) && p is SettingsView sv) sv.SelectTab(tab);
    }

    public void GoRemote()
    {
        NavRemote.IsChecked = true;
        Navigate("remote");
    }

    private void ProfileBtn_Click(object sender, RoutedEventArgs e) => GoSettings("general");

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", AppPaths.Root); } catch { }
    }

    private void TitleBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        if (e.ClickCount == 2) { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; return; }
        try { DragMove(); } catch { }
    }

    private void Min_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Max_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        var about = new AboutWindow { Owner = this };
        about.ShowDialog();
    }

    public static void Toast(string message)
    {
        Current?.ShowToast(message);
    }

    public void ShowToast(string message)
    {
        ToastLabel.Text = message;
        ToastHost.Visibility = Visibility.Visible;
        var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160));
        ToastHost.BeginAnimation(OpacityProperty, fadeIn);
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer!.Stop();
            var fadeOut = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(240));
            fadeOut.Completed += (_, _) => ToastHost.Visibility = Visibility.Collapsed;
            ToastHost.BeginAnimation(OpacityProperty, fadeOut);
        };
        _toastTimer.Start();
    }

    public static readonly List<Window> SessionWindows = new();
}
