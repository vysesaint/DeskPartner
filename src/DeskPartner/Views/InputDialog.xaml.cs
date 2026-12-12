using System.Windows;
using System.Windows.Input;

namespace DeskPartner.Views;

public partial class InputDialog : Window
{
    private readonly bool _passwordMode;
    private readonly bool _confirm;

    public string Value1 { get; private set; } = "";
    public string Value2 { get; private set; } = "";

    public InputDialog(string title, string message, string label, string initial = "",
        bool password = false, bool confirm = false, string label2 = "Confirm")
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        Label1.Text = label;
        _passwordMode = password;
        _confirm = confirm;

        if (password)
        {
            Box1.Visibility = Visibility.Collapsed;
            PwdWrap1.Visibility = Visibility.Visible;
            Pwd2.PasswordChar = '●';
        }
        else
        {
            Box1.Text = initial;
        }

        if (confirm)
        {
            Field2Wrap.Visibility = Visibility.Visible;
            Label2.Text = label2;
        }

        Loaded += (_, _) =>
        {
            if (password) Pwd1.Focus(); else { Box1.Focus(); Box1.SelectAll(); }
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Value1 = _passwordMode ? Pwd1.Password : Box1.Text.Trim();
        if (_confirm) Value2 = Pwd2.Password;
        if (string.IsNullOrWhiteSpace(Value1))
        {
            MainWindow.Toast("Please fill in the field");
            return;
        }
        if (_confirm && Value1 != Value2)
        {
            MainWindow.Toast("The two values do not match");
            return;
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Header_MouseDown(object sender, MouseButtonEventArgs e) { try { DragMove(); } catch { } }
}
