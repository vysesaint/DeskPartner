using System.IO;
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
    public static HostService Host { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, "Local\\DeskPartner.SingleInstance", out bool created);
        if (!created)
        {
            MessageBox.Show("DeskPartner is already running.", "DeskPartner",
                MessageBoxButton.OK, MessageBoxImage.Information);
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

    protected override void OnExit(ExitEventArgs e)
    {
        try { Host?.Stop(); } catch { }
        AuditLog.Write("app.exit", "shutdown");
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
