using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DeskPartner.Services;

namespace DeskPartner.Views;

public partial class ConsentWindow : Window
{
    private readonly DispatcherTimer _timer;
    private int _seconds = 30;

    public ConsentWindow(PendingConnection pending)
    {
        InitializeComponent();
        ClientName.Text = string.IsNullOrWhiteSpace(pending.ClientName) ? "Unknown device" : pending.ClientName;
        ClientAddr.Text = pending.Address;
        ModeText.Text = pending.WantsControl
            ? "Full remote control requested: screen, mouse and keyboard."
            : "File transfer requested: browse and exchange files.";

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            _seconds--;
            CountdownText.Text = $"Auto-deny in {_seconds}s";
            if (_seconds <= 0) { _timer.Stop(); DialogResult = false; }
        };
        _timer.Start();
        Loaded += (_, _) =>
        {
            Activate();
            Focus();
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
        };
        Closed += (_, _) => _timer.Stop();
    }

    private void Allow_Click(object sender, RoutedEventArgs e)
    {
        AuditLog.Write("consent.allow", ClientName.Text + " from " + ClientAddr.Text);
        DialogResult = true;
    }

    private void Deny_Click(object sender, RoutedEventArgs e)
    {
        AuditLog.Write("consent.deny", ClientName.Text + " from " + ClientAddr.Text);
        DialogResult = false;
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e) { try { DragMove(); } catch { } }
}
