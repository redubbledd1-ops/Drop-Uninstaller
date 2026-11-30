using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Data;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class MainWindow : Window
{
    private readonly ICollectionView _resultsView;
    private readonly List<InstalledApp> _apps = new();
    private readonly List<AppMatchResult> _results = new();
    private readonly List<string> _deletedAppNames = new();
    private readonly AppSettings _settings = AppSettings.Load();

    public MainWindow()
    {
        InitializeComponent();

        // Dragging a file onto the .exe/shortcut ICON (desktop, taskbar, "Open with")
        // launches a new process with that path as argv[1] — no window Drop event fires
        // for that, so handle it the same way right after the window is loaded. The
        // full list window has nothing useful to show for this quick action, so keep
        // it out of the way (minimized, not full-screen in the user's face) and only
        // surface the confirm dialog itself.
        var arg = Environment.GetCommandLineArgs().Skip(1).FirstOrDefault();
        if (arg is not null)
            WindowState = WindowState.Minimized;

        AppsListView.ItemsSource = _results;
        _resultsView = CollectionViewSource.GetDefaultView(_results);
        _resultsView.Filter = FilterByName;

        Rescan();

        if (arg is "/emptyrecyclebin")
            Loaded += (_, _) => { EmptyRecycleBin(); Close(); };
        else if (arg is not null)
            Loaded += (_, _) => { ResolveAndUninstall(arg); Close(); };

        SetupJumpList();
    }

    /// Adds a "Leeg Prullenbak" task to the app's taskbar/Start right-click
    /// menu, so emptying the Recycle Bin doesn't require opening the window.
    private static void SetupJumpList()
    {
        var exePath = Environment.ProcessPath ?? Environment.GetCommandLineArgs()[0];
        var jumpList = new System.Windows.Shell.JumpList();
        jumpList.JumpItems.Add(new System.Windows.Shell.JumpTask
        {
            Title = "Leeg Prullenbak",
            ApplicationPath = exePath,
            Arguments = "/emptyrecyclebin",
            IconResourcePath = exePath
        });
        System.Windows.Shell.JumpList.SetJumpList(Application.Current, jumpList);
    }

    /// Re-reads the registry and Start Menu, records any app that disappeared
    /// since the last scan as deleted, and refreshes the list.
    private void Rescan()
    {
        var previousNameByKey = _apps.ToDictionary(a => a.RegistryKeyPath, a => a.DisplayName);

        var newApps = new RegistryUninstallScanner().ScanAll().ToList();
        var newKeys = newApps.Select(a => a.RegistryKeyPath).ToHashSet();

        foreach (var (key, name) in previousNameByKey)
        {
            if (!newKeys.Contains(key) && !_deletedAppNames.Contains(name))
                _deletedAppNames.Add(name);
        }

        _apps.Clear();
        _apps.AddRange(newApps);

        var shortcuts = new ShortcutResolver().ScanStartMenu();
        var newResults = new AppShortcutMatcher().Match(_apps, shortcuts)
            .OrderBy(r => r.Status)
            .ThenBy(r => r.App.DisplayName)
            .ToList();

        _results.Clear();
        _results.AddRange(newResults);
        _resultsView.Refresh();

        var mismatches = _results.Count(r => r.Status != MatchStatus.Matched);
        Title = $"Drop Uninstaller — {_results.Count} apps, {mismatches} zonder nette match";
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e) => Rescan();

    private void OpenRecycleBinButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            new RecycleBinService().Open();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Kon Prullenbak niet openen:\n{ex.Message}",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void EmptyRecycleBinButton_Click(object sender, RoutedEventArgs e) => EmptyRecycleBin();

    private void EmptyRecycleBin()
    {
        var confirmed = MessageBox.Show(this,
            "Prullenbak definitief legen?\n\nAlle bestanden erin worden permanent verwijderd en kunnen niet worden teruggehaald.",
            "Bevestig legen Prullenbak", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (confirmed != MessageBoxResult.Yes)
            return;

        try
        {
            new RecycleBinService().Empty();
            MessageBox.Show(this, "Prullenbak geleegd.", "Drop Uninstaller",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Kon Prullenbak niet legen:\n{ex.Message}",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeletedAppsButton_Click(object sender, RoutedEventArgs e)
    {
        var text = _deletedAppNames.Count == 0
            ? "Nog geen apps als verwijderd geregistreerd (pas zichtbaar na een Vernieuw-klik als de registry-entry echt weg is)."
            : string.Join("\n", _deletedAppNames);

        MessageBox.Show(this, text, "Verwijderde apps deze sessie", MessageBoxButton.OK, MessageBoxImage.Information);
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

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        var dropped = paths.FirstOrDefault();
        if (dropped is not null)
            ResolveAndUninstall(dropped);
    }

    private void ResolveAndUninstall(string dropped)
    {
        // Only .exe/.lnk drops are treated as "this looks like a program" —
        // everything else (documents, random files, folders, ...) is just
        // deleted straight to the Recycle Bin, no registry lookup involved.
        var looksLikeProgram = dropped.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                dropped.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

        if (!looksLikeProgram)
        {
            DeleteDroppedFile(dropped);
            return;
        }

        var targetPath = dropped;
        if (dropped.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                targetPath = new ShortcutResolver().Resolve(dropped).TargetPath;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Kon snelkoppeling niet lezen:\n{ex.Message}",
                    "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
        }

        var match = new PathAppMatcher().FindBestMatch(targetPath, _apps);
        if (match is null)
        {
            MessageBox.Show(this,
                $"Dit lijkt een programma, maar er is geen passende registry-installatie voor gevonden:\n{targetPath}\n\nAutomatisch uninstallen is hiervoor niet mogelijk.",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var row = _results.FirstOrDefault(r => r.App.RegistryKeyPath == match.App.RegistryKeyPath);
        if (row is null)
            return;

        SearchBox.Text = string.Empty;
        AppsListView.SelectedItem = row;
        AppsListView.ScrollIntoView(row);

        TryUninstall(row);
    }

    private void DeleteDroppedFile(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));

        if (!_settings.InstantDeleteNonPrograms)
        {
            var confirmed = MessageBox.Show(this,
                $"'{name}' naar de Prullenbak verplaatsen?",
                "Bevestig verwijderen", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

            if (confirmed != MessageBoxResult.Yes)
                return;
        }

        try
        {
            FileRecycler.RecycleToBin(path);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Kon '{name}' niet verwijderen:\n{ex.Message}",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        new SettingsWindow(_settings) { Owner = this }.ShowDialog();
    }

    private void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppsListView.SelectedItem is not AppMatchResult selected)
        {
            MessageBox.Show(this, "Selecteer eerst een app.", "Drop Uninstaller",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        TryUninstall(selected);
    }

    private void TryUninstall(AppMatchResult selected)
    {
        var uninstallString = selected.App.UninstallString ?? selected.App.QuietUninstallString;
        if (string.IsNullOrWhiteSpace(uninstallString))
        {
            MessageBox.Show(this, $"'{selected.App.DisplayName}' heeft geen UninstallString in de registry.",
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var runningProcess = new RunningProcessChecker().FindRunningProcess(selected.App);
        if (runningProcess is not null)
        {
            var closeFirst = MessageBox.Show(this,
                $"'{selected.App.DisplayName}' lijkt nog actief te zijn (proces '{runningProcess.ProcessName}', PID {runningProcess.Id}).\n\n" +
                "Ja = proberen netjes te sluiten en dan verdergaan.\nNee = toch doorgaan terwijl het nog draait (kan resten/corrupte state achterlaten).\nAnnuleren = stoppen.",
                "Programma draait nog", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);

            if (closeFirst == MessageBoxResult.Cancel)
                return;

            if (closeFirst == MessageBoxResult.Yes)
            {
                try
                {
                    runningProcess.CloseMainWindow();
                    if (!runningProcess.WaitForExit(5000))
                    {
                        MessageBox.Show(this,
                            $"'{selected.App.DisplayName}' sluit niet binnen 5 seconden. Sluit het handmatig en probeer opnieuw.",
                            "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this,
                        $"Kon het programma niet sluiten:\n{ex.Message}\n\nSluit het handmatig en probeer opnieuw.",
                        "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }
        }

        if (!_settings.InstantUninstall)
        {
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
        }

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
