using System.Windows;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace DropUninstaller;

/// A Yes/No confirmation whose No button has IsCancel="True", so Escape
/// (and the window's own close button) reliably cancels — unlike a plain
/// WPF MessageBox with MessageBoxButton.YesNo, where Windows disables Escape
/// entirely because there is no Cancel button for it to map to.
public partial class ConfirmDialog : Window
{
    public bool Result { get; private set; }

    private ConfirmDialog(Window owner, string message, string title, string yesText, string noText, bool dark)
    {
        InitializeComponent();
        Owner = owner;
        Title = title;
        MessageText.Text = message;
        YesButton.Content = yesText;
        NoButton.Content = noText;

        Background = dark ? Brushes.Black : new SolidColorBrush(Color.FromRgb(240, 240, 240));
        Foreground = dark ? Brushes.White : Brushes.Black;
        MessageText.Foreground = Foreground;

        if (!dark)
            return;

        var style = (Style)FindResource("DarkButtonStyle");
        var buttonBg = new SolidColorBrush(Color.FromRgb(24, 24, 24));
        foreach (var button in new[] { YesButton, NoButton })
        {
            button.Style = style;
            button.Background = buttonBg;
            button.Foreground = Brushes.White;
        }
    }

    private void YesButton_Click(object sender, RoutedEventArgs e)
    {
        Result = true;
        Close();
    }

    private void NoButton_Click(object sender, RoutedEventArgs e)
    {
        Result = false;
        Close();
    }

    public static bool Show(Window owner, string message, string title, string yesText, string noText, bool dark)
    {
        var dialog = new ConfirmDialog(owner, message, title, yesText, noText, dark);
        dialog.ShowDialog();
        return dialog.Result;
    }
}
