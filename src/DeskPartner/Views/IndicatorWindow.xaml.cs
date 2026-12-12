using System.Windows;
using System.Windows.Threading;
using DeskPartner.Services;

namespace DeskPartner.Views;

public partial class IndicatorWindow : Window
{
    private readonly DispatcherTimer _refresh;

    public IndicatorWindow()
    {
        InitializeComponent();
        Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
        Top = 10;

        _refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _refresh.Tick += (_, _) => Refresh();
        _refresh.Start();
        Closed += (_, _) => _refresh.Stop();
        Refresh();
    }

    public void Refresh()
    {
        var sessions = App.Host.Sessions;
        if (sessions.Count == 0) { Close(); return; }
        var s = sessions[0];
        TitleText.Text = sessions.Count == 1
            ? $"{s.ClientName} is connected"
            : $"{sessions.Count} remote sessions active";
        SubText.Text = sessions.Count == 1
            ? (s.ControlGranted ? "Full control — screen, mouse and keyboard" : "File transfer only") + " · from " + s.Address
            : string.Join(", ", sessions.Select(x => x.ClientName));
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        foreach (var s in App.Host.Sessions.ToList())
        {
            s.Disconnect();
        }
        AuditLog.Write("session.stop", "stopped from on-screen indicator");
        Close();
    }
}
