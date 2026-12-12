using System.Windows;
using System.Windows.Input;
using DeskPartner.Services;

namespace DeskPartner.Views;

public partial class PasswordDialog : Window
{
    public string Password { get; private set; } = "";
    public bool Remember { get; private set; }

    public PasswordDialog(string deviceName, string savedPassword)
    {
        InitializeComponent();
        DeviceText.Text = deviceName;
        if (!string.IsNullOrEmpty(savedPassword))
        {
            PwdBox.Password = savedPassword;
            HintText.Text = "A saved password was filled in for this device.";
        }
        Loaded += (_, _) => { PwdBox.Focus(); UpdatePlaceholder(); };
        PwdBox.PasswordChanged += (_, _) => UpdatePlaceholder();
        RememberBox.IsChecked = AppState.I.S.SavePastPasswords || !string.IsNullOrEmpty(savedPassword);
    }

    private void UpdatePlaceholder() =>
        Placeholder.Visibility = string.IsNullOrEmpty(PwdBox.Password) ? Visibility.Visible : Visibility.Collapsed;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(PwdBox.Password))
        {
            MainWindow.Toast("Please fill in the password");
            return;
        }
        Password = PwdBox.Password;
        Remember = RememberBox.IsChecked == true;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Header_MouseDown(object sender, MouseButtonEventArgs e) { try { DragMove(); } catch { } }
    private void PwdBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Ok_Click(sender, e); }
}
