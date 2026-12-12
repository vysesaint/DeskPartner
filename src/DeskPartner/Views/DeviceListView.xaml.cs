using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DeskPartner.Services;

namespace DeskPartner.Views;

public sealed class DeviceRowVm
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string IdText { get; set; } = "";
    public string StatusText { get; set; } = "";
    public Brush StatusBrush { get; set; } = Brushes.Gray;
    public string Address { get; set; } = "";
    public int Port { get; set; } = 7420;
    public string Fingerprint { get; set; } = "";
    public bool Online { get; set; }
    public DeviceRecord? Record { get; set; }
}

public partial class DeviceListView : UserControl
{
    private bool _recentExpanded = true;
    private bool _mineExpanded = true;

    public DeviceListView()
    {
        InitializeComponent();
        Loaded += (_, _) => Rebuild();
        App.Host.Discovery.PeersChanged += (_, _) => Dispatcher.InvokeAsync(Rebuild);
        AppState.I.Changed += (_, _) => Dispatcher.InvokeAsync(Rebuild);
    }

    private void Rebuild()
    {
        var query = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        var peers = App.Host.Discovery.Peers.ToList();
        var saved = AppState.I.Data.Devices.ToList();
        var green = (Brush)FindResource("Green");
        var faint = (Brush)FindResource("InkFaint");
        var accent = (Brush)FindResource("Accent");

        DeviceRowVm Make(DeviceRecord? rec, Peer? peer)
        {
            var id = rec?.Id ?? peer!.Id;
            var name = peer?.Name ?? rec?.Name ?? id;
            bool online = peer != null && peer.Online;
            return new DeviceRowVm
            {
                Id = id,
                Name = name,
                IdText = AppState.FormatId(id),
                StatusText = online ? "Online" : (rec != null && rec.LastConnected != DateTime.MinValue
                    ? "Last: " + rec.LastConnected.ToString("MMM d HH:mm") : "Saved"),
                StatusBrush = online ? green : faint,
                Address = peer?.Address ?? rec?.Address ?? "",
                Port = peer?.Port ?? rec?.Port ?? AppState.I.S.Port,
                Fingerprint = peer?.Thumbprint ?? "",
                Online = online,
                Record = rec
            };
        }

        bool Match(string name, string id) =>
            string.IsNullOrEmpty(query) ||
            name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            id.Replace(" ", "").Contains(query, StringComparison.OrdinalIgnoreCase);

        var recentRows = new List<DeviceRowVm>();
        foreach (var id in AppState.I.Data.RecentIds)
        {
            var rec = saved.FirstOrDefault(d => d.Id == id);
            var peer = peers.FirstOrDefault(p => p.Id == id);
            if (rec == null && peer == null) continue;
            var vm = Make(rec, peer);
            if (Match(vm.Name, vm.Id)) recentRows.Add(vm);
        }

        var mineRows = new List<DeviceRowVm>();
        foreach (var rec in saved)
        {
            var peer = peers.FirstOrDefault(p => p.Id == rec.Id);
            var vm = Make(rec, peer);
            if (Match(vm.Name, vm.Id)) mineRows.Add(vm);
        }
        // Own device, shown last in "My device" when not already there.
        if (!saved.Any(d => d.Id == AppState.I.S.DeviceId))
        {
            var own = new DeviceRowVm
            {
                Id = AppState.I.S.DeviceId,
                Name = AppState.I.S.DeviceName + " (this device)",
                IdText = AppState.FormatId(AppState.I.S.DeviceId),
                StatusText = "This device",
                StatusBrush = accent,
                Online = true,
                Port = AppState.I.S.Port
            };
            if (Match(own.Name, own.Id)) mineRows.Add(own);
        }

        RecentList.ItemsSource = recentRows;
        MineList.ItemsSource = mineRows;
        RecentCount.Text = recentRows.Count > 0 ? $"({recentRows.Count})" : "";
        MineCount.Text = $"({mineRows.Count}/3)";
        EmptyState.Visibility = recentRows.Count == 0 && mineRows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentHeader.Visibility = recentRows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentList.Visibility = _recentExpanded ? Visibility.Visible : Visibility.Collapsed;
        MineList.Visibility = _mineExpanded ? Visibility.Visible : Visibility.Collapsed;
        RecentChevron.Text = _recentExpanded ? "\uE70D" : "\uE76C";
        MineChevron.Text = _mineExpanded ? "\uE70D" : "\uE76C";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => Rebuild();

    private void ToggleRecent(object sender, MouseButtonEventArgs e)
    {
        _recentExpanded = !_recentExpanded;
        Rebuild();
    }

    private void ToggleMine(object sender, MouseButtonEventArgs e)
    {
        _mineExpanded = !_mineExpanded;
        Rebuild();
    }

    private void Row_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceRowVm vm)
            Connect(vm);
    }

    private void RowConnect_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.DataContext is DeviceRowVm vm)
        {
            e.Handled = true;
            Connect(vm);
        }
    }

    private void Connect(DeviceRowVm vm)
    {
        if (vm.Id == AppState.I.S.DeviceId) { MainWindow.Toast("That is this device"); return; }
        var host = vm.Address;
        if (string.IsNullOrEmpty(host))
        {
            MainWindow.Toast("No address known for this device yet — start DeskPartner on it, or add its IP");
            return;
        }
        ConnectFlow.Start(host, vm.Port, vm.Fingerprint, vm.Id, vm.Name, true, Window.GetWindow(this));
    }

    private void RowMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not DeviceRowVm vm) return;
        var menu = new ContextMenu();

        var connect = new MenuItem { Header = "Connect" };
        connect.Click += (_, _) => Connect(vm);
        menu.Items.Add(connect);

        var copy = new MenuItem { Header = "Copy device ID" };
        copy.Click += (_, _) => { try { Clipboard.SetText(vm.Id); MainWindow.Toast("Device ID copied"); } catch { } };
        menu.Items.Add(copy);

        if (vm.Record != null)
        {
            var rename = new MenuItem { Header = "Rename" };
            rename.Click += (_, _) =>
            {
                var dlg = new InputDialog("Rename device", "Give this device a name you recognise.",
                    "Name", vm.Name) { Owner = Window.GetWindow(this) };
                if (dlg.ShowDialog() == true)
                {
                    vm.Record.Name = dlg.Value1;
                    AppState.I.Save();
                }
            };
            menu.Items.Add(rename);

            var pin = new MenuItem { Header = vm.Record.Pinned ? "Unpin" : "Pin to top" };
            pin.Click += (_, _) => { vm.Record.Pinned = !vm.Record.Pinned; AppState.I.Save(); Rebuild(); };
            menu.Items.Add(pin);

            var remove = new MenuItem { Header = "Remove from list" };
            remove.Click += (_, _) =>
            {
                AppState.I.Data.Devices.Remove(vm.Record);
                AppState.I.Data.RecentIds.Remove(vm.Id);
                AppState.I.Save();
            };
            menu.Items.Add(remove);
        }

        menu.PlacementTarget = fe;
        menu.IsOpen = true;
    }

    private void AddDevice_Click(object sender, RoutedEventArgs e)
    {
        var idDlg = new InputDialog("Add a device", "Enter the 9-digit device ID shown on the other PC.",
            "Device ID") { Owner = Window.GetWindow(this) };
        if (idDlg.ShowDialog() != true) return;
        var id = idDlg.Value1.Replace(" ", "");
        if (id.Length != 9 || !id.All(char.IsDigit))
        {
            MainWindow.Toast("A device ID is 9 digits");
            return;
        }
        if (id == AppState.I.S.DeviceId) { MainWindow.Toast("That is this device's own ID"); return; }

        var peer = App.Host.Discovery.Peers.FirstOrDefault(p => p.Id == id);
        string name = peer?.Name ?? "";
        string address = peer?.Address ?? "";

        if (peer == null)
        {
            var addrDlg = new InputDialog("Add a device",
                "This device is not broadcasting on your network. Enter its address for direct connections.",
                "Address (IP or host:port)") { Owner = Window.GetWindow(this) };
            if (addrDlg.ShowDialog() != true) return;
            address = addrDlg.Value1;
        }

        if (string.IsNullOrEmpty(name))
        {
            var nameDlg = new InputDialog("Name this device", "Optional: give it a name you will recognise.",
                "Name", id) { Owner = Window.GetWindow(this) };
            if (nameDlg.ShowDialog() == true) name = nameDlg.Value1;
        }

        var rec = AppState.I.GetOrAdd(id, string.IsNullOrEmpty(name) ? id : name);
        rec.Name = string.IsNullOrEmpty(name) ? id : name;
        if (!string.IsNullOrEmpty(address))
        {
            var parts = address.Split(':');
            rec.Address = parts[0];
            if (parts.Length > 1 && int.TryParse(parts[1], out var p)) rec.Port = p;
        }
        AppState.I.Save();
        MainWindow.Toast("Device added");
    }
}
