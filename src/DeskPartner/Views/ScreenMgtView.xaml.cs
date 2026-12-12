using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskPartner.Services;

namespace DeskPartner.Views;

public sealed class MonitorRow
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Badge { get; set; } = "";
}

public partial class ScreenMgtView : UserControl
{
    private readonly DispatcherTimer _timer;
    private bool _busy;

    public ScreenMgtView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        _timer.Tick += (_, _) => Tick();
        Loaded += (_, _) => { LoadMonitors(); PreviewToggle.IsChecked = true; };
        Unloaded += (_, _) => _timer.Stop();
    }

    private void LoadMonitors()
    {
        var rows = ScreenCapture.GetMonitors().Select(m => new MonitorRow
        {
            Title = m.Label,
            Subtitle = m.Name + (m.Primary ? " · primary" : ""),
            Badge = m.Primary ? "Primary" : ""
        }).ToList();
        MonitorList.ItemsSource = rows;
    }

    private void RefreshMonitors_Click(object sender, RoutedEventArgs e) => LoadMonitors();

    private void PreviewToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (PreviewToggle.IsChecked == true)
        {
            PreviewHint.Visibility = Visibility.Collapsed;
            _timer.Start();
            Tick();
        }
        else
        {
            _timer.Stop();
            PreviewHint.Visibility = Visibility.Visible;
            PreviewHint.Text = "Preview paused";
            PreviewStatus.Text = "Paused";
        }
    }

    private void Tick()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var jpeg = ScreenCapture.CaptureJpeg(0, 640, 45, true, out int w, out int h);
            if (jpeg == null) { PreviewStatus.Text = "Capture failed"; return; }
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(jpeg);
            bmp.EndInit();
            bmp.Freeze();
            PreviewImage.Source = bmp;
            PreviewStatus.Text = $"Live · {w}×{h} · {jpeg.Length / 1024} KB per frame";
        }
        finally { _busy = false; }
    }

    private void OpenRemote_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this) is MainWindow mw) mw.GoRemote();
    }
}
