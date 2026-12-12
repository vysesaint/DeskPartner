using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DeskPartner.Services;
using DeskPartner.Views;

namespace DeskPartner;

public partial class App : Application
{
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
        Host.SessionsChanged += (_, _) => Dispatcher.InvokeAsync(UpdateIndicator);
        Host.Start();

        AuditLog.Write("app.start", "DeskPartner " + AppInfo.VersionText + " on " + Environment.MachineName);
    }

    private static IndicatorWindow? _indicator;

    private static void UpdateIndicator()
    {
        try
        {
            if (Host.Sessions.Count > 0)
            {
                if (_indicator == null || !_indicator.IsLoaded)
                {
                    _indicator = new IndicatorWindow();
                    _indicator.Closed += (_, _) => _indicator = null;
                    _indicator.Show();
                }
                else
                {
                    _indicator.Refresh();
                }
            }
            else if (_indicator != null)
            {
                _indicator.Close();
                _indicator = null;
            }
        }
        catch { }
    }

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
