using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DeskPartner.Services;
using DeskPartner.Views;

namespace DeskPartner;

public partial class App : Application
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint period);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint period);

    private static Mutex? _mutex;
    private static CancellationTokenSource? _pipeCts;
    private const string ActivatePipe = "DeskPartner.Activate";
    public static HostService Host { get; private set; } = null!;
    internal static TrayIconService? Tray { get; private set; }
    public static bool IsExiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "Local\\DeskPartner.SingleInstance", out bool created);
        if (!created)
        {
            // A second launch (Start menu, shortcut, pinned taskbar) opens the
            // running window instead of nagging; a hidden instance is the normal
            // state, so this is the expected way back in.
            ActivateRunningInstance();
            Shutdown();
            return;
        }

        AppPaths.Ensure();
        VersionGate.Start();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(AppPaths.LogDir, "crash.log"),
                    DateTime.Now + " " + args.ExceptionObject + Environment.NewLine);
            }
            catch { }
        };
        DispatcherUnhandledException += OnDispatcherUnhandled;

        base.OnStartup(e);

        Host = new HostService();
        Host.ApprovalRequested = ShowConsentAsync;
        Host.Start();

        // The window hides on close; the tray icon is the way back in, and the
        // only way out is its Exit item.
        Tray = new TrayIconService();
        StartActivationPipe();

        // Task.Delay granularity is 15.6 ms without this; streaming pacing
        // needs millisecond accuracy to hold 30-60 fps.
        timeBeginPeriod(1);

        AuditLog.Write("app.start", "DeskPartner " + AppInfo.VersionText + " on " + Environment.MachineName);
    }

    // The floating connection banner is off. The host still shows the active
    // session and its Stop control in the main window.

    private static Task<bool> ShowConsentAsync(PendingConnection pending)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var app = Current;
        if (app == null) { tcs.SetResult(false); return tcs.Task; }

        app.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                var dialog = new ConsentWindow(pending);
                var owner = app.MainWindow;
                if (owner != null && owner.IsLoaded && owner.IsVisible) dialog.Owner = owner;
                else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                var result = dialog.ShowDialog() == true;
                tcs.TrySetResult(result);
            }
            catch (Exception ex)
            {
                AuditLog.Write("consent.error", ex.Message);
                tcs.TrySetResult(false);
            }
        });
        return tcs.Task;
    }

    private void OnDispatcherUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            File.AppendAllText(Path.Combine(AppPaths.LogDir, "crash.log"),
                DateTime.Now + " UI " + e.Exception + Environment.NewLine);
        }
        catch { }
        e.Handled = true;
        MessageBox.Show("Something went wrong: " + e.Exception.Message, "DeskPartner",
            MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Brings the main window back from the tray.</summary>
    public static void ShowMainWindow()
    {
        var w = DeskPartner.MainWindow.Current;
        if (w == null) return;
        w.Dispatcher.InvokeAsync(() =>
        {
            if (!w.IsVisible) w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.ShowInTaskbar = true;
            w.Activate();
            w.Topmost = true;
            w.Topmost = false;
        });
    }

    private static void ActivateRunningInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", ActivatePipe, PipeDirection.Out);
            client.Connect(2000);
            client.WriteByte(1);
            client.Flush();
        }
        catch { }
    }

    private static void StartActivationPipe()
    {
        _pipeCts = new CancellationTokenSource();
        var ct = _pipeCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(ActivatePipe, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    var one = new byte[1];
                    await server.ReadAsync(one, ct);
                    ShowMainWindow();
                }
                catch (OperationCanceledException) { break; }
                catch { try { await Task.Delay(300, ct); } catch { break; } }
            }
        }, ct);
    }

    /// <summary>The only intended exit: tray menu, installer, or system shutdown.</summary>
    public static void ExitApplication()
    {
        IsExiting = true;
        try { Current?.Shutdown(); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _pipeCts?.Cancel(); } catch { }
        try { Tray?.Dispose(); } catch { }
        try { Host?.Stop(); } catch { }
        AuditLog.Write("app.exit", "shutdown");
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
