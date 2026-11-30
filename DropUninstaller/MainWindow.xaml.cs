using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class MainWindow : Window
{
    private readonly ICollectionView _resultsView;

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
        _resultsView = CollectionViewSource.GetDefaultView(results);
        _resultsView.Filter = FilterByName;

        var mismatches = results.Count(r => r.Status != MatchStatus.Matched);
        Title = $"Drop Uninstaller — {results.Count} apps, {mismatches} zonder nette match";
    }

    private bool FilterByName(object item)
    {
        if (string.IsNullOrWhiteSpace(SearchBox.Text))
            return true;

        return item is AppMatchResult result &&
               result.App.DisplayName.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase);
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) =>
        _resultsView.Refresh();

    private void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListView.SelectedItem is not AppMatchResult selected)
        {
            MessageBox.Show(this, "Selecteer eerst een app.", "Drop Uninstaller",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var uninstallString = selected.App.UninstallString ?? selected.App.QuietUninstallString;
        if (string.IsNullOrWhiteSpace(uninstallString))
        {
            MessageBox.Show(this, $"'{selected.App.DisplayName}' heeft geen UninstallString in de registry.",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var warning = selected.Status switch
        {
            MatchStatus.Mismatch =>
                $"\n\nLET OP: de shortcut van deze app wijst naar een andere map dan de registry-installatie ({selected.Reason}). Controleer of dit echt de juiste app is voor je verdergaat.",
            MatchStatus.NoShortcut =>
                "\n\nLET OP: er is geen Start Menu-snelkoppeling gevonden die bij deze naam past. Controleer dat dit de juiste registry-entry is voor je verdergaat.",
            _ => string.Empty
        };

        var confirmed = MessageBox.Show(this,
            $"'{selected.App.DisplayName}' de-installeren?\n\nUninstallString:\n{uninstallString}{warning}\n\nDit start de uninstaller van de app zelf en kan niet ongedaan gemaakt worden.",
            "Bevestig uninstall", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (confirmed != MessageBoxResult.Yes)
            return;

        try
        {
            new UninstallLauncher().Launch(uninstallString);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Kon uninstaller niet starten:\n{ex.Message}",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}