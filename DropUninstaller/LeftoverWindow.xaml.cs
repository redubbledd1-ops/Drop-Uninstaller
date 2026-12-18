using System.Threading.Tasks;
using System.Windows;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller;

/// Shown after an uninstall finished and LeftoverScanner found folders or
/// registry keys that look like they belonged to it. Nothing is ticked
/// beforehand — every deletion is an explicit choice per item.
public partial class LeftoverWindow : Window
{
    public sealed class Row
    {
        public required LeftoverItem Item { get; init; }
        public bool IsChecked { get; set; }
        public string Path => Item.Path;
        public required string KindLabel { get; init; }
        public required string AdminLabel { get; init; }
    }

    private readonly List<Row> _rows;
    private readonly bool _dark;

    private LeftoverWindow(Window? owner, string appName, IReadOnlyList<LeftoverItem> items, bool dark,
        ForcedRemoval.Plan? forced = null)
    {
        InitializeComponent();
        if (owner is not null)
        {
            Owner = owner;
        }
        else
        {
            // Quick action (drop onto the icon): no main window to sit on,
            // so centre on screen, stay in front and get a taskbar button.
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ShowInTaskbar = true;
            Topmost = true;
        }
        _dark = dark;

        Title = AppLocalization.T("Resten gevonden", "Leftovers found");
        HeaderText.Text = AppLocalization.T(
            $"'{appName}' is verwijderd, maar deze mappen en registry-sleutels lijken er nog van over te zijn. Vink aan wat je wilt opruimen — controleer elk pad, want de herkenning gaat alleen op naam.",
            $"'{appName}' was uninstalled, but these folders and registry keys look like they were left behind by it. Tick what you want to clean up — check each path, since they're recognised by name only.");
        SelectAllCheckBox.Content = AppLocalization.T("Alles selecteren", "Select all");
        FooterText.Text = AppLocalization.T(
            $"Mappen gaan naar de Prullenbak. Van registry-sleutels wordt eerst een back-up (.reg) gemaakt in {LeftoverRemover.BackupFolder} — dubbelklik zo'n bestand om de sleutel terug te zetten.",
            $"Folders go to the Recycle Bin. Registry keys are first backed up (.reg) to {LeftoverRemover.BackupFolder} — double-click such a file to restore the key.");
        DeleteButton.Content = AppLocalization.T("Geselecteerde verwijderen", "Delete selected");
        CloseButton.Content = AppLocalization.T("Niets verwijderen", "Delete nothing");

        if (forced is not null)
        {
            Title = AppLocalization.T("Geforceerd verwijderen", "Force remove");
            var header = AppLocalization.T(
                $"Dit verwijdert '{appName}' zonder zijn eigen uninstaller. Aangevinkt: de installatiemap, de vermelding in de programmalijst en de snelkoppeling. Daaronder, niet aangevinkt, mogelijke resten op naam — controleer die paden.\n\nServices, drivers of systeemonderdelen die het programma heeft geïnstalleerd worden hiermee niet opgeruimd.",
                $"This removes '{appName}' without its own uninstaller. Ticked: the install folder, its entry in the programs list and its shortcut. Below, unticked, possible leftovers recognised by name — check those paths.\n\nServices, drivers or system components the program installed are not cleaned up by this.");
            if (forced.InstallFolderNote is { } reason)
                header += "\n\n" + reason;
            HeaderText.Text = header;
        }

        _rows = items.Select(item => new Row
        {
            Item = item,
            IsChecked = forced?.Preselected.Contains(item) ?? false,
            KindLabel = item.Kind switch
            {
                LeftoverKind.Folder => AppLocalization.T("Map", "Folder"),
                LeftoverKind.File => AppLocalization.T("Bestand", "File"),
                _ => AppLocalization.T("Registry", "Registry")
            },
            AdminLabel = LeftoverRemover.NeedsAdmin(item) ? AppLocalization.T("(beheerder)", "(admin)") : ""
        }).ToList();
        ItemsList.ItemsSource = _rows;
        UpdateButtons();

        TitleBar.Apply(this, dark);
    }

    public static void Show(Window owner, string appName, IReadOnlyList<LeftoverItem> items, bool dark) =>
        new LeftoverWindow(owner, appName, items, dark).ShowDialog();

    public static void ShowForced(Window owner, string appName, ForcedRemoval.Plan plan, bool dark) =>
        new LeftoverWindow(owner, appName, plan.Items, dark, plan).ShowDialog();

    public static void ShowStandalone(string appName, IReadOnlyList<LeftoverItem> items, bool dark) =>
        new LeftoverWindow(null, appName, items, dark).ShowDialog();

    private void UpdateButtons()
    {
        var checkedCount = _rows.Count(r => r.IsChecked);
        DeleteButton.IsEnabled = checkedCount > 0;
        SelectAllCheckBox.IsChecked = checkedCount == 0 ? false : checkedCount == _rows.Count ? true : null;
    }

    private void ItemCheckBox_Click(object sender, RoutedEventArgs e) => UpdateButtons();

    private void SelectAllCheckBox_Click(object sender, RoutedEventArgs e)
    {
        var check = _rows.Any(r => !r.IsChecked);
        foreach (var row in _rows)
            row.IsChecked = check;
        ItemsList.Items.Refresh();
        UpdateButtons();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();

    private async void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        var selected = _rows.Where(r => r.IsChecked).Select(r => r.Item).ToList();
        var adminItems = selected.Where(LeftoverRemover.NeedsAdmin).ToList();
        var userItems = selected.Except(adminItems).ToList();

        DeleteButton.IsEnabled = false;
        CloseButton.IsEnabled = false;

        var problems = LeftoverRemover.Remove(userItems)
            .Select(f => $"{f.Item.Path}: {f.Reason}")
            .ToList();

        if (adminItems.Count > 0)
        {
            var go = ConfirmDialog.Show(this,
                AppLocalization.T(
                    $"{adminItems.Count} item(s) staan op een plek waar beheerdersrechten voor nodig zijn (Program Files, ProgramData of HKEY_LOCAL_MACHINE). Windows vraagt daarvoor één keer toestemming.\n\nDoorgaan?",
                    $"{adminItems.Count} item(s) are in a location that needs administrator rights (Program Files, ProgramData or HKEY_LOCAL_MACHINE). Windows will ask for permission once.\n\nContinue?"),
                AppLocalization.T("Beheerdersrechten nodig", "Administrator rights needed"),
                AppLocalization.T("Doorgaan", "Continue"),
                AppLocalization.T("Overslaan", "Skip"), _dark);

            if (go)
            {
                try
                {
                    var remaining = await Task.Run(() => LeftoverRemover.RemoveElevated(adminItems));
                    problems.AddRange(remaining.Select(item => $"{item.Path}: {AppLocalization.T("nog aanwezig", "still present")}"));
                }
                catch (OperationCanceledException)
                {
                    problems.AddRange(adminItems.Select(item => $"{item.Path}: {AppLocalization.T("geen toestemming gegeven", "permission not given")}"));
                }
                catch (Exception ex)
                {
                    problems.AddRange(adminItems.Select(item => $"{item.Path}: {ex.Message}"));
                }
            }
            else
            {
                problems.AddRange(adminItems.Select(item => $"{item.Path}: {AppLocalization.T("overgeslagen", "skipped")}"));
            }
        }

        if (problems.Count > 0)
        {
            MessageBox.Show(this,
                AppLocalization.T($"Niet alles is verwijderd:\n\n{string.Join("\n", problems)}",
                    $"Not everything was removed:\n\n{string.Join("\n", problems)}"),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Close();
    }
}
