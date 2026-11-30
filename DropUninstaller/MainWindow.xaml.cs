using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();

        var apps = new RegistryUninstallScanner().ScanAll();
        var shortcuts = new ShortcutResolver().ScanStartMenu();
        var results = new AppShortcutMatcher().Match(apps, shortcuts)
            .OrderBy(r => r.Status)
            .ThenBy(r => r.App.DisplayName)
            .ToList();

        AppsListView.ItemsSource = results;

        var mismatches = results.Count(r => r.Status != Models.MatchStatus.Matched);
        Title = $"Drop Uninstaller — {results.Count} apps, {mismatches} zonder nette match";
    }
}