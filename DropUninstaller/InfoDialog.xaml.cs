using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

/// A themed, single-button message dialog — used where a plain WPF
/// MessageBox would otherwise show up in the OS's own (always light, with a
/// system-blue hover on its close button) styling instead of the app's.
public partial class InfoDialog : Window
{
    private InfoDialog(Window? owner, string message, string title, string okText, bool dark)
    {
        InitializeComponent();
        if (owner is not null)
        {
            Owner = owner;
        }
        else
        {
            // No visible owner window to hang this on (e.g. started hidden
            // in the background): centre it on screen and keep it in front.
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = true;
        }

        Title = title;
        MessageText.Text = message;
        OkButton.Content = okText;

        TitleBar.Apply(this, dark);
    }

    private void OkButton_Click(object sender, RoutedEventArgs e) => Close();

    public static void Show(Window owner, string message, string title, string okText, bool dark) =>
        new InfoDialog(owner, message, title, okText, dark).ShowDialog();

    /// Same message without an owner window, for when the main window is hidden.
    public static void ShowStandalone(string message, string title, string okText, bool dark) =>
        new InfoDialog(null, message, title, okText, dark).ShowDialog();
}
