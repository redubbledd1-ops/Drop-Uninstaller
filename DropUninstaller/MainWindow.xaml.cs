using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var scanner = new RegistryUninstallScanner();
        var apps = scanner.ScanAll()
            .OrderBy(a => a.DisplayName)
            .ToList();

        AppsListView.ItemsSource = apps;
        Title = $"Drop Uninstaller — {apps.Count} apps found";
    }
}