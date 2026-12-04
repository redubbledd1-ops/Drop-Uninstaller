using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

/// A Yes/No confirmation whose No button has IsCancel="True", so Escape
/// (and the window's own close button) reliably cancels — unlike a plain
/// WPF MessageBox with MessageBoxButton.YesNo, where Windows disables Escape
/// entirely because there is no Cancel button for it to map to.
public partial class ConfirmDialog : Window
{
    public bool Result { get; private set; }

    private ConfirmDialog(Window? owner, string message, string title, string yesText, string noText, bool dark)
    {
        InitializeComponent();
        if (owner is not null)
        {
            Owner = owner;
        }
        else
        {
            // One-shot launches (right-click on the exe) have no visible
            // window to hang the question on: centre it on screen, keep it
            // in front and give it a taskbar button so it can't get lost.
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = true;
        }

        Title = title;
        MessageText.Text = message;
        YesButton.Content = yesText;
        NoButton.Content = noText;

        // Colours follow the app theme (AppTheme / Styles/Theme.xaml); the
        // dark flag is no longer needed here but callers still pass it.
        TitleBar.Apply(this, dark);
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

    /// Same question without an owner window, for the quick one-shot actions.
    public static bool ShowStandalone(string message, string title, string yesText, string noText, bool dark)
    {
        var dialog = new ConfirmDialog(null, message, title, yesText, noText, dark);
        dialog.ShowDialog();
        return dialog.Result;
    }

    public static bool Show(Window owner, string message, string title, string yesText, string noText, bool dark)
    {
        var dialog = new ConfirmDialog(owner, message, title, yesText, noText, dark);
        dialog.ShowDialog();
        return dialog.Result;
    }
}
