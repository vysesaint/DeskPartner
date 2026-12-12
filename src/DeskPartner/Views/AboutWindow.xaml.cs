using System.Windows;
using System.Windows.Input;
using DeskPartner.Services;

namespace DeskPartner.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        AboutVersion.Text = "Version " + AppInfo.VersionText + " · independent build";
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Header_MouseDown(object sender, MouseButtonEventArgs e) { try { DragMove(); } catch { } }
}
