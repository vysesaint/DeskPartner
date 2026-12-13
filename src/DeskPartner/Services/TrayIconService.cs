using System.Drawing;
using System.Windows;
using System.Windows.Forms;

namespace DeskPartner.Services;

/// <summary>
/// Tray presence for the host. The main window hides instead of exiting, so
/// incoming sessions keep working while DeskPartner sits in the notification
/// area. Double-click opens the window; the menu has the explicit exit, which
/// is the only way the app is supposed to stop.
/// </summary>
internal sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _icon;
    private bool _toldAboutTray;

    public TrayIconService()
    {
        var menu = new ContextMenuStrip();
        var open = new ToolStripMenuItem("Open DeskPartner") { Font = new Font(menu.Font, System.Drawing.FontStyle.Bold) };
        open.Click += (_, _) => App.ShowMainWindow();
        var exit = new ToolStripMenuItem("Exit DeskPartner");
        exit.Click += (_, _) => App.ExitApplication();
        menu.Items.Add(open);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "DeskPartner — device " + AppState.FormatId(AppState.I.S.DeviceId),
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += (_, _) => App.ShowMainWindow();
        _icon.BalloonTipClicked += (_, _) => App.ShowMainWindow();
    }

    private static Icon LoadIcon()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon != null) return icon;
            }
        }
        catch { }
        return SystemIcons.Application;
    }

    /// <summary>One balloon the first time the window is hidden, so the tray icon is discoverable.</summary>
    public void NotifyHidden()
    {
        if (_toldAboutTray) return;
        _toldAboutTray = true;
        try
        {
            _icon.BalloonTipTitle = "DeskPartner is still running";
            _icon.BalloonTipText = "Right-click the tray icon to open the window or exit.";
            _icon.ShowBalloonTip(4000);
        }
        catch { }
    }

    public void UpdateTooltip()
    {
        try { _icon.Text = "DeskPartner — device " + AppState.FormatId(AppState.I.S.DeviceId); } catch { }
    }

    public void Dispose()
    {
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
        }
        catch { }
    }
}
