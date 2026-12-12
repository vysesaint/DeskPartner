using System.Diagnostics;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskPartner.Services;

namespace DeskPartner.Views;

public sealed class CheckResult
{
    public string Icon { get; set; } = "";
    public Brush Brush { get; set; } = Brushes.Gray;
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
}

public partial class AgentView : UserControl
{
    public AgentView()
    {
        InitializeComponent();
        Loaded += (_, _) => { if (ResultsList.Items.Count == 0) RunChecks(); };
    }

    private void RunChecks_Click(object sender, RoutedEventArgs e) => RunChecks();

    private void RunChecks()
    {
        var results = new List<CheckResult>();
        var green = (Brush)FindResource("Green");
        var red = (Brush)FindResource("Amber");
        var accent = (Brush)FindResource("Accent");

        // Listener
        results.Add(new CheckResult
        {
            Icon = App.Host.IsRunning ? "\uE73E" : "\uE7BA",
            Brush = App.Host.IsRunning ? green : red,
            Title = App.Host.IsRunning ? "Listener is running" : "Listener is not running",
            Detail = App.Host.IsRunning
                ? "TCP " + AppState.I.S.Port + " is open for inbound sessions."
                : App.Host.LastError ?? "Go to Settings › Network to start the listener."
        });

        // Certificate
        try
        {
            var cert = CertificateService.GetOrCreate();
            results.Add(new CheckResult
            {
                Icon = "\uE73E",
                Brush = green,
                Title = "Encryption identity is ready",
                Detail = "Self-signed certificate valid until " + cert.NotAfter.ToString("yyyy-MM-dd") + ". Thumbprint " + cert.Thumbprint.Substring(0, 12) + "…"
            });
        }
        catch (Exception ex)
        {
            results.Add(new CheckResult { Icon = "\uE7BA", Brush = red, Title = "Certificate problem", Detail = ex.Message });
        }

        // Consent
        results.Add(new CheckResult
        {
            Icon = AppState.I.S.RequireApproval ? "\uE73E" : "\uE7BA",
            Brush = AppState.I.S.RequireApproval ? green : red,
            Title = AppState.I.S.RequireApproval ? "Explicit approval is required" : "Connections are auto-accepted",
            Detail = AppState.I.S.RequireApproval
                ? "Someone must press Allow on this device before a session starts."
                : "Anyone with the password can connect without prompting. Enable approval in Security settings."
        });

        // Password
        var s = AppState.I.S;
        results.Add(new CheckResult
        {
            Icon = s.HasSecurityPassword || s.AuthMode == "temp" ? "\uE73E" : "\uE7BA",
            Brush = s.HasSecurityPassword || s.AuthMode == "temp" ? green : red,
            Title = "Authentication configuration",
            Detail = "Mode: " + (s.AuthMode == "security" ? "security password only" : s.AuthMode == "either" ? "temporary or security password" : "temporary password") +
                     (s.HasSecurityPassword ? " · security password set" : " · no security password set")
        });

        // Discovery
        var peers = App.Host.Discovery.Peers.Count;
        results.Add(new CheckResult
        {
            Icon = s.DiscoveryEnabled ? "\uE73E" : "\uE946",
            Brush = s.DiscoveryEnabled ? green : accent,
            Title = s.DiscoveryEnabled ? "Local discovery is on" : "Local discovery is off",
            Detail = s.DiscoveryEnabled
                ? (peers == 0 ? "No peers broadcasting yet. Start DeskPartner on another PC on this network." : peers + " peer(s) visible on the local network.")
                : "Devices need an IP address and port to be reached."
        });

        // Capture pipeline
        var sw = Stopwatch.StartNew();
        var probe = ScreenCapture.CaptureJpeg(0, 240, 40, false, out int pw, out int ph);
        sw.Stop();
        results.Add(new CheckResult
        {
            Icon = probe != null ? "\uE73E" : "\uE7BA",
            Brush = probe != null ? green : red,
            Title = probe != null ? "Screen capture works" : "Screen capture failed",
            Detail = probe != null
                ? $"Captured {pw}×{ph} in {sw.ElapsedMilliseconds} ms at low quality. Sessions will use the quality preset from Settings › Display."
                : "GDI capture failed. A secure desktop or display driver issue can cause this."
        });

        // Clipboard
        results.Add(new CheckResult
        {
            Icon = s.ClipboardSync ? "\uE73E" : "\uE946",
            Brush = s.ClipboardSync ? green : accent,
            Title = s.ClipboardSync ? "Clipboard sync is enabled" : "Clipboard sync is disabled",
            Detail = s.ClipboardSync ? "Text is synchronised both ways during a session." : "Enable it in Settings › Keyboard & Mouse."
        });

        ResultsList.ItemsSource = results;
    }

    private async void TestTarget_Click(object sender, RoutedEventArgs e)
    {
        var raw = TargetBox.Text.Trim().Replace(" ", "");
        if (string.IsNullOrEmpty(raw)) { TargetResult.Text = "Enter a device ID or address."; return; }

        string host = raw;
        int port = AppState.I.S.Port;
        string expected = "";

        if (raw.Contains(':'))
        {
            var parts = raw.Split(':');
            host = parts[0];
            if (!int.TryParse(parts[1], out port)) { TargetResult.Text = "Invalid port."; return; }
        }
        else if (raw.Length == 9 && raw.All(char.IsDigit))
        {
            var peer = App.Host.Discovery.Peers.FirstOrDefault(p => p.Id == raw);
            if (peer != null) { host = peer.Address; port = peer.Port; expected = peer.Thumbprint; }
            else
            {
                var rec = AppState.I.Data.Devices.FirstOrDefault(d => d.Id == raw && !string.IsNullOrEmpty(d.Address));
                if (rec == null) { TargetResult.Text = "That ID is not broadcasting. Enter an IP address instead."; return; }
                host = rec.Address; port = rec.Port;
            }
        }

        TargetResult.Text = "Testing " + host + ":" + port + "…";
        try
        {
            using var tcp = new TcpClient();
            var connect = tcp.ConnectAsync(host, port);
            var done = await Task.WhenAny(connect, Task.Delay(2500));
            if (done != connect) { TargetResult.Text = "No answer within 2.5 s. Check the address, port and firewall."; return; }
            await connect;

            string thumb = "";
            using var ssl = new SslStream(tcp.GetStream(), false, (_, cert, _, _) =>
            {
                if (cert is X509Certificate2 x2) thumb = x2.Thumbprint;
                return true;
            });
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            });

            bool pinOk = string.IsNullOrEmpty(expected) ||
                         string.Equals(thumb.Replace(" ", ""), expected.Replace(" ", ""), StringComparison.OrdinalIgnoreCase);
            TargetResult.Text = pinOk
                ? $"Reachable, TLS handshake OK. Certificate {thumb.Substring(0, 12)}… matches" +
                  (string.IsNullOrEmpty(expected) ? " (no pin from discovery)." : " the discovery broadcast.")
                : $"Reachable, but the certificate does not match the discovered fingerprint. Expected {expected.Substring(0, 12)}…";
        }
        catch (Exception ex)
        {
            TargetResult.Text = "Connection failed: " + ex.Message;
        }
    }
}
