using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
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
        public string Path => Item.Display;
        public required string KindLabel { get; init; }
        public required string AdminLabel { get; init; }
    }

    private readonly List<Row> _rows;
    private readonly bool _dark;
    private readonly string _appName;
    private readonly bool _forced;
    private readonly AppSettings? _settings;

    private LeftoverWindow(Window? owner, string appName, IReadOnlyList<LeftoverItem> items, bool dark,
        ForcedRemoval.Plan? forced = null, IReadOnlySet<LeftoverItem>? preselected = null, AppSettings? settings = null)
    {
        InitializeComponent();
        _appName = appName;
        _forced = forced is not null;
        _settings = settings;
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
        HeaderText.Text = AppLocalization.TF(
            "'{0}' is verwijderd, maar dit lijkt er nog van over te zijn: mappen, registry-sleutels, diensten, taken, opstartitems of firewallregels. Vink aan wat je wilt opruimen — controleer elk item. Aangevinkt is wat duidelijk erbij hoort, zoals items die wijzen naar een bestand dat niet meer bestaat.",
            "'{0}' was uninstalled, but these look like they were left behind by it: folders, registry keys, services, tasks, startup entries or firewall rules. Tick what you want to clean up — check each item. Ticked is what clearly belongs to it, such as items pointing at a file that no longer exists.",
            appName);
        SelectAllCheckBox.Content = AppLocalization.T("Alles selecteren", "Select all");
        FooterText.Text = AppLocalization.TF(
            "Mappen gaan naar de Prullenbak. Van registry-sleutels, diensten, opstartitems en firewallregels wordt eerst een back-up (.reg) gemaakt in {0}, van taken een .xml — dubbelklik een .reg-bestand om het terug te zetten.",
            "Folders go to the Recycle Bin. Registry keys, services, startup entries and firewall rules are first backed up (.reg) to {0}, tasks as .xml — double-click a .reg file to restore it.",
            LeftoverRemover.BackupFolder);
        DeleteButton.Content = AppLocalization.T("Geselecteerde verwijderen", "Delete selected");
        CloseButton.Content = AppLocalization.T("Niets verwijderen", "Delete nothing");

        if (forced is not null)
        {
            Title = AppLocalization.T("Geforceerd verwijderen", "Force remove");
            var header = AppLocalization.TF(
                "Dit verwijdert '{0}' zonder zijn eigen uninstaller. Aangevinkt: de installatiemap, de vermelding in de programmalijst, de snelkoppeling, en diensten, taken en dergelijke die naar de installatiemap of naar een verdwenen bestand wijzen. Daaronder, niet aangevinkt, mogelijke resten — controleer die.\n\nDiensten, drivers, taken, opstartitems en firewallregels van het programma staan er ook bij. Een driver of een meegeïnstalleerd programma wordt nooit vanzelf aangevinkt.",
                "This removes '{0}' without its own uninstaller. Ticked: the install folder, its entry in the programs list, its shortcut, and services, tasks and the like that point at the install folder or at a file that no longer exists. Below, unticked, possible leftovers — check those.\n\nThe program's services, drivers, tasks, startup entries and firewall rules are listed too. A driver or a program installed along with it is never ticked by itself.",
                appName);
            if (forced.InstallFolderNote is { } reason)
                header += "\n\n" + reason;
            HeaderText.Text = header;

            RestorePointCheckBox.Content = AppLocalization.T(
                "Eerst een Windows-herstelpunt maken (aanbevolen)",
                "Create a Windows restore point first (recommended)");
            RestorePointCheckBox.IsChecked = settings?.RestorePointBeforeForce ?? true;
            RestorePointCheckBox.Visibility = Visibility.Visible;
        }

        _rows = items.Select(item => new Row
        {
            Item = item,
            IsChecked = (forced?.Preselected ?? preselected)?.Contains(item) ?? false,
            KindLabel = item.Kind switch
            {
                LeftoverKind.Folder => AppLocalization.T("Map", "Folder"),
                LeftoverKind.File => AppLocalization.T("Bestand", "File"),
                LeftoverKind.RegistryValue => AppLocalization.T("Opstartitem", "Startup entry"),
                LeftoverKind.Service => AppLocalization.T("Dienst", "Service"),
                LeftoverKind.ScheduledTask => AppLocalization.T("Taak", "Task"),
                LeftoverKind.FirewallRule => AppLocalization.T("Firewall", "Firewall"),
                LeftoverKind.DriverPackage => AppLocalization.T("Driver", "Driver"),
                LeftoverKind.Program => AppLocalization.T("Programma", "Program"),
                _ => AppLocalization.T("Registry", "Registry")
            },
            AdminLabel = LeftoverRemover.NeedsAdmin(item) ? AppLocalization.T("(beheerder)", "(admin)") : ""
        }).ToList();
        ItemsList.ItemsSource = _rows;
        UpdateButtons();

        TitleBar.Apply(this, dark);
    }

    public static void Show(Window owner, string appName, IReadOnlyList<LeftoverItem> items, bool dark,
        IReadOnlySet<LeftoverItem>? preselected = null) =>
        new LeftoverWindow(owner, appName, items, dark, preselected: preselected).ShowDialog();

    public static void ShowForced(Window owner, string appName, ForcedRemoval.Plan plan, bool dark, AppSettings settings) =>
        new LeftoverWindow(owner, appName, plan.Items, dark, plan, settings: settings).ShowDialog();

    public static void ShowStandalone(string appName, IReadOnlyList<LeftoverItem> items, bool dark,
        IReadOnlySet<LeftoverItem>? preselected = null) =>
        new LeftoverWindow(null, appName, items, dark, preselected: preselected).ShowDialog();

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

        // A restore point before anything is removed — only for a forced
        // removal, which goes around the program's own uninstaller.
        if (_forced && RestorePointCheckBox.IsChecked == true)
        {
            if (_settings is not null && !_settings.RestorePointBeforeForce)
            {
                _settings.RestorePointBeforeForce = true;
                _settings.Save();
            }

            string? why;
            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                why = await Task.Run(() => CleanupLogs.CreateRestorePoint($"Drop Uninstaller: {_appName}"));
            }
            catch (OperationCanceledException)
            {
                why = AppLocalization.T("geen toestemming gegeven", "permission not given");
            }
            catch (Exception ex)
            {
                why = ex.Message;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            if (why is not null && !ConfirmDialog.Show(this,
                    AppLocalization.TF("Er is geen herstelpunt gemaakt: {0}\n\nToch doorgaan zonder herstelpunt?",
                        "No restore point was made: {0}\n\nContinue without a restore point?", why),
                    AppLocalization.T("Geen herstelpunt", "No restore point"),
                    AppLocalization.T("Doorgaan", "Continue"),
                    AppLocalization.T("Annuleren", "Cancel"), _dark))
            {
                DeleteButton.IsEnabled = true;
                CloseButton.IsEnabled = true;
                return;
            }
        }
        else if (_forced && _settings is not null && _settings.RestorePointBeforeForce)
        {
            _settings.RestorePointBeforeForce = false;
            _settings.Save();
        }

        var failures = LeftoverRemover.Remove(userItems);
        var failed = new HashSet<LeftoverItem>(failures.Select(f => f.Item));
        var problems = failures
            .Select(f => $"{f.Item.Display}: {f.Reason}")
            .ToList();

        if (adminItems.Count > 0)
        {
            var go = ConfirmDialog.Show(this,
                AppLocalization.TF(
                    "{0} item(s) hebben beheerdersrechten nodig (Program Files, ProgramData, HKEY_LOCAL_MACHINE, diensten, taken, firewall of drivers). Windows vraagt daarvoor één keer toestemming.\n\nDoorgaan?",
                    "{0} item(s) need administrator rights (Program Files, ProgramData, HKEY_LOCAL_MACHINE, services, tasks, firewall or drivers). Windows will ask for permission once.\n\nContinue?",
                    adminItems.Count),
                AppLocalization.T("Beheerdersrechten nodig", "Administrator rights needed"),
                AppLocalization.T("Doorgaan", "Continue"),
                AppLocalization.T("Overslaan", "Skip"), _dark);

            if (go)
            {
                try
                {
                    var remaining = await Task.Run(() => LeftoverRemover.RemoveElevated(adminItems));
                    failed.UnionWith(remaining);
                    problems.AddRange(remaining.Select(item => $"{item.Display}: {AppLocalization.T("nog aanwezig", "still present")}"));
                }
                catch (OperationCanceledException)
                {
                    failed.UnionWith(adminItems);
                    problems.AddRange(adminItems.Select(item => $"{item.Display}: {AppLocalization.T("geen toestemming gegeven", "permission not given")}"));
                }
                catch (Exception ex)
                {
                    failed.UnionWith(adminItems);
                    problems.AddRange(adminItems.Select(item => $"{item.Display}: {ex.Message}"));
                }
            }
            else
            {
                failed.UnionWith(adminItems);
                problems.AddRange(adminItems.Select(item => $"{item.Display}: {AppLocalization.T("overgeslagen", "skipped")}"));
            }
        }

        // What was removed and where its backup is, so the whole cleanup
        // can be undone later (Deleted tab > right-click).
        CleanupLogs.Save(new CleanupLog
        {
            AppName = _appName,
            TimeUtc = DateTime.UtcNow,
            Forced = _forced,
            Items = selected.Select(item => new CleanupLogItem
            {
                Kind = item.Kind,
                Path = item.Path,
                Name = item.Name,
                Outcome = failed.Contains(item) ? "failed" : "removed",
                Backup = LeftoverRemover.BackupOf.TryGetValue(item, out var backup) ? backup : null
            }).ToList()
        });

        if (problems.Count > 0)
        {
            MessageBox.Show(this,
                AppLocalization.TF("Niet alles is verwijderd:\n\n{0}",
                    "Not everything was removed:\n\n{0}", string.Join("\n", problems)),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        Close();
    }
}
