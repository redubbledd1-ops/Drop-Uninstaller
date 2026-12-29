using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Threading.Tasks;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class MainWindow : Window
{
    public static readonly DependencyProperty RecycleIconSizeProperty =
        DependencyProperty.Register(nameof(RecycleIconSize), typeof(double), typeof(MainWindow), new PropertyMetadata(48.0));

    /// Bound by RecycleIconsTemplate so the icon glyph scales live as the
    /// Recycle Bin's icon-view size is changed (Ctrl+scroll or the View menu).
    public double RecycleIconSize
    {
        get => (double)GetValue(RecycleIconSizeProperty);
        set => SetValue(RecycleIconSizeProperty, value);
    }

    private readonly ICollectionView _resultsView;
    private ColumnSet _appsColumns = null!;
    private ColumnSet _binColumns = null!;
    private ColumnSet _deletedColumns = null!;
    private readonly List<InstalledApp> _apps = new();
    private readonly List<AppMatchResult> _results = new();
    private readonly AppSettings _settings = AppSettings.Load();
    private List<RecycleBinItem> _recycleBinItems = new();

    public MainWindow()
    {
        AppLocalization.Apply(_settings.Language);
        AppDisplayOptions.Apply(_settings.ShowFileExtensions);

        InitializeComponent();
        ApplyWindowBounds();
        SetupColumns();
        ToolbarPanel.SizeChanged += (_, _) => UpdateToolbarTextVisibility();
        ApplyLanguageTexts();
        ApplyTheme();

        MarqueeSelection.Attach(RecycleBinDetailsHost, RecycleBinListView);
        MarqueeSelection.Attach(RecycleBinIconsHost, RecycleBinIconsView);
        AttachRecycleBinDrag(RecycleBinListView);
        AttachRecycleBinDrag(RecycleBinIconsView);

        // Ticks every second and only actually refreshes once that many
        // seconds have passed — lets the configured interval (Settings,
        // AppSettings.AutoRefreshIntervalSeconds) change at any time without
        // needing to recreate or reconfigure the timer itself.
        _autoRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _autoRefreshTimer.Tick += AutoRefreshTimer_Tick;
        _autoRefreshTimer.Start();

        // Dragging a file onto the .exe/shortcut ICON (desktop, taskbar, "Open with")
        // launches a new process with that path as argv[1] — no window Drop event fires
        // for that, so handle it the same way right after the window is loaded. The
        // full list window has nothing useful to show for this quick action, so keep
        // it out of the way (minimized, not full-screen in the user's face) and only
        // surface the confirm dialog itself.
        var arg = Environment.GetCommandLineArgs().Skip(1)
            .FirstOrDefault(a => !a.Equals(BackgroundHost.BackgroundArg, StringComparison.OrdinalIgnoreCase));
        if (arg is not null)
            WindowState = WindowState.Minimized;
        if (arg is "/emptyrecyclebin")
            ShowInTaskbar = false;

        StartedInBackground = arg is null && _settings.BackgroundService &&
            Environment.GetCommandLineArgs().Skip(1).Any(a => a.Equals(BackgroundHost.BackgroundArg, StringComparison.OrdinalIgnoreCase));

        // A shutdown/logoff must never be blocked by "close = hide to tray".
        Application.Current.SessionEnding += (_, _) => _reallyExit = true;

        AppsListView.ItemsSource = _results;
        _resultsView = CollectionViewSource.GetDefaultView(_results);
        _resultsView.Filter = FilterByName;
        ApplyAppsSort();
        _appsFilterReady = true;

        // ActualWidth is still 0 before the window is first rendered, so
        // the real layout decision needs to happen once it actually is.
        Loaded += (_, _) => UpdateAppsCategoryLayout();

        // The dropdown occasionally opens upward instead of below the
        // control — force it to always drop down underneath, same as
        // every ComboBox in SettingsWindow.
        AppsCategoryComboBox.Loaded += (_, _) =>
        {
            // Named "PART_Popup" in the shared ComboBox template
            // (Styles/Theme.xaml); "Popup" is only tried as a fallback.
            var popup = AppsCategoryComboBox.Template.FindName("PART_Popup", AppsCategoryComboBox) as System.Windows.Controls.Primitives.Popup
                ?? AppsCategoryComboBox.Template.FindName("Popup", AppsCategoryComboBox) as System.Windows.Controls.Primitives.Popup;
            if (popup is not null)
                popup.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        };

        // A quick drop-onto-icon of a plain file (not a program) never needs
        // the registry/Start Menu scan at all — skip it so a simple delete
        // stays instant instead of paying for a full rescan first.
        var needsAppList = arg is null || LooksLikeProgram(arg);
        // (Started at login in the background there's nobody to show it to —
        // the Activated handler below rescans when the window is first opened.)
        if (needsAppList && arg is null && !StartedInBackground)
            Rescan();

        if (arg is null)
        {
            // The app window often sits in the background while the external
            // uninstaller runs; rescan whenever it regains focus so the list
            // reflects a just-finished uninstall without needing a restart.
            // Only wired up when the window is actually being browsed — doing
            // this for a one-shot quick action would just add latency to it.
            Activated += (_, _) => Rescan();
        }

        if (arg is "/emptyrecyclebin")
            Loaded += async (_, _) => { await EmptyBinOneShotAsync(); Close(); };
        else if (arg is "/setcontextmenu=1" or "/setcontextmenu=0")
        {
            // Used by the installer's post-install step, run silently with
            // the chosen task's checked state — no window ever shows.
            var enabled = arg == "/setcontextmenu=1";
            Loaded += (_, _) => { ContextMenuIntegration.SetEnabled(enabled); ContextMenuIntegration.EnsureEmptyBinVerb(); Close(); };
        }
        else if (arg is not null && needsAppList)
        {
            // This drop looks like a program, so matching it needs `_apps`
            // populated first — Rescan() runs in the background (see its own
            // comment), so without waiting for it here every quick drop-onto-
            // icon used to see an empty app list and come back "unmatched",
            // no matter what was actually installed.
            _isQuickAction = true;
            Loaded += async (_, _) => { await RescanAsync(); await ResolveAndUninstall(arg); await FinishQuickActionAsync(); };
        }
        else if (arg is not null)
        {
            _isQuickAction = true;
            Loaded += async (_, _) => { await ResolveAndUninstall(arg); await FinishQuickActionAsync(); };
        }
        else
        {
            MainTabControl.SelectedItem = _settings.StartPage == "recyclebin" ? RecycleBinTab : AppsTab;
            if (_settings.StartPage == "recyclebin" && !StartedInBackground)
                RefreshRecycleBinList();

            // Keep the registry entry in sync with the saved setting on every
            // normal launch (cheap, idempotent) — only here, never on the
            // quick one-shot uninstall path, to keep that path instant.
            ContextMenuIntegration.SetEnabled(_settings.ContextMenuUninstall);

            // Same reasoning as the context-menu sync above: only a normal
            // launch (no drop-to-delete argument) should ever show this.
            // Started at login without a window (background service), the
            // question waits until the window is first opened from the tray.
            if (StartedInBackground)
                _updateCheckPending = true;
            else
                CheckForUpdatesOnStartup();

            StartAutoDelete();
            StartBinIcon();
            ApplyBackgroundService();
            EnsureEmptyBinVerb();
            CleanLegacyHistory();
            _ = Task.Run(RecycleBinDrag.CleanStale);
            CheckStartupNotifications();
        }

        ApplyRecycleBinViewMode();
        SetupJumpList();
    }

    private static bool LooksLikeProgram(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    /// Header buttons (click = sort) and the right-click "show/hide columns"
    /// menu of the three lists. Built before the first ApplyLanguageTexts.
    private void SetupColumns()
    {
        _appsColumns = new ColumnSet("Apps", AppsListView, _settings, SetAppsSort, new[]
        {
            new ColumnSet.Col { Id = "Icon", Column = IconColumn, Hideable = false },
            new ColumnSet.Col { Id = "Name", Column = NameColumn, SortKey = "App.DisplayName", Hideable = false },
            new ColumnSet.Col { Id = "Status", Column = StatusColumn, SortKey = "Status" },
            new ColumnSet.Col { Id = "InstallLocation", Column = InstallLocationColumn, SortKey = "App.InstallLocation" },
            new ColumnSet.Col { Id = "Shortcut", Column = ShortcutColumn, SortKey = "Shortcut.TargetPath" },
            new ColumnSet.Col { Id = "Reason", Column = ReasonColumn, SortKey = "Reason" }
        });

        _binColumns = new ColumnSet("Bin", RecycleBinListView, _settings, SetRecycleBinSort, new[]
        {
            new ColumnSet.Col { Id = "Icon", Column = BinIconColumn, Hideable = false },
            new ColumnSet.Col { Id = "Name", Column = BinNameColumn, SortKey = "Name", Hideable = false },
            new ColumnSet.Col { Id = "Location", Column = BinLocationColumn, SortKey = "OriginalLocation" },
            new ColumnSet.Col { Id = "DeletedAt", Column = BinDeletedAtColumn, SortKey = "DeletedAt" },
            new ColumnSet.Col { Id = "Size", Column = BinSizeColumn, SortKey = "Size" }
        });
        _binColumns.SetSort(_settings.RecycleBinSortBy, _settings.RecycleBinSortDescending);

        _deletedColumns = new ColumnSet("Deleted", DeletedAppsListView, _settings, SetDeletedAppsSort, new[]
        {
            new ColumnSet.Col { Id = "Icon", Column = DeletedIconColumn, Hideable = false },
            new ColumnSet.Col { Id = "Kind", Column = DeletedKindColumn, SortKey = "Kind" },
            new ColumnSet.Col { Id = "Name", Column = DeletedNameColumn, SortKey = "Name", Hideable = false },
            new ColumnSet.Col { Id = "DeletedAt", Column = DeletedAtColumn, SortKey = "DeletedAt" }
        });
        _deletedColumns.SetSort(_settings.DeletedAppsSortBy, _settings.DeletedAppsSortDescending);
    }

    /// Header click on the Applications list. Same click again flips the
    /// direction; the list's own default order (status, then name) applies
    /// until a header has been clicked.
    private void SetAppsSort(string key)
    {
        _settings.AppsSortDescending = _settings.AppsSortBy == key && !_settings.AppsSortDescending;
        _settings.AppsSortBy = key;
        _settings.Save();
        ApplyAppsSort();
    }

    private void ApplyAppsSort()
    {
        var by = _settings.AppsSortBy;

        // A custom comparer instead of SortDescriptions: some columns
        // (shortcut target) are legitimately empty for Store apps, which
        // property-path sorting handles badly.
        if (_resultsView is ListCollectionView view)
            view.CustomSort = string.IsNullOrEmpty(by) ? null : new AppsComparer(by, _settings.AppsSortDescending);

        _appsColumns.SetSort(string.IsNullOrEmpty(by) ? null : by, _settings.AppsSortDescending);
    }

    private sealed class AppsComparer : System.Collections.IComparer
    {
        private readonly string _by;
        private readonly bool _descending;

        public AppsComparer(string by, bool descending)
        {
            _by = by;
            _descending = descending;
        }

        private static int Text(string? x, string? y) =>
            StringComparer.CurrentCultureIgnoreCase.Compare(x ?? "", y ?? "");

        public int Compare(object? x, object? y)
        {
            if (x is not AppMatchResult a || y is not AppMatchResult b)
                return 0;

            var result = _by switch
            {
                "Status" => ((int)a.Status).CompareTo((int)b.Status),
                "App.InstallLocation" => Text(a.App.InstallLocation, b.App.InstallLocation),
                "Shortcut.TargetPath" => Text(a.Shortcut?.TargetPath, b.Shortcut?.TargetPath),
                "Reason" => Text(a.Reason, b.Reason),
                _ => Text(a.App.DisplayName, b.App.DisplayName)
            };

            if (_descending)
                result = -result;

            return result != 0 ? result : Text(a.App.DisplayName, b.App.DisplayName);
        }
    }

    private void ApplyLanguageTexts()
    {
        var t = AppLocalization.T;

        SearchBox.ToolTip = t("Zoek op naam...", "Search by name...");
        HintText.Text = t("Sleep een .lnk of .exe hierheen om de bijpassende registry-entry te vinden",
            "Drop a .lnk or .exe here to find the matching registry entry");

        _appsColumns.SetText("Icon", t("Icoon", "Icon"));
        _appsColumns.SetText("Name", t("Naam", "Name"));
        _appsColumns.SetText("Status", "Status");
        _appsColumns.SetText("InstallLocation", t("Installatiemap", "Install location"));
        _appsColumns.SetText("Shortcut", t("Snelkoppeling-doel", "Shortcut target"));
        _appsColumns.SetText("Reason", t("Reden", "Reason"));
        _appsColumns.TextsChanged();

        AppsTab.Header = t("Applicaties", "Applications");

        AppsCategoryLabel.Text = t("Weergeven:", "Show:");
        AppsCategoryAllItem.Content = t("Alle applicaties", "All applications");
        AppsCategoryStoreItem.Content = t("Microsoft Store", "Microsoft Store");
        AppsCategoryOtherItem.Content = t("Overige applicaties", "Other applications");

        AppsCategoryAllButton.Content = AppsCategoryAllItem.Content;
        AppsCategoryStoreButton.Content = AppsCategoryStoreItem.Content;
        AppsCategoryOtherButton.Content = AppsCategoryOtherItem.Content;

        // Button label lengths just changed, which can change whether the
        // segmented row still fits — re-evaluate the layout.
        UpdateAppsCategoryLayout();
        RecycleBinTab.Header = t("Prullenbak", "Recycle Bin");
        DeletedAppsTab.Header = t("Verwijderd", "Deleted");

        _deletedColumns.SetText("Kind", t("Type", "Type"));
        _deletedColumns.SetText("Name", t("Naam", "Name"));
        _deletedColumns.SetText("DeletedAt", t("Verwijderd op", "Deleted at"));
        _deletedColumns.TextsChanged();

        CopyDeletedNameMenuItem.Header = t("Kopieer naam", "Copy name");
        CopyDeletedOldPathMenuItem.Header = t("Kopieer oud adres", "Copy old address");
        OpenDeletedOldPathMenuItem.Header = t("Open oud adres", "Open old address");
        DeletedAppsPropertiesMenuItem.Header = t("Eigenschappen", "Properties");
        UndoCleanupMenuItem.Header = t("Opruiming ongedaan maken", "Undo cleanup");

        DeletedAppsSortMenuItem.Header = t("Sorteren", "Sort by");
        SortByDeletedAtTypeMenuItem.Header = t("Type", "Type");
        SortByDeletedAtDateMenuItem.Header = t("Datum", "Date");

        _binColumns.SetText("Name", t("Naam", "Name"));
        _binColumns.SetText("Location", t("Oorspronkelijke locatie", "Original location"));
        _binColumns.SetText("DeletedAt", t("Verwijderd op", "Deleted at"));
        _binColumns.SetText("Size", t("Grootte", "Size"));
        _binColumns.TextsChanged();

        RestoreSelectedMenuItem.Header = t("Terugzetten", "Restore");
        DeleteSelectedMenuItem.Header = t("Verwijderen", "Delete");
        RecycleBinPropertiesMenuItem.Header = t("Eigenschappen", "Properties");

        CreateDesktopShortcutMenuItem.Header = t("Snelkoppeling Bureaublad", "Create Desktop Shortcut");
        OpenAppMenuItem.Header = t("Open", "Open");
        CopyAppAddressMenuItem.Header = t("Kopieer adres", "Copy address");
        OpenAppLocationMenuItem.Header = t("Open locatie", "Open location");
        DeleteAppMenuItem.Header = t("Verwijder", "Delete");
        ForceRemoveAppMenuItem.Header = t("Geforceerd verwijderen…", "Force remove…");
        AppPropertiesMenuItem.Header = t("Eigenschappen", "Properties");

        ViewMenuItem.Header = t("Beeld", "View");
        ViewDetailsMenuItem.Header = t("Details", "Details");
        ViewExtraLargeMenuItem.Header = t("Extra grote pictogrammen", "Extra large icons");
        ViewLargeMenuItem.Header = t("Grote pictogrammen", "Large icons");
        ViewMediumMenuItem.Header = t("Middelgrote pictogrammen", "Medium icons");
        ViewSmallMenuItem.Header = t("Kleine pictogrammen", "Small icons");

        SortMenuItem.Header = t("Sorteren", "Sort by");
        SortByNameMenuItem.Header = t("Naam", "Name");
        SortByLocationMenuItem.Header = t("Oorspronkelijke locatie", "Original location");
        SortByDeletedAtMenuItem.Header = t("Verwijderd op", "Deleted at");
        SortBySizeMenuItem.Header = t("Grootte", "Size");

        OpenRecycleBinButtonText.Text = t("Prullenbak openen", "Open Recycle Bin");
        EmptyRecycleBinButtonText.Text = t("Prullenbak legen", "Empty Recycle Bin");
        SettingsButtonText.Text = t("Instellingen", "Settings");
        RefreshButtonText.Text = t("Vernieuwen", "Refresh");

        OpenRecycleBinButton.ToolTip = OpenRecycleBinButtonText.Text;
        EmptyRecycleBinButton.ToolTip = EmptyRecycleBinButtonText.Text;
        SettingsButton.ToolTip = SettingsButtonText.Text;
        RefreshButton.ToolTip = RefreshButtonText.Text;
        UpdateTrackInstallButton();

        UpdateUninstallButtonLabel();
        UpdateToolbarTextVisibility();
        UpdateSortMenuChecks();
    }

    private void AppsListView_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateUninstallButtonLabel();

    /// Double-clicking a row opens it, same as the context menu's "Open" —
    /// only when the click actually landed on a row (not empty space below
    /// the last item or the column header), so it can't fire with a stale
    /// selection left over from before.
    private void AppsListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject) is null)
            return;

        // Same for every app, as set in Settings; right-click has both.
        if (_settings.AppsDoubleClick == "folder")
            OpenSelectedAppLocation();
        else
            StartSelectedApp();
    }

    /// Delete key uninstalls the selected app(s), same as the "Verwijder"
    /// context menu entry/toolbar button — does nothing when nothing is
    /// selected, same as those.
    private async void AppsListView_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete)
            return;

        e.Handled = true;
        await UninstallSelectedAppsAsync();
    }

    private static T? FindAncestor<T>(DependencyObject? node) where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
                return match;
            node = VisualTreeHelper.GetParent(node);
        }

        return null;
    }

    /// SelectionChanged is a bubbling event, so this handler also receives
    /// it from every list inside the tabs. Without this check, selecting a
    /// Recycle Bin item reloaded the whole list (new item objects, new
    /// ItemsSource) and thereby wiped the selection that had just been made.
    private readonly DispatcherTimer _autoRefreshTimer;
    private int _autoRefreshElapsedSeconds;

    // Auto delete (Settings > Auto delete): checked once shortly after a
    // normal launch and then every 10 minutes while the window is open.
    // Never started for the quick drop-onto-icon actions, which close
    // themselves right away.
    private DispatcherTimer? _autoDeleteTimer;
    private bool _autoDeleteRunning;

    private void StartAutoDelete()
    {
        _autoDeleteTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _autoDeleteTimer.Tick += (_, _) => RunAutoDelete();
        _autoDeleteTimer.Start();

        Loaded += (_, _) => RunAutoDelete();
    }

    // ---- Background service (system tray) ----
    // With Settings > Background service on, closing the window only hides it:
    // the app keeps running in the tray, so auto delete and the Recycle Bin
    // icon keep working. See BackgroundHost (single instance + start with
    // Windows) and TrayService (the tray icon and its menu).
    private TrayService? _tray;
    private bool _reallyExit;
    private bool _trayHintShown;
    private bool _updateCheckPending;

    /// True when this launch is the start-with-Windows one: no window.
    public bool StartedInBackground { get; }

    /// Called instead of Show() for that launch — the window is never shown
    /// until the user opens it from the tray; the timers run regardless.
    public void StartHidden()
    {
        if (_tray is null)
        {
            // Couldn't take the background role (another instance has it) —
            // just behave like a normal launch.
            Show();
            return;
        }

        // Loaded never fires for a window that isn't shown, so kick off the
        // two start-up jobs by hand.
        UpdateBinIcon(true);
        RunAutoDelete();
    }

    private void ApplyBackgroundService()
    {
        if (_settings.BackgroundService)
        {
            BackgroundHost.SetAutostart(true);

            if (_tray is null && BackgroundHost.TryBecomeOwner(() => Dispatcher.BeginInvoke(new Action(ShowFromTray))))
            {
                _tray = new TrayService(ShowFromTray, EmptyBinFromTray, ExitFromTray);
                _tray.ApplyTheme(_settings.Theme == "dark");
                UpdateBinIcon(true);
            }
        }
        else
        {
            BackgroundHost.SetAutostart(false);

            if (_tray is not null)
            {
                _tray.Dispose();
                _tray = null;
                BackgroundHost.Release();
            }
        }
    }

    public void ShowFromTray()
    {
        if (!IsVisible)
            Show();

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;

        Activate();
        // Windows may only flash the taskbar button for a window that
        // activates itself — this makes it come to the front for real.
        Topmost = true;
        Topmost = false;

        if (_updateCheckPending)
        {
            _updateCheckPending = false;
            CheckForUpdatesOnStartup();
        }

        if (RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
            RefreshRecycleBinList();
    }

    private void ExitFromTray()
    {
        _reallyExit = true;

        // Take the tray icon away right now instead of leaving a ghost icon
        // behind until the mouse passes over it.
        _tray?.Dispose();
        _tray = null;
        BackgroundHost.Release();

        Application.Current.Shutdown();
    }

    /// The quick "/emptyrecyclebin" action (right-click on Drop Uninstaller's
    /// own exe or shortcut, jump list). The window is never shown here, so
    /// the bin has to be read fresh — the list the main window normally
    /// works from hasn't been loaded — and the question goes to a standalone
    /// dialog instead of the minimized main window.
    private async Task EmptyBinOneShotAsync()
    {
        var t = AppLocalization.T;
        const string title = "Drop Uninstaller";
        try
        {
            var status = await StaTask.Run(AutoDeleteService.ReadStatus);
            if (status.Count == 0)
            {
                MessageBox.Show(t("De Prullenbak is al leeg.", "The Recycle Bin is already empty."), title,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirmed = ConfirmDialog.ShowStandalone(
                AppLocalization.TF("Prullenbak definitief legen?\n\n{0} item(s) worden permanent verwijderd en kunnen niet worden teruggehaald.", "Permanently empty the Recycle Bin?\n\n{0} item(s) will be permanently deleted and cannot be recovered.", status.Count),
                t("Bevestig legen Prullenbak", "Confirm emptying Recycle Bin"),
                t("Ja", "Yes"), t("Nee", "No"), _settings.Theme == "dark");
            if (!confirmed)
                return;

            var before = await StaTask.Run(RecycleBinContents.List);
            await StaTask.Run(() =>
            {
                new RecycleBinService().Empty();
                return true;
            });
            RecordGoneFromBin(before);

            MessageBox.Show(t("Prullenbak geleegd.", "Recycle Bin emptied."), title,
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(AppLocalization.TF("Kon Prullenbak niet legen:\n{0}", "Could not empty Recycle Bin:\n{0}", ex.Message), title,
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void EmptyBinFromTray()
    {
        var t = AppLocalization.T;
        try
        {
            var status = await StaTask.Run(AutoDeleteService.ReadStatus);
            if (status.Count == 0)
            {
                _tray?.ShowBalloon("Drop Uninstaller", t("De Prullenbak is al leeg.", "The Recycle Bin is already empty."));
                return;
            }

            var message = AppLocalization.TF("Prullenbak definitief legen?\n\n{0} item(s) worden permanent verwijderd en kunnen niet worden teruggehaald.", "Permanently empty the Recycle Bin?\n\n{0} item(s) will be permanently deleted and cannot be recovered.", status.Count);
            var title = t("Bevestig legen Prullenbak", "Confirm emptying Recycle Bin");

            var answer = IsVisible
                ? MessageBox.Show(this, message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
                : MessageBox.Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

            if (answer != MessageBoxResult.Yes)
                return;

            var before = await StaTask.Run(RecycleBinContents.List);
            await StaTask.Run(() =>
            {
                new RecycleBinService().Empty();
                return true;
            });
            RecordGoneFromBin(before);

            _tray?.ShowBalloon("Drop Uninstaller", t("Prullenbak geleegd.", "Recycle Bin emptied."));
            if (IsVisible)
                RefreshRecycleBinList();
            UpdateBinIcon(true);
        }
        catch (Exception ex)
        {
            _tray?.ShowBalloon("Drop Uninstaller",
                AppLocalization.TF("Kon Prullenbak niet legen: {0}", "Could not empty Recycle Bin: {0}", ex.Message));
        }
    }

    // Remembered across restarts in AppSettings (and — since that lives in
    // %AppData%, not the install folder — across updates too).
    private void ApplyWindowBounds()
    {
        Width = _settings.WindowWidth;
        Height = _settings.WindowHeight;

        if (_settings.WindowLeft is double left && _settings.WindowTop is double top &&
            left + Width > SystemParameters.VirtualScreenLeft &&
            left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth &&
            top + Height > SystemParameters.VirtualScreenTop &&
            top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
        {
            // Only trust a saved position that still lands on a connected
            // monitor — e.g. a second screen may have been unplugged since.
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }

        if (_settings.WindowMaximized)
            WindowState = WindowState.Maximized;
    }

    private void SaveWindowBounds()
    {
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (bounds.Width > 0 && bounds.Height > 0)
        {
            _settings.WindowWidth = bounds.Width;
            _settings.WindowHeight = bounds.Height;
            _settings.WindowLeft = bounds.Left;
            _settings.WindowTop = bounds.Top;
        }

        _settings.WindowMaximized = WindowState == WindowState.Maximized;
        _settings.Save();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Saved on every close, including "close just hides the window"
        // below (background service on) — that's the only Closing most
        // users ever see, since the process otherwise keeps running.
        SaveWindowBounds();

        // Background service on: the close button only hides the window.
        if (_tray is not null && !_reallyExit && !Application.Current.Dispatcher.HasShutdownStarted)
        {
            e.Cancel = true;
            Hide();

            if (!_trayHintShown)
            {
                _trayHintShown = true;
                _tray.ShowBalloon("Drop Uninstaller", AppLocalization.T(
                    "Drop Uninstaller draait door in de achtergrond. Klik op dit icoon om te openen, of kies Afsluiten.",
                    "Drop Uninstaller keeps running in the background. Click this icon to open it, or choose Exit."));
            }

            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _tray?.Dispose();
        _tray = null;
        BackgroundHost.Release();
        base.OnClosed(e);
    }

    // ---- Window/taskbar icon that follows the Recycle Bin ----
    // Empty / filled / "!" (see BinIcon and Settings > Recycle Bin icon).
    // Re-checked every 30 seconds, and right away after anything that
    // changes the bin (restore, delete, drag out, drop, auto delete, settings).
    private DispatcherTimer? _binIconTimer;
    private bool _binIconUpdating;
    private bool _binIconDirty;
    private BinIconState? _binIconState;
    private DateTime _binIconLastRun = DateTime.MinValue;
    private int _lastKnownBinCount = -1;

    private void StartBinIcon()
    {
        _binIconTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _binIconTimer.Tick += (_, _) => UpdateBinIcon();
        _binIconTimer.Start();

        Loaded += (_, _) => UpdateBinIcon(true);
    }

    private async void UpdateBinIcon(bool force = false)
    {
        if (_binIconUpdating)
        {
            // A check is already running — run once more when it's done so
            // a change made in the meantime isn't missed.
            if (force)
                _binIconDirty = true;
            return;
        }

        if (!force && DateTime.UtcNow - _binIconLastRun < TimeSpan.FromSeconds(5))
            return;

        _binIconUpdating = true;
        try
        {
            // Reads the bin on a background STA thread (COM) — sizes are
            // cached per item, so repeat checks are cheap. Needed for the
            // dynamic icon and for the tray tooltip.
            BinStatus? status = null;
            if (_settings.DynamicIcon || _tray is not null)
                status = await StaTask.Run(AutoDeleteService.ReadStatus);

            var state = _settings.DynamicIcon && status is not null
                ? BinIcon.Resolve(_settings, status.Count, status.Bytes)
                : BinIconState.Filled; // the regular app icon

            _tray?.SetStatus(state, status);

            if (state != _binIconState)
            {
                _binIconState = state;
                Icon = BinIcon.Load(state);
                ShortcutIconUpdater.Log($"Window icon -> {state}");

                // Also point our own desktop / Start menu shortcuts at the
                // matching icon (only while the app runs; with the setting
                // off they go back to the regular icon).
                _ = StaTask.Run(() => ShortcutIconUpdater.Apply(state));
            }
        }
        catch (Exception ex)
        {
            // Cosmetic only — keep the current icon.
            ShortcutIconUpdater.Log($"Icon update failed: {ex}");
        }
        finally
        {
            _binIconLastRun = DateTime.UtcNow;
            _binIconUpdating = false;
        }

        if (_binIconDirty)
        {
            _binIconDirty = false;
            UpdateBinIcon(true);
        }
    }

    /// Older versions recorded a program in "Verwijderd" the moment its
    /// uninstaller was launched, even when the user then cancelled it. Once,
    /// remove those entries: program entries from that era whose name is
    /// still installed. (A program that was really uninstalled and later
    /// reinstalled under the same name gets dropped from the history too.)
    private async void CleanLegacyHistory()
    {
        if (_settings.LegacyHistoryCleaned)
            return;

        try
        {
            var removed = await Task.Run(() =>
            {
                var names = new RegistryUninstallScanner().ScanAll().Select(a => a.DisplayName).ToList();
                names.AddRange(new AppxPackageScanner().ScanAll().Select(a => a.DisplayName));
                return DeletionHistory.RemoveLegacyStillInstalled(names);
            });

            _settings.LegacyHistoryCleaned = true;
            _settings.Save();

            if (removed > 0 && DeletedAppsTab is not null && ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab))
                RefreshDeletedAppsList();
        }
        catch
        {
            // Not critical — tries again on the next launch.
        }
    }

    private async void RunAutoDelete()
    {
        if (_autoDeleteRunning || !AutoDeleteService.IsActive(_settings))
            return;

        _autoDeleteRunning = true;
        try
        {
            var done = await StaTask.Run(() => AutoDeleteService.Run(_settings));

            if (done.Count > 0)
            {
                UpdateBinIcon(true);

                if (RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
                    RefreshRecycleBinList();
            }
        }
        catch
        {
            // Background cleanup — never interrupt the user with an error.
        }
        finally
        {
            _autoDeleteRunning = false;
        }
    }

    private void AutoRefreshTimer_Tick(object? sender, EventArgs e)
    {
        // Nobody is looking (window hidden in the tray) — don't read the
        // Recycle Bin / app list every few seconds for nothing.
        if (!IsVisible)
            return;

        var interval = _settings.AutoRefreshIntervalSeconds;
        if (interval <= 0)
        {
            _autoRefreshElapsedSeconds = 0;
            return;
        }

        if (++_autoRefreshElapsedSeconds < interval)
            return;

        _autoRefreshElapsedSeconds = 0;

        // Selection survives this — BindRecycleBinItems/Rescan remember and
        // restore it by path, so an auto-refresh never interrupts picking
        // items to restore or delete.
        if (RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
            RefreshRecycleBinList();
        else if (DeletedAppsTab is not null && ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab))
            RefreshDeletedAppsList();
        else
            Rescan();
    }

    private void MainTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, MainTabControl))
            return;

        UpdateUninstallButtonLabel();

        if (RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
            RefreshRecycleBinList();
        else if (DeletedAppsTab is not null && ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab))
            RefreshDeletedAppsList();
    }

    private void ViewDetailsMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinView("details", _settings.RecycleBinIconSize);
    private void ViewExtraLargeMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinView("icons", 96);
    private void ViewLargeMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinView("icons", 64);
    private void ViewMediumMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinView("icons", 48);
    private void ViewSmallMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinView("icons", 32);

    private const double RecycleIconMinSize = 24;
    private const double RecycleIconMaxSize = 144;
    private const double RecycleIconStep = 8;

    private void SetRecycleBinView(string mode, double iconSize)
    {
        // Details and icon view are two separate controls, each with its
        // own selection — carry it over so switching views keeps it.
        var previousList = ActiveRecycleBinList;
        var selectedPaths = GetSelectedRecycleBinPaths();

        _settings.RecycleBinViewMode = mode;
        _settings.RecycleBinIconSize = iconSize;
        _settings.Save();
        ApplyRecycleBinViewMode();

        if (!ReferenceEquals(previousList, ActiveRecycleBinList))
            SelectRecycleBinPaths(selectedPaths);
        UpdateUninstallButtonLabel();
    }

    private void SortByNameMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinSort("Name");
    private void SortByLocationMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinSort("OriginalLocation");
    private void SortByDeletedAtMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinSort("DeletedAt");
    private void SortBySizeMenuItem_Click(object sender, RoutedEventArgs e) => SetRecycleBinSort("Size");

    private void SetRecycleBinSort(string field)
    {
        _settings.RecycleBinSortDescending = _settings.RecycleBinSortBy == field && !_settings.RecycleBinSortDescending;
        _settings.RecycleBinSortBy = field;
        _settings.Save();
        UpdateSortMenuChecks();
        BindRecycleBinItems();
    }

    /// The Shell hands back sizes as display text ("1.234 KB"); turn that
    /// into bytes so the Size column sorts by value instead of alphabetically
    /// ("10 KB" before "9 KB").
    private static long ParseShellSize(string text)
    {
        var digits = new string(text.Where(char.IsDigit).ToArray());
        if (digits.Length == 0 || !long.TryParse(digits, out var value))
            return 0;

        var upper = text.ToUpperInvariant();
        var multiplier = upper.Contains("GB") ? 1L << 30
            : upper.Contains("MB") ? 1L << 20
            : upper.Contains("KB") ? 1L << 10
            : 1L;
        return value * multiplier;
    }

    private void UpdateSortMenuChecks()
    {
        _binColumns.SetSort(_settings.RecycleBinSortBy, _settings.RecycleBinSortDescending);
        SortByNameMenuItem.IsChecked = _settings.RecycleBinSortBy == "Name";
        SortByLocationMenuItem.IsChecked = _settings.RecycleBinSortBy == "OriginalLocation";
        SortByDeletedAtMenuItem.IsChecked = _settings.RecycleBinSortBy == "DeletedAt";
        SortBySizeMenuItem.IsChecked = _settings.RecycleBinSortBy == "Size";
    }

    /// Ctrl+scroll on the Recycle Bin list zooms the icon-view icon size.
    /// Scrolling further in from Details enters icon view; scrolling out
    /// past the smallest icon size goes back to Details — so it's a single
    /// continuous zoom gesture instead of a dead end at the smallest icons.
    private void RecycleBinListView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control)
            return;

        e.Handled = true;

        if (_settings.RecycleBinViewMode != "icons")
        {
            if (e.Delta > 0)
                SetRecycleBinView("icons", RecycleIconMinSize);
            return;
        }

        var newSize = _settings.RecycleBinIconSize + (e.Delta > 0 ? RecycleIconStep : -RecycleIconStep);
        if (newSize < RecycleIconMinSize)
            SetRecycleBinView("details", _settings.RecycleBinIconSize);
        else
            SetRecycleBinView("icons", Math.Min(newSize, RecycleIconMaxSize));
    }

    /// Switches the Recycle Bin between a column "Details" list and an icon
    /// grid — two separate controls (rather than reusing one ListView's
    /// View/ItemTemplate) because toggling those live on a running ListView
    /// could leave its item containers in a half-recycled state that fell
    /// back to showing the item's raw ToString().
    private void ApplyRecycleBinViewMode()
    {
        RecycleIconSize = _settings.RecycleBinIconSize;
        var icons = _settings.RecycleBinViewMode == "icons";

        RecycleBinDetailsHost.Visibility = icons ? Visibility.Collapsed : Visibility.Visible;
        RecycleBinIconsHost.Visibility = icons ? Visibility.Visible : Visibility.Collapsed;

        ViewDetailsMenuItem.IsChecked = !icons;
        ViewExtraLargeMenuItem.IsChecked = icons && _settings.RecycleBinIconSize >= 96;
        ViewLargeMenuItem.IsChecked = icons && _settings.RecycleBinIconSize is >= 64 and < 96;
        ViewMediumMenuItem.IsChecked = icons && _settings.RecycleBinIconSize is >= 48 and < 64;
        ViewSmallMenuItem.IsChecked = icons && _settings.RecycleBinIconSize < 48;
    }

    private bool _recycleBinRefreshInProgress;

    /// Reads the Recycle Bin via Shell.Application COM on a dedicated STA
    /// background thread (see StaTask) so switching to or auto-refreshing
    /// this tab never freezes the window while the Shell enumerates it — the
    /// tab's own UI is already on screen by the time this returns.
    private async void RefreshRecycleBinList()
    {
        if (_recycleBinRefreshInProgress)
            return;

        _recycleBinRefreshInProgress = true;
        try
        {
            _recycleBinItems = await StaTask.Run(RecycleBinContents.List);
            BindRecycleBinItems();

            // Anything added to or removed from the bin changes the item
            // count — that's the cue to re-check which icon fits.
            if (_recycleBinItems.Count != _lastKnownBinCount)
            {
                _lastKnownBinCount = _recycleBinItems.Count;
                UpdateBinIcon(true);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon Prullenbak-inhoud niet lezen:\n{0}", "Could not read Recycle Bin contents:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _recycleBinRefreshInProgress = false;
        }
    }

    private string? _lastRecycleBinSignature;

    private static string ComputeRecycleBinSignature(List<RecycleBinItem> items) =>
        string.Join('\u0001', items.Select(i => $"{i.Path}|{i.Name}|{i.OriginalLocation}|{i.DeletedAt}|{i.Size}"));

    /// Sorting is on the Shell's pre-formatted display strings (the same
    /// ones shown in the columns), not raw byte counts or timestamps — the
    /// Recycle Bin COM API only hands back already-formatted text for these
    /// columns, not the underlying values.
    private void BindRecycleBinItems()
    {
        IOrderedEnumerable<RecycleBinItem> sorted = _settings.RecycleBinSortBy switch
        {
            "Name" => _recycleBinItems.OrderBy(i => i.Name),
            "OriginalLocation" => _recycleBinItems.OrderBy(i => i.OriginalLocation),
            "Size" => _recycleBinItems.OrderBy(i => ParseShellSize(i.Size)),
            _ => _recycleBinItems.OrderBy(i => i.DeletedAt)
        };

        var ordered = _settings.RecycleBinSortDescending ? sorted.Reverse().ToList() : sorted.ToList();

        // Same "skip the rebind if nothing changed" guard as Rescan() — the
        // signature includes sort order, so an actual sort/view change still
        // forces a rebuild, but an auto-refresh tick that found an identical
        // Recycle Bin leaves the lists (and their scroll position) untouched.
        var signature = ComputeRecycleBinSignature(ordered);
        if (signature == _lastRecycleBinSignature)
            return;
        _lastRecycleBinSignature = signature;

        // Rebinding replaces every item object, which drops the selection —
        // remember it by path and put it back, so a refresh or re-sort
        // never deselects anything that is still in the Recycle Bin.
        var selectedPaths = GetSelectedRecycleBinPaths();

        // A new ItemsSource also resets each list's own ScrollViewer to the
        // top — remember the scroll offset and restore it, so auto-refresh
        // doesn't jump the view back up while scrolled down.
        var listScrollOffset = GetVerticalOffset(RecycleBinListView);
        var iconsScrollOffset = GetVerticalOffset(RecycleBinIconsView);

        // Two independent views over the same list — sharing one ICollectionView
        // between two Selector controls couples their selection/current-item
        // state in surprising ways, which is why plain click-select in the icon
        // view stopped working once both controls were bound to the same view.
        _recycleBinListFilterView = new ListCollectionView(ordered) { Filter = FilterRecycleBinByName };
        _recycleBinIconsFilterView = new ListCollectionView(ordered) { Filter = FilterRecycleBinByName };
        RecycleBinListView.ItemsSource = _recycleBinListFilterView;
        RecycleBinIconsView.ItemsSource = _recycleBinIconsFilterView;

        SelectRecycleBinPaths(selectedPaths);

        SetVerticalOffset(RecycleBinListView, listScrollOffset);
        SetVerticalOffset(RecycleBinIconsView, iconsScrollOffset);
    }

    /// Finds the ScrollViewer baked into a ListBox/ListView's own control
    /// template, so its scroll position can be read back and restored across
    /// a rebind (rebinding ItemsSource otherwise resets it to the top).
    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer sv)
            return sv;

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
                return found;
        }

        return null;
    }

    private static double GetVerticalOffset(FrameworkElement element) =>
        FindScrollViewer(element)?.VerticalOffset ?? 0;

    private static void SetVerticalOffset(FrameworkElement element, double offset)
    {
        // Deferring this restore to a later dispatcher operation (as a
        // previous version did via BeginInvoke) let WPF actually paint one
        // frame scrolled to the top in between — visible as a glitchy jump
        // on every refresh. Forcing the layout pass synchronously here
        // instead means the offset is already corrected before this method
        // returns, so the screen only ever shows the final, restored state.
        element.UpdateLayout();
        FindScrollViewer(element)?.ScrollToVerticalOffset(offset);
        element.UpdateLayout();
    }

    private ICollectionView? _recycleBinListFilterView;
    private ICollectionView? _recycleBinIconsFilterView;

    /// The Recycle Bin list that is currently on screen (details or icons).
    private ListBox ActiveRecycleBinList =>
        _settings.RecycleBinViewMode == "icons" ? RecycleBinIconsView : RecycleBinListView;

    private List<RecycleBinItem> GetSelectedRecycleBinItems() =>
        ActiveRecycleBinList.SelectedItems.Cast<RecycleBinItem>().ToList();

    private HashSet<string> GetSelectedRecycleBinPaths() =>
        GetSelectedRecycleBinItems().Select(i => i.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private void SelectRecycleBinPaths(HashSet<string> paths)
    {
        var list = ActiveRecycleBinList;
        list.UnselectAll();

        foreach (var item in list.Items.Cast<RecycleBinItem>().Where(i => paths.Contains(i.Path)))
            list.SelectedItems.Add(item);
    }

    private void RecycleBinContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedRecycleBinItems();
        var hasSelection = selected.Count > 0;
        RestoreSelectedMenuItem.IsEnabled = hasSelection;
        DeleteSelectedMenuItem.IsEnabled = hasSelection;
        RecycleBinPropertiesMenuItem.IsEnabled = selected.Count == 1;
    }

    private void RestoreSelectedMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var items = GetSelectedRecycleBinItems();
        if (items.Count == 0)
            return;

        var failed = RecycleBinActions.Restore(items.Select(i => i.Path));
        RefreshRecycleBinList();

        if (failed.Count > 0)
        {
            var failedSet = new HashSet<string>(failed, StringComparer.OrdinalIgnoreCase);
            var names = string.Join("\n", items.Where(i => failedSet.Contains(i.Path)).Select(i => i.Name));
            MessageBox.Show(this,
                AppLocalization.TF("Kon {0} item(s) niet terugzetten:\n{1}\n\nMogelijk bestaat de oorspronkelijke map of schijf niet meer, of het bestand is in gebruik.", "Could not restore {0} item(s):\n{1}\n\nThe original folder or drive may no longer exist, or the file is in use.", failed.Count, names),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---- Dragging items out of the Recycle Bin list (to Explorer/desktop) ----

    private System.Windows.Point _binDragStart;
    private bool _binDragPending;
    private ListBoxItem? _binDragSwallowedItem;
    private bool _draggingFromBin;

    private void AttachRecycleBinDrag(ListBox list)
    {
        list.PreviewMouseLeftButtonDown += (_, e) => RecycleBinDrag_MouseDown(list, e);
        list.PreviewMouseMove += (_, e) => RecycleBinDrag_MouseMove(list, e);
        list.PreviewMouseLeftButtonUp += (_, _) => RecycleBinDrag_MouseUp(list);
    }

    private void RecycleBinDrag_MouseDown(ListBox list, MouseButtonEventArgs e)
    {
        _binDragPending = false;
        _binDragSwallowedItem = null;

        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not DependencyObject source)
            return;

        if (ItemsControl.ContainerFromElement(list, source) is not ListBoxItem item)
            return;

        _binDragStart = e.GetPosition(list);
        _binDragPending = true;

        // Pressing on an already-selected item of a multi-selection would
        // normally collapse the selection to that one item right away, which
        // makes dragging several items impossible. Hold that back; if the
        // press turns out to be a plain click, MouseUp applies it.
        if (item.IsSelected && list.SelectedItems.Count > 1)
        {
            _binDragSwallowedItem = item;
            e.Handled = true;
            list.Focus();
        }
    }

    private void RecycleBinDrag_MouseMove(ListBox list, System.Windows.Input.MouseEventArgs e)
    {
        if (!_binDragPending || e.LeftButton != MouseButtonState.Pressed)
            return;

        var pos = e.GetPosition(list);
        if (Math.Abs(pos.X - _binDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(pos.Y - _binDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _binDragPending = false;
        _binDragSwallowedItem = null;
        StartRecycleBinDrag(list);
    }

    private void RecycleBinDrag_MouseUp(ListBox list)
    {
        var swallowed = _binDragSwallowedItem;
        _binDragPending = false;
        _binDragSwallowedItem = null;

        if (swallowed is null)
            return;

        var data = list.ItemContainerGenerator.ItemFromContainer(swallowed);
        list.SelectedItems.Clear();
        list.SelectedItems.Add(data);
    }

    private async void StartRecycleBinDrag(ListBox list)
    {
        var items = list.SelectedItems.Cast<RecycleBinItem>().ToList();
        if (items.Count == 0)
            return;

        StagedDrag staged;
        try
        {
            staged = RecycleBinDrag.Stage(items);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon het slepen niet voorbereiden:\n{0}", "Could not prepare the drag:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        if (staged.Items.Count == 0)
        {
            RecycleBinDrag.Cleanup(staged);
            return;
        }

        DragDropEffects effect;
        _draggingFromBin = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, staged.Items.Select(i => i.TempPath).ToArray());
            // Move only: taking an item out of the bin means it leaves the bin.
            effect = DragDrop.DoDragDrop(list, data, DragDropEffects.Move);
        }
        finally
        {
            _draggingFromBin = false;
        }

        // Explorer reports a plain Move, but for moves on the same drive it
        // does the work itself and reports None — then the only sign is that
        // the staged item is gone from the temp folder.
        var moved = staged.Items
            .Where(i => effect == DragDropEffects.Move || !RecycleBinDrag.Exists(i.TempPath))
            .Select(i => i.BinPath)
            .ToList();

        if (moved.Count > 0)
        {
            // Give Explorer a moment to finish copying before the bin's own
            // copy goes. Closing the app inside this window just leaves the
            // item in the bin — the safe side.
            await Task.Delay(3000);
            try
            {
                await StaTask.Run(() => { new RecycleBinService().DeletePermanently(moved); return 0; });
            }
            catch
            {
                // Still in the bin; the next refresh shows it.
            }
        }

        RecycleBinDrag.Cleanup(staged);
        RefreshRecycleBinList();
    }

    private void DeleteSelectedMenuItem_Click(object sender, RoutedEventArgs e) => DeleteSelectedRecycleBinItems();

    private void RecycleBinPropertiesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = GetSelectedRecycleBinItems().FirstOrDefault();
        if (selected is not null)
            ShowProperties(selected.Path);
    }

    private void RecycleBinList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Delete)
            return;

        e.Handled = true;
        DeleteSelectedRecycleBinItems();
    }

    private void DeleteSelectedRecycleBinItems()
    {
        var items = GetSelectedRecycleBinItems();
        if (items.Count == 0)
            return;

        var message = AppLocalization.TF("Weet je zeker dat je {0} item(s) permanent wilt verwijderen? Dit kan niet ongedaan worden gemaakt.", "Are you sure you want to permanently delete {0} item(s)? This cannot be undone.", items.Count);

        var confirmed = ConfirmDialog.Show(this, message, "Drop Uninstaller",
            AppLocalization.T("Ja", "Yes"), AppLocalization.T("Nee", "No"), _settings.Theme == "dark");
        if (!confirmed)
            return;

        try
        {
            new RecycleBinService().DeletePermanently(items.Select(i => i.Path));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon niet verwijderen:\n{0}", "Could not delete:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        // Only what is really gone from the bin goes into the history.
        RecordGoneFromBin(items);
        RefreshRecycleBinList();
    }

    private void RecordGoneFromBin(IReadOnlyCollection<RecycleBinItem> items)
    {
        try
        {
            var gone = items.Where(i => !File.Exists(i.Path) && !Directory.Exists(i.Path)).ToList();
            DeletionHistory.RecordPermanentlyDeleted(gone.Select(i => (i.Name, i.OriginalLocation)), _settings);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "history after permanent delete");
        }
    }

    private bool FilterRecycleBinByName(object item)
    {
        if (string.IsNullOrWhiteSpace(SearchBox.Text))
            return true;

        return item is RecycleBinItem entry &&
               entry.Name.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase);
    }

    /// Colours and control styles come from the shared theme (AppTheme +
    /// Styles/Theme.xaml): brushes live on Application.Resources and the
    /// styles are implicit, so the only things left to do per window are the
    /// system brushes of classic controls, the column-header style (it has to
    /// be handed to each GridView) and the "history tab usable" check.
    private void ApplyTheme()
    {
        var dark = _settings.Theme == "dark";

        AppTheme.Apply(dark);
        ThemeColors.Apply(Resources, dark);
        TitleBar.Apply(this, dark);

        var headerStyle = (Style)FindResource("DropGridViewHeaderStyle");
        ((GridView)AppsListView.View).ColumnHeaderContainerStyle = headerStyle;
        ((GridView)RecycleBinListView.View).ColumnHeaderContainerStyle = headerStyle;
        ((GridView)DeletedAppsListView.View).ColumnHeaderContainerStyle = headerStyle;

        // With both retention settings at "Nooit" nothing is ever recorded,
        // so the tab would always be empty — hide it rather than show a
        // permanently blank page. Fall back to the Programs tab if it was
        // the selected one and just disappeared out from under the user.
        var deletedAppsTabUsable = _settings.FileHistoryRetentionDays != 0 || _settings.ProgramHistoryRetentionDays != 0;
        DeletedAppsTab.Visibility = deletedAppsTabUsable ? Visibility.Visible : Visibility.Collapsed;
        if (!deletedAppsTabUsable && ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab))
            MainTabControl.SelectedItem = AppsTab;
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateToolbarTextVisibility();

    /// When the window gets narrower, toolbar labels collapse to icon-only
    /// (the tooltip still carries the full name) one button at a time, in this
    /// order — Refresh first, Settings last — and only as far as needed for
    /// everything to fit, so the left group never runs into Settings.
    private void UpdateToolbarTextVisibility()
    {
        var available = ToolbarPanel.ActualWidth;
        if (available <= 0)
            return;

        var buttons = new[] { OpenRecycleBinButton, EmptyRecycleBinButton, UninstallButton, RefreshButton, TrackInstallButton, SettingsButton };
        var collapseOrder = new[]
        {
            RefreshButtonText, TrackInstallButtonText, OpenRecycleBinButtonText, EmptyRecycleBinButtonText,
            UninstallButtonText, SettingsButtonText
        };

        foreach (var text in collapseOrder)
            text.Visibility = Visibility.Visible;

        double Needed()
        {
            double total = 8; // smallest gap allowed between the left group and Settings
            foreach (var button in buttons)
            {
                button.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
                total += button.DesiredSize.Width; // DesiredSize already includes the margin
            }
            return total;
        }

        foreach (var text in collapseOrder)
        {
            if (Needed() <= available)
                break;

            text.Visibility = Visibility.Collapsed;
        }
    }

    /// The toolbar's delete button acts on the tab that's open: uninstall on
    /// Applications, permanently delete on Recycle Bin, and it's hidden on
    /// Deleted (history has nothing to delete). It used to say "Uninstall
    /// selected app" everywhere and silently do nothing unless the selection
    /// was in Applications — which looked like a broken button to anyone
    /// who selected a file in the Recycle Bin and clicked it.
    private void UpdateUninstallButtonLabel()
    {
        if (UninstallButton is null || UninstallButtonText is null)
            return;

        var onBin = RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab);
        var onDeleted = DeletedAppsTab is not null && ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab);

        UninstallButton.Visibility = onDeleted ? Visibility.Collapsed : Visibility.Visible;
        if (TrackInstallButton is not null)
            TrackInstallButton.Visibility = onBin || onDeleted ? Visibility.Collapsed : Visibility.Visible;

        int count;
        if (onBin)
        {
            count = GetSelectedRecycleBinItems().Count;
            UninstallButtonText.Text = AppLocalization.T("Geselecteerde verwijderen", "Delete selected");
        }
        else
        {
            count = AppsListView.SelectedItems.Count;
            UninstallButtonText.Text = count > 1
                ? AppLocalization.T("Verwijder geselecteerde apps", "Uninstall selected apps")
                : AppLocalization.T("Verwijder geselecteerde app", "Uninstall selected app");
        }

        UninstallButton.IsEnabled = count > 0;
        UninstallButton.ToolTip = UninstallButtonText.Text;
        UpdateToolbarTextVisibility();
    }

    private void RecycleBinSelection_Changed(object sender, SelectionChangedEventArgs e) =>
        UpdateUninstallButtonLabel();

    /// Adds a "Leeg Prullenbak" task to the app's taskbar/Start right-click
    /// menu, so emptying the Recycle Bin doesn't require opening the window.
    /// Right-click "Empty Recycle Bin" on Drop Uninstaller itself. Only the
    /// installed copy registers it — a dev build under bin\Release must not
    /// leave Explorer entries pointing at itself.
    private static void EnsureEmptyBinVerb()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || BackgroundHost.IsDevBuild(exe))
                return;

            ContextMenuIntegration.EnsureEmptyBinVerb();
        }
        catch
        {
            // Best effort — the menu entry is a convenience only.
        }
    }

    private static void SetupJumpList()
    {
        var exePath = Environment.ProcessPath ?? Environment.GetCommandLineArgs()[0];
        var jumpList = new System.Windows.Shell.JumpList();
        jumpList.JumpItems.Add(new System.Windows.Shell.JumpTask
        {
            Title = AppLocalization.T("Leeg Prullenbak", "Empty Recycle Bin"),
            ApplicationPath = exePath,
            Arguments = "/emptyrecyclebin",
            IconResourcePath = exePath
        });
        System.Windows.Shell.JumpList.SetJumpList(Application.Current, jumpList);
    }

    private bool _rescanInProgress;
    private string? _lastResultsSignature;

    private static string ComputeResultsSignature(List<AppMatchResult> results) =>
        string.Join('\u0001', results.Select(r =>
            $"{r.App.RegistryKeyPath}|{r.Status}|{r.Shortcut?.TargetPath}|{r.Reason}"));

    /// Re-reads the registry and Start Menu and refreshes the list. The
    /// registry read, the Start Menu .lnk scan and the match-up are all pure
    /// file/registry I/O with no dependency on Shell.Application COM (unlike
    /// RecycleBinContents, which does need the UI thread's STA apartment),
    /// so they run on a background thread — this used to block the whole
    /// window (including mid-drag marquee selection) for the entire scan,
    /// which is what made auto-refresh feel laggy. A re-entrancy guard skips
    /// a tick if the previous scan is still running, so a short auto-refresh
    /// interval can't pile up overlapping scans.
    private async void Rescan() => await RescanAsync();

    /// Awaitable form of Rescan, for the one caller that actually needs to
    /// know the scan has finished before going on: a quick drop-onto-icon
    /// match needs `_apps` populated first, or it always comes back
    /// unmatched (see the constructor).
    private async Task RescanAsync()
    {
        if (_rescanInProgress)
            return;

        _rescanInProgress = true;
        try
        {
            var (newApps, newResults, signature) = await Task.Run(() =>
            {
                var apps = new RegistryUninstallScanner().ScanAll().ToList();
                var shortcuts = new ShortcutResolver().ScanStartMenu();
                var results = new AppShortcutMatcher().Match(apps, shortcuts).ToList();

                // Store/UWP apps are exposed to Start Menu as virtual shell
                // items, not real .lnk files, so AppShortcutMatcher's .lnk
                // lookup wouldn't find a shortcut even for a healthy install.
                // There's nothing to "match" for them either way — list them
                // directly as Matched rather than a misleading NoShortcut.
                var appxApps = new AppxPackageScanner().ScanAll().ToList();
                apps.AddRange(appxApps);
                results.AddRange(appxApps.Select(app => new AppMatchResult { App = app, Shortcut = null, Status = MatchStatus.Matched }));

                // Informational only (see PackageManagerScanner) — cached, so
                // this costs nothing on all but one rescan every few minutes.
                PackageManagerScanner.Annotate(apps);

                var ordered = results.OrderBy(r => r.Status).ThenBy(r => r.App.DisplayName).ToList();
                return (apps, ordered, ComputeResultsSignature(ordered));
            });

            // Nothing actually changed since the last scan — skip touching the
            // list entirely. This is what the scroll-position capture/restore
            // trick couldn't fully fix: at a 1-second interval the user is
            // often still scrolling while the background scan is running, so
            // an offset captured before the scan is stale by the time it's
            // restored after. Not rebinding at all when there's nothing new
            // sidesteps that race rather than chasing it.
            if (signature == _lastResultsSignature)
                return;

            _lastResultsSignature = signature;

            // Match objects are recreated below, so remember the current
            // selection by its stable registry key path and restore it
            // afterwards — otherwise a rescan/auto-refresh would silently
            // deselect whatever the user was about to uninstall. Captured
            // only now (not before the scan) so it reflects where the user
            // has actually scrolled/selected by the time the rebind happens.
            var selectedKeys = AppsListView.SelectedItems.Cast<AppMatchResult>()
                .Select(r => r.App.RegistryKeyPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var scrollOffset = GetVerticalOffset(AppsListView);

            _apps.Clear();
            _apps.AddRange(newApps);

            _results.Clear();
            _results.AddRange(newResults);
            _resultsView.Refresh();

            AppsListView.SelectedItems.Clear();
            foreach (var result in _results.Where(r => selectedKeys.Contains(r.App.RegistryKeyPath)))
                AppsListView.SelectedItems.Add(result);

            SetVerticalOffset(AppsListView, scrollOffset);

            var mismatches = _results.Count(r => r.Status != MatchStatus.Matched);
            Title = AppLocalization.TF(
                "Drop Uninstaller — {0} apps, {1} zonder nette match",
                "Drop Uninstaller — {0} apps, {1} without a clean match",
                _results.Count, mismatches);
        }
        finally
        {
            _rescanInProgress = false;
        }
    }

    /// One shared refresh button now covers both tabs — it refreshes
    /// whichever one is currently active.
    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
            RefreshRecycleBinList();
        else
            Rescan();
    }

    private void OpenRecycleBinButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            new RecycleBinService().Open();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon Prullenbak niet openen:\n{0}", "Could not open Recycle Bin:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void EmptyRecycleBinButton_Click(object sender, RoutedEventArgs e) => EmptyRecycleBin();

    private void EmptyRecycleBin()
    {
        if (_recycleBinItems.Count == 0)
            return;

        var confirmed = MessageBox.Show(this,
            AppLocalization.T(
                "Prullenbak definitief legen?\n\nAlle bestanden erin worden permanent verwijderd en kunnen niet worden teruggehaald.",
                "Permanently empty the Recycle Bin?\n\nAll files in it will be permanently deleted and cannot be recovered."),
            AppLocalization.T("Bevestig legen Prullenbak", "Confirm emptying Recycle Bin"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

        if (confirmed != MessageBoxResult.Yes)
            return;

        try
        {
            var before = _recycleBinItems.ToList();
            new RecycleBinService().Empty();
            RecordGoneFromBin(before);
            RefreshRecycleBinList();
            MessageBox.Show(this, AppLocalization.T("Prullenbak geleegd.", "Recycle Bin emptied."), "Drop Uninstaller",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon Prullenbak niet legen:\n{0}", "Could not empty Recycle Bin:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed class DeletedAppsRow
    {
        public required string Kind { get; init; }
        public required string Name { get; init; }
        public required string DeletedAt { get; init; }
        public required DateTime DeletedAtUtc { get; init; }
        public required string OriginalPath { get; init; }
        public bool IsProgram { get; init; }

        public string IconGlyph => Services.FileTypeIcon.GetGlyph(Name, OriginalPath);
    }

    private ICollectionView? _deletedAppsFilterView;

    private bool FilterDeletedAppsByName(object item)
    {
        if (string.IsNullOrWhiteSpace(SearchBox.Text))
            return true;

        return item is DeletedAppsRow row &&
               row.Name.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase);
    }

    private void SortByDeletedAtTypeMenuItem_Click(object sender, RoutedEventArgs e) => SetDeletedAppsSort("Kind");
    private void SortByDeletedAtDateMenuItem_Click(object sender, RoutedEventArgs e) => SetDeletedAppsSort("DeletedAt");

    private void SetDeletedAppsSort(string field)
    {
        _settings.DeletedAppsSortDescending = _settings.DeletedAppsSortBy == field && !_settings.DeletedAppsSortDescending;
        _settings.DeletedAppsSortBy = field;
        _settings.Save();
        RefreshDeletedAppsList();
    }

    private void UpdateDeletedAppsSortMenuChecks()
    {
        _deletedColumns.SetSort(_settings.DeletedAppsSortBy, _settings.DeletedAppsSortDescending);
        SortByDeletedAtTypeMenuItem.IsChecked = _settings.DeletedAppsSortBy == "Kind";
        SortByDeletedAtDateMenuItem.IsChecked = _settings.DeletedAppsSortBy == "DeletedAt";
    }

    private string? _lastDeletedAppsSignature;

    private static string ComputeDeletedAppsSignature(List<DeletedAppsRow> rows) =>
        string.Join('\u0001', rows.Select(r => $"{r.Kind}|{r.Name}|{r.DeletedAt}|{r.OriginalPath}"));

    private bool _deletedAppsRefreshInProgress;

    /// Populates the "Verwijderd" tab from the deletion history — called
    /// whenever that tab becomes active, so it always reflects anything
    /// deleted since the window opened, not just what was there at startup.
    /// Like Rescan()/BindRecycleBinItems(), it skips the rebind entirely
    /// (so selection/scroll are never disturbed) when the history hasn't
    /// actually changed since last time — otherwise every auto-refresh
    /// tick would re-read and re-bind the history file for nothing. Reads
    /// and parses the history file on a background thread (plain file I/O,
    /// no STA/COM constraint) so this tab's own UI is already on screen
    /// before the read completes — see RefreshRecycleBinList for the same
    /// pattern where a COM dependency forces a dedicated STA thread instead.
    private async void RefreshDeletedAppsList()
    {
        if (_deletedAppsRefreshInProgress)
            return;

        _deletedAppsRefreshInProgress = true;
        List<DeletedAppsRow> rows;
        try
        {
            rows = await Task.Run(() => DeletionHistory.LoadPruned(_settings)
                .Select(entry => new DeletedAppsRow
                {
                    Kind = entry.Kind == DeletionKind.Program
                        ? AppLocalization.T("Programma", "Program")
                        : AppLocalization.T("Bestand", "File"),
                    Name = entry.Name,
                    DeletedAt = entry.DeletedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
                    DeletedAtUtc = entry.DeletedAtUtc,
                    OriginalPath = entry.OriginalPath,
                    IsProgram = entry.Kind == DeletionKind.Program
                })
                .ToList());
        }
        finally
        {
            _deletedAppsRefreshInProgress = false;
        }

        IOrderedEnumerable<DeletedAppsRow> sorted = _settings.DeletedAppsSortBy switch
        {
            "Kind" => rows.OrderBy(r => r.Kind),
            "Name" => rows.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => rows.OrderBy(r => r.DeletedAtUtc)
        };
        var ordered = _settings.DeletedAppsSortDescending ? sorted.Reverse().ToList() : sorted.ToList();

        UpdateDeletedAppsEmptyText(ordered.Count == 0);

        var signature = ComputeDeletedAppsSignature(ordered);
        if (signature == _lastDeletedAppsSignature)
            return;
        _lastDeletedAppsSignature = signature;

        UpdateDeletedAppsSortMenuChecks();

        var selectedKeys = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>()
            .Select(r => $"{r.OriginalPath}|{r.DeletedAt}").ToHashSet();
        var scrollOffset = GetVerticalOffset(DeletedAppsListView);

        _deletedAppsFilterView = new ListCollectionView(ordered) { Filter = FilterDeletedAppsByName };
        DeletedAppsListView.ItemsSource = _deletedAppsFilterView;

        DeletedAppsListView.SelectedItems.Clear();
        foreach (var row in ordered.Where(r => selectedKeys.Contains($"{r.OriginalPath}|{r.DeletedAt}")))
            DeletedAppsListView.SelectedItems.Add(row);

        SetVerticalOffset(DeletedAppsListView, scrollOffset);
    }

    /// An empty history used to be just an empty list — which looked broken
    /// to anyone who deletes things in Explorer and expected to see them.
    private void UpdateDeletedAppsEmptyText(bool empty)
    {
        if (!empty)
        {
            DeletedAppsEmptyText.Visibility = Visibility.Collapsed;
            return;
        }

        DeletedAppsEmptyText.Text = _settings.FileHistoryRetentionDays == 0 && _settings.ProgramHistoryRetentionDays == 0
            ? AppLocalization.T(
                "De geschiedenis staat uit. Je kunt hem aanzetten in Instellingen > Geschiedenis.",
                "History is turned off. You can turn it on in Settings > History.")
            : AppLocalization.T(
                "Nog niets verwijderd via Drop Uninstaller.\n\nHier verschijnen programma's die je met de app hebt verwijderd, bestanden die je op de app hebt gesleept, en items die definitief uit de Prullenbak zijn verwijderd.",
                "Nothing deleted with Drop Uninstaller yet.\n\nPrograms you uninstalled with the app, files you dropped onto it, and items permanently deleted from the Recycle Bin show up here.");
        DeletedAppsEmptyText.Visibility = Visibility.Visible;
    }

    private bool _appsFilterReady;
    private string _appsCategoryFilter = "All";

    private bool FilterByName(object item)
    {
        if (item is not AppMatchResult result)
            return false;

        if (_appsCategoryFilter == "Store" && !result.App.IsAppx)
            return false;
        if (_appsCategoryFilter == "Other" && result.App.IsAppx)
            return false;

        return string.IsNullOrWhiteSpace(SearchBox.Text) ||
               result.App.DisplayName.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase);
    }

    private void AppsCategorySegmented_Click(object sender, RoutedEventArgs e)
    {
        if (_appsFilterReady && sender is System.Windows.Controls.RadioButton button)
            SetAppsCategoryFilter((string)button.Tag);
    }

    private void AppsCategoryComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_appsFilterReady || AppsCategoryComboBox.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
            return;

        SetAppsCategoryFilter((string)item.Tag);
    }

    /// Keeps the segmented buttons and the dropdown in sync even though
    /// only one of them is ever visible at a time — resizing the window
    /// can swap which one shows, and it should reflect whatever was last
    /// picked rather than silently resetting to "All".
    private void SetAppsCategoryFilter(string tag)
    {
        if (_appsCategoryFilter == tag)
            return;

        _appsCategoryFilter = tag;

        AppsCategoryAllButton.IsChecked = tag == "All";
        AppsCategoryStoreButton.IsChecked = tag == "Store";
        AppsCategoryOtherButton.IsChecked = tag == "Other";

        AppsCategoryComboBox.SelectedItem = tag switch
        {
            "Store" => AppsCategoryStoreItem,
            "Other" => AppsCategoryOtherItem,
            _ => AppsCategoryAllItem
        };

        _resultsView.Refresh();
    }

    /// Shows the 3 options side by side when there's room for them, and
    /// falls back to the dropdown when there isn't — e.g. a narrower
    /// window, or longer button labels after a language switch.
    private void UpdateAppsCategoryLayout()
    {
        AppsCategorySegmentedPanel.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var fits = AppsCategorySegmentedPanel.DesiredSize.Width <= AppsCategoryHost.ActualWidth;

        AppsCategorySegmentedPanel.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
        AppsCategoryDropdownPanel.Visibility = fits ? Visibility.Collapsed : Visibility.Visible;
    }

    private void AppsCategoryHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateAppsCategoryLayout();
    }

    private void SearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        _resultsView.Refresh();
        _recycleBinListFilterView?.Refresh();
        _recycleBinIconsFilterView?.Refresh();
        _deletedAppsFilterView?.Refresh();
    }

    /// Escape clears the search box no matter what has focus, so the quick
    /// search can be dismissed without first clicking back into it.
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || string.IsNullOrEmpty(SearchBox.Text))
            return;

        e.Handled = true;
        SearchBox.Text = string.Empty;
    }

    // ---- Type-to-find: jump to an item by typing its first letter(s) ----

    private static readonly TimeSpan TypeAheadReset = TimeSpan.FromSeconds(1);
    private string _typeAhead = "";
    private DateTime _typeAheadLast;

    /// Like Explorer: whenever no text field has the focus, typing a letter
    /// selects the next item in the open list whose name starts with it —
    /// pressing the same letter again goes on to the next one, and typing a
    /// few letters quickly ("chr") jumps to the first name starting with
    /// that. Works on all three tabs, follows the list's current sort and
    /// search filter.
    private void Window_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]))
            return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            return;
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase or PasswordBox
            || Keyboard.FocusedElement is ComboBox { IsEditable: true })
            return;

        var target = ActiveTypeAheadList();
        if (target is null)
            return;
        var (list, nameOf) = target.Value;

        var now = DateTime.UtcNow;
        var typed = e.Text;
        if (string.IsNullOrWhiteSpace(typed) && (_typeAhead.Length == 0 || now - _typeAheadLast > TypeAheadReset))
            return; // a lone space is not a search

        _typeAhead = now - _typeAheadLast > TypeAheadReset ? typed : _typeAhead + typed;
        _typeAheadLast = now;

        var items = list.Items.Cast<object>().ToList();
        if (items.Count == 0)
            return;

        // "aaa" = cycle through names starting with "a"; anything else is a
        // prefix to find, starting at the current item so it stays put
        // while the typed prefix still matches it.
        var repeatOfOne = _typeAhead.Length > 1 && _typeAhead.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(_typeAhead[0]));
        var prefix = repeatOfOne ? _typeAhead[..1] : _typeAhead;
        var current = list.SelectedItem is { } sel ? items.IndexOf(sel) : -1;
        var start = repeatOfOne || _typeAhead.Length == 1 ? current + 1 : Math.Max(current, 0);

        for (var n = 0; n < items.Count; n++)
        {
            var item = items[(start + n) % items.Count];
            var name = nameOf(item);
            if (!name.StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase))
                continue;

            list.SelectedItems.Clear();
            list.SelectedItem = item;
            list.ScrollIntoView(item);
            list.UpdateLayout();
            if (list.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem container)
                container.Focus();
            break;
        }

        e.Handled = true;
    }

    private (ListBox List, Func<object, string> NameOf)? ActiveTypeAheadList()
    {
        if (ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
            return (ActiveRecycleBinList, o => (o as RecycleBinItem)?.Name ?? "");
        if (ReferenceEquals(MainTabControl.SelectedItem, AppsTab))
            return (AppsListView, o => (o as AppMatchResult)?.App.DisplayName ?? "");
        if (ReferenceEquals(MainTabControl.SelectedItem, DeletedAppsTab))
            return (DeletedAppsListView, o => (o as DeletedAppsRow)?.Name ?? "");
        return null;
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        // Items being dragged OUT of the Recycle Bin list must never be
        // accepted back by this window as a "delete these files" drop.
        // Plain text dragged within the search box stays the TextBox's own.
        if (sender is System.Windows.Controls.TextBox && !e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        e.Effects = !_draggingFromBin && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (_draggingFromBin || !e.Data.GetDataPresent(DataFormats.FileDrop))
            return;

        // Also wired to the search box's PreviewDrop: handled here so the
        // TextBox doesn't process it too and the window's own Drop doesn't
        // run a second time.
        e.Handled = true;

        var paths = (string[])e.Data.GetData(DataFormats.FileDrop);
        await ResolveAndUninstall(paths);
        UpdateBinIcon(true);
    }

    private enum DropClassification { NonProgram, Matched, Unmatched, ShortcutError, Protected, Ignore }

    private sealed record DropItem(string Dropped, DropClassification Classification, AppMatchResult? Row, string? DisplayTargetPath, string? ErrorMessage);

    private DropItem ClassifyDrop(string dropped)
    {
        // Checked before anything else, and regardless of file vs. folder
        // or any delete-without-asking setting: System32, C:\Windows,
        // Program Files, a drive root, ... must never be queued for delete.
        if (ProtectedPaths.IsProtected(dropped))
            return new DropItem(dropped, DropClassification.Protected, null, null, null);

        // Only .exe/.lnk drops are treated as "this looks like a program" —
        // everything else (documents, random files, folders, ...) is just
        // deleted straight to the Recycle Bin, no registry lookup involved.
        if (!LooksLikeProgram(dropped))
            return new DropItem(dropped, DropClassification.NonProgram, null, null, null);

        var targetPath = dropped;
        if (dropped.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                targetPath = new ShortcutResolver().Resolve(dropped).TargetPath;
            }
            catch (Exception ex)
            {
                return new DropItem(dropped, DropClassification.ShortcutError, null, null, ex.Message);
            }
        }

        var match = new PathAppMatcher().FindBestMatch(targetPath, _apps);
        if (match is null)
            return new DropItem(dropped, DropClassification.Unmatched, null, targetPath, null);

        var row = _results.FirstOrDefault(r => r.App.RegistryKeyPath == match.App.RegistryKeyPath);
        return row is null
            ? new DropItem(dropped, DropClassification.Ignore, null, null, null)
            : new DropItem(dropped, DropClassification.Matched, row, targetPath, null);
    }

    /// Single entry point for both a quick drop-onto-icon (one file, arg)
    /// and a multi-file drop onto the window. Dropped files are classified
    /// first and then handled bucket by bucket, so N files that land in the
    /// same bucket (e.g. "no registry match for any of these") produce ONE
    /// combined confirmation instead of N identical dialogs stacked on top
    /// of each other requiring N separate clicks.
    private async Task ResolveAndUninstall(IReadOnlyList<string> dropped)
    {
        var nonProgramFiles = new List<string>();
        var unmatchedFiles = new List<string>();
        var unmatchedDisplayPaths = new List<string>();
        var matchedRows = new List<AppMatchResult>();
        var shortcutErrors = new List<string>();
        var protectedPaths = new List<string>();

        foreach (var path in dropped)
        {
            var item = ClassifyDrop(path);
            switch (item.Classification)
            {
                case DropClassification.NonProgram:
                    nonProgramFiles.Add(path);
                    break;
                case DropClassification.Unmatched:
                    unmatchedFiles.Add(path);
                    unmatchedDisplayPaths.Add(item.DisplayTargetPath ?? path);
                    break;
                case DropClassification.Matched:
                    matchedRows.Add(item.Row!);
                    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        _droppedShortcuts[item.Row!.App.RegistryKeyPath] = path;
                    break;
                case DropClassification.ShortcutError:
                    shortcutErrors.Add($"{path}: {item.ErrorMessage}");
                    break;
                case DropClassification.Protected:
                    protectedPaths.Add(path);
                    break;
                case DropClassification.Ignore:
                    break;
            }
        }

        if (protectedPaths.Count > 0)
        {
            var text = string.Join("\n", protectedPaths);
            MessageBox.Show(this, AppLocalization.TF("Dit is een map die Windows zelf nodig heeft om te werken:\n{0}\n\nDeze wordt nooit verwijderd.", "This is a folder Windows itself needs to run:\n{0}\n\nThis will never be deleted.", text),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (shortcutErrors.Count > 0)
        {
            var text = string.Join("\n", shortcutErrors);
            MessageBox.Show(this, AppLocalization.TF("Kon {0} snelkoppeling(en) niet lezen:\n{1}", "Could not read {0} shortcut(s):\n{1}", shortcutErrors.Count, text),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        if (nonProgramFiles.Count > 0)
            DeleteDroppedFiles(nonProgramFiles);

        if (unmatchedFiles.Count > 0)
            DeleteUnmatchedFiles(unmatchedFiles, unmatchedDisplayPaths);

        if (matchedRows.Count > 0)
        {
            SearchBox.Text = string.Empty;
            AppsListView.SelectedItems.Clear();
            foreach (var row in matchedRows)
                AppsListView.SelectedItems.Add(row);
            AppsListView.ScrollIntoView(matchedRows[0]);

            // Each app still gets its own uninstall confirmation — unlike the
            // buckets above, these aren't identical boilerplate, they differ
            // per app (name, UninstallString, running-process warnings), so
            // there's no single combined message that could replace them.
            foreach (var row in matchedRows)
                await TryUninstallAsync(row);
        }
    }

    private Task ResolveAndUninstall(string dropped) => ResolveAndUninstall(new[] { dropped });

    private void DeleteUnmatchedFiles(List<string> droppedPaths, List<string> displayPaths)
    {
        var names = string.Join("\n", displayPaths);
        var message = droppedPaths.Count == 1
            ? AppLocalization.TF("Dit lijkt een programma, maar er is geen passende registry-installatie voor gevonden:\n{0}\n\nAutomatisch uninstallen is hiervoor niet mogelijk.\n\nWil je het bestand alsnog verwijderen (naar de Prullenbak)?", "This looks like a program, but no matching registry installation was found for it:\n{0}\n\nAutomatic uninstall is not possible for this.\n\nDo you want to delete the file anyway (to the Recycle Bin)?", names)
            : AppLocalization.TF("Dit lijken {0} programma's, maar er is geen passende registry-installatie voor gevonden:\n\n{1}\n\nAutomatisch uninstallen is hiervoor niet mogelijk.\n\nWil je deze bestanden alsnog verwijderen (naar de Prullenbak)?", "These look like {0} programs, but no matching registry installation was found for them:\n\n{1}\n\nAutomatic uninstall is not possible for these.\n\nDo you want to delete these files anyway (to the Recycle Bin)?", droppedPaths.Count, names);

        var delete = MessageBox.Show(this, message, "Drop Uninstaller", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (delete != MessageBoxResult.Yes)
            return;

        var errors = new List<string>();
        for (var i = 0; i < droppedPaths.Count; i++)
        {
            var dropped = droppedPaths[i];
            var target = displayPaths[i];
            // The dialog above names and promises to delete `target` (the
            // shortcut's resolved program, when `dropped` was a .lnk) — so
            // that's what has to go, not just the shortcut that pointed at
            // it, or "delete anyway" silently leaves the actual program in
            // place and only trashes the shortcut. When they're the same
            // path (a plain .exe was dropped, no shortcut involved), this is
            // just the one file.
            var toDelete = string.Equals(dropped, target, StringComparison.OrdinalIgnoreCase)
                ? new[] { target }
                : new[] { target, dropped };

            foreach (var path in toDelete)
            {
                try
                {
                    FileRecycler.RecycleToBin(path);
                    DeletionHistory.Record(Path.GetFileName(path.TrimEnd('\\')), DeletionKind.File, _settings, path);
                }
                catch (Exception ex)
                {
                    errors.Add($"{Path.GetFileName(path.TrimEnd('\\'))}: {ex.Message}");
                }
            }
        }

        if (errors.Count > 0)
        {
            var text = string.Join("\n", errors);
            MessageBox.Show(this, AppLocalization.TF("Kon {0} bestand(en) niet verwijderen:\n{1}", "Could not delete {0} file(s):\n{1}", errors.Count, text),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeleteDroppedFiles(List<string> paths)
    {
        // The full path, not just the file name: a bare name like "data"
        // gives no hint that it's actually a whole folder several levels
        // deep, which is exactly the case where the user most needs to see
        // what they're about to send to the Recycle Bin.
        var names = string.Join("\n", paths.Select(p => p.TrimEnd('\\')));

        if (!_settings.InstantDeleteNonPrograms)
        {
            var message = paths.Count == 1
                ? AppLocalization.TF("'{0}' naar de Prullenbak verplaatsen?", "Move '{0}' to the Recycle Bin?", names)
                : AppLocalization.TF("{0} bestanden naar de Prullenbak verplaatsen?\n\n{1}", "Move {0} files to the Recycle Bin?\n\n{1}", paths.Count, names);

            var confirmed = MessageBox.Show(this, message,
                AppLocalization.T("Bevestig verwijderen", "Confirm delete"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);

            if (confirmed != MessageBoxResult.Yes)
                return;
        }

        var errors = new List<string>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path.TrimEnd('\\'));
            try
            {
                FileRecycler.RecycleToBin(path);
                DeletionHistory.Record(name, DeletionKind.File, _settings, path);
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }

        if (errors.Count == 0)
            return;

        var errorText = string.Join("\n", errors);
        MessageBox.Show(this, AppLocalization.TF("Kon {0} bestand(en) niet verwijderen:\n{1}", "Could not delete {0} file(s):\n{1}", errors.Count, errorText),
            "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    /// Settings > Notifications: at every normal start, explain anything
    /// StartupNotifications found wrong (e.g. a drive almost full) — in the
    /// app (skipped when started hidden in the background, since there's no
    /// window to show it on), as a Windows notification, or both.
    private async void CheckStartupNotifications()
    {
        if (!_settings.NotifyInAppOnStartup && !_settings.NotifyWindowsOnStartup)
            return;

        BinStatus? status = null;
        try
        {
            status = await StaTask.Run(AutoDeleteService.ReadStatus);
        }
        catch
        {
            // Bin status is optional here — a drive-only problem still shows.
        }

        var problems = StartupNotifications.Collect(_settings, status);
        if (problems.Count == 0)
            return;

        var title = AppLocalization.T("Drop Uninstaller — waarschuwing", "Drop Uninstaller — warning");
        var message = string.Join("\n", problems);

        if (_settings.NotifyWindowsOnStartup)
            WindowsToast.Show(title, message, _tray);

        if (_settings.NotifyInAppOnStartup && !StartedInBackground)
            InfoDialog.Show(this, message, title, AppLocalization.T("OK", "OK"), _settings.Theme == "dark");
    }

    private async void CheckForUpdatesOnStartup()
    {
        if (!_settings.AutoCheckForUpdates)
            return;

        var update = await UpdateChecker.CheckForUpdateAsync();
        if (update is null)
            return;

        var dark = _settings.Theme == "dark";
        var confirmed = ConfirmDialog.Show(this,
            AppLocalization.TF("Er is een nieuwe versie beschikbaar: v{0} (jij hebt v{1}).\n\nNu downloaden en installeren?", "A new version is available: v{0} (you have v{1}).\n\nDownload and install now?", update.Version, UpdateChecker.CurrentVersion),
            AppLocalization.T("Update beschikbaar", "Update available"),
            AppLocalization.T("Downloaden en installeren", "Download and install"),
            AppLocalization.T("Niet nu", "Not now"), dark);

        if (!confirmed)
            return;

        await InstallUpdateAsync(update);
    }

    /// Downloads and starts the installer for a found update (or opens the
    /// release page when the release has no installer attached). Used by the
    /// start-up prompt and by Settings > About.
    public async Task InstallUpdateAsync(UpdateChecker.UpdateInfo update)
    {
        if (string.IsNullOrWhiteSpace(update.InstallerUrl))
        {
            // No installer attached to this release — fall back to the
            // release page so the user can grab it manually.
            try
            {
                Process.Start(new ProcessStartInfo(update.ReleaseUrl) { UseShellExecute = true });
            }
            catch
            {
                // Best effort — opening the browser failed, nothing more to do.
            }
            return;
        }

        try
        {
            await UpdateChecker.DownloadAndRunInstallerAsync(update);
            // The installer closes and relaunches this app itself
            // (CloseApplications/RestartApplications in the .iss) — exit
            // cleanly now rather than racing it. (With the background
            // service on, the close button only hides the window — this
            // has to be a real exit.)
            _reallyExit = true;
            _tray?.Dispose();
            _tray = null;
            BackgroundHost.Release();
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon update niet downloaden:\n{0}", "Could not download the update:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        new SettingsWindow(_settings) { Owner = this }.ShowDialog();

        // The icon settings may have changed (on/off, "!" threshold).
        UpdateBinIcon(true);

        AppLocalization.Apply(_settings.Language);
        AppDisplayOptions.Apply(_settings.ShowFileExtensions);
        ApplyLanguageTexts();
        ApplyTheme();

        // Background service switched on/off, or language/theme changed.
        ApplyBackgroundService();
        EnsureEmptyBinVerb();
        _tray?.ApplyTexts();
        _tray?.ApplyTheme(_settings.Theme == "dark");

        // Rescan() otherwise skips the rebind when nothing in the scan
        // results changed — ShowFileExtensions only affects how the Name
        // column's converter renders, not the signature, so it needs a
        // forced rebind to actually show up without waiting for the next
        // real change.
        _lastResultsSignature = null;
        Rescan();
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (RecycleBinTab is not null && ReferenceEquals(MainTabControl.SelectedItem, RecycleBinTab))
        {
            DeleteSelectedRecycleBinItems();
            return;
        }

        await UninstallSelectedAppsAsync();
    }

    private async Task UninstallSelectedAppsAsync()
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().ToList();
        if (selected.Count == 0)
            return;

        foreach (var app in selected)
            await TryUninstallAsync(app);
    }

    /// Makes sure the app isn't running before its uninstaller starts, the
    /// way Task Manager's "End task" would: ask it to close (tray apps
    /// included), and only if it's still there after that, offer to
    /// terminate it — and only if Windows won't let us, send the user to
    /// Task Manager. Returns false when the user chose to stop.
    private async Task<bool> StopRunningAppAsync(InstalledApp app, IEnumerable<string>? extraFolders = null)
    {
        var processes = await Task.Run(() => new RunningProcessChecker().FindRunningProcesses(app, extraFolders));
        if (processes.Count == 0)
            return true;

        try
        {
            string Names(IEnumerable<Process> list) =>
                string.Join(", ", list.Select(p => SafeProcessName(p)).Distinct(StringComparer.OrdinalIgnoreCase));

            var first = MessageBox.Show(this,
                AppLocalization.TF(
                    "'{0}' draait nog ({1}).\n\nJa = afsluiten en dan verdergaan.\nNee = toch doorgaan terwijl het draait (kan resten of fouten geven).\nAnnuleren = stoppen.",
                    "'{0}' is still running ({1}).\n\nYes = close it and continue.\nNo = continue anyway while it runs (may leave leftovers or cause errors).\nCancel = stop.",
                    app.DisplayName, Names(processes)),
                AppLocalization.T("Programma draait nog", "Program is still running"),
                MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.Yes);

            if (first == MessageBoxResult.Cancel)
                return false;
            if (first == MessageBoxResult.No)
                return true;

            var timeout = TimeSpan.FromSeconds(5);
            List<Process> remaining;
            using (new WaitCursor())
                remaining = await ProcessStopper.CloseGracefullyAsync(processes, timeout);

            while (remaining.Count > 0)
            {
                var next = MessageBox.Show(this,
                    AppLocalization.TF(
                        "'{0}' is na 5 seconden nog niet gesloten ({1}). Misschien vraagt het programma nog of je iets wilt opslaan — kijk even in de taakbalk.\n\nJa = geforceerd beëindigen, zoals 'Taak beëindigen' in Taakbeheer (niet-opgeslagen werk gaat verloren).\nNee = nog 5 seconden wachten.\nAnnuleren = stoppen.",
                        "'{0}' still hasn't closed after 5 seconds ({1}). It may be asking whether to save something — check the taskbar.\n\nYes = force it to stop, like 'End task' in Task Manager (unsaved work is lost).\nNo = wait another 5 seconds.\nCancel = stop.",
                        app.DisplayName, Names(remaining)),
                    AppLocalization.T("Programma sluit niet", "Program won't close"),
                    MessageBoxButton.YesNoCancel, MessageBoxImage.Warning, MessageBoxResult.No);

                if (next == MessageBoxResult.Cancel)
                    return false;

                if (next == MessageBoxResult.No)
                {
                    using (new WaitCursor())
                        remaining = await ProcessStopper.WaitForExitAsync(remaining, timeout);
                    continue;
                }

                using (new WaitCursor())
                    remaining = await ProcessStopper.ForceStopAsync(remaining);

                // Only what Windows refused to stop (running as administrator,
                // a protected service) ends up here — Task Manager can.
                while (remaining.Count > 0)
                {
                    var openTaskManager = MessageBox.Show(this,
                        AppLocalization.TF(
                            "Windows laat Drop Uninstaller '{0}' niet stoppen (het draait waarschijnlijk als beheerder).\n\nOK = Taakbeheer openen. Beëindig daar het proces en klik daarna hier opnieuw op OK om verder te gaan.\nAnnuleren = stoppen.",
                            "Windows won't let Drop Uninstaller stop '{0}' (it's probably running as administrator).\n\nOK = open Task Manager. End the process there, then click OK here again to continue.\nCancel = stop.",
                            Names(remaining)),
                        AppLocalization.T("Taakbeheer nodig", "Task Manager needed"),
                        MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.OK);

                    if (openTaskManager != MessageBoxResult.OK)
                        return false;

                    if (remaining.All(ProcessStopper.IsRunning))
                        ProcessStopper.OpenTaskManager();

                    remaining = remaining.Where(ProcessStopper.IsRunning).ToList();
                }
            }

            return true;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static string SafeProcessName(Process process)
    {
        try
        {
            return process.ProcessName + ".exe";
        }
        catch
        {
            return $"PID {process.Id}";
        }
    }

    private sealed class WaitCursor : IDisposable
    {
        private readonly Cursor? _previous = Mouse.OverrideCursor;
        public WaitCursor() => Mouse.OverrideCursor = Cursors.Wait;
        public void Dispose() => Mouse.OverrideCursor = _previous;
    }

    private async Task TryUninstallAsync(AppMatchResult selected)
    {
        if (selected.App.IsAppx)
        {
            await TryUninstallAppxAsync(selected);
            return;
        }

        // Every way this program can be uninstalled, best first: its own
        // UninstallString, then msiexec / the cached bundle exe / the quiet
        // variant when that one can't be started.
        var commands = UninstallLauncher.Candidates(selected.App);
        if (commands.Count == 0)
        {
            await OfferForceRemoveAsync(selected, AppLocalization.TF("'{0}' heeft geen uninstaller (geen UninstallString in de registry).", "'{0}' has no uninstaller (no UninstallString in the registry).", selected.App.DisplayName));
            return;
        }

        var uninstallString = commands[0];

        // The program as Windows really has it: for a bundle the visible
        // entry points at an installer cache, while the program runs from
        // the folder of its hidden MSI part.
        var family = await Task.Run(() => ProgramFamily.Build(selected.App));

        if (!await StopRunningAppAsync(selected.App, family.Folders))
            return;

        if (!_settings.InstantUninstall)
        {
            var warning = selected.Status switch
            {
                MatchStatus.Mismatch => AppLocalization.TF("\n\nLET OP: de shortcut van deze app wijst naar een andere map dan de registry-installatie ({0}). Controleer of dit echt de juiste app is voor je verdergaat.", "\n\nWARNING: this app's shortcut points to a different folder than the registry installation ({0}). Make sure this is really the right app before continuing.", selected.Reason),
                MatchStatus.NoShortcut => AppLocalization.T(
                    "\n\nLET OP: er is geen Start Menu-snelkoppeling gevonden die bij deze naam past. Controleer dat dit de juiste registry-entry is voor je verdergaat.",
                    "\n\nWARNING: no Start Menu shortcut matching this name was found. Make sure this is the right registry entry before continuing."),
                _ => string.Empty
            };

            var confirmed = MessageBox.Show(this,
                AppLocalization.TF("'{0}' de-installeren?\n\nUninstallString:\n{1}{2}\n\nDit start de uninstaller van de app zelf en kan niet ongedaan gemaakt worden.", "Uninstall '{0}'?\n\nUninstallString:\n{1}{2}\n\nThis starts the app's own uninstaller and cannot be undone.", selected.App.DisplayName, uninstallString, warning),
                AppLocalization.T("Bevestig uninstall", "Confirm uninstall"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

            if (confirmed != MessageBoxResult.Yes)
                return;
        }

        Process? uninstaller = null;
        Exception? firstError = null;
        foreach (var command in commands)
        {
            try
            {
                uninstaller = new UninstallLauncher().Launch(command);
                break;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                // The user declined the UAC prompt: that's a "no", not a
                // broken uninstaller — don't try the next way.
                return;
            }
            catch (Exception ex)
            {
                firstError ??= ex;
                ErrorLog.Write(ex, $"Uninstall command failed for '{selected.App.DisplayName}': {command}");
            }
        }

        if (uninstaller is null)
        {
            // Most often: the uninstaller .exe is already gone (half-removed
            // program, deleted folder) — the case forcing is meant for.
            await OfferForceRemoveAsync(selected, AppLocalization.TF("Kon de uninstaller van '{0}' niet starten:\n{1}", "Could not start the uninstaller of '{0}':\n{1}", selected.App.DisplayName, firstError?.Message ?? ""));
            return;
        }

        _launchedUninstallers[selected.App.RegistryKeyPath] = uninstaller;

        // Launching isn't uninstalling: the user can still cancel inside
        // the program's own uninstaller. Recorded as pending with the
        // registry key, and only shown in "Verwijderd" once that key is
        // really gone (see DeletionHistory.LoadPruned).
        DeletionHistory.Record(selected.App.DisplayName, DeletionKind.Program, _settings,
            selected.App.InstallLocation ?? selected.Shortcut?.TargetPath ?? "",
            selected.App.RegistryKeyPath);

        WatchForLeftovers(selected.App, family);
    }

    /// Uninstallers started from here, by the app's registry key — so a
    /// forced removal can stop one that hangs. Only the process we started
    /// itself: many uninstallers hand over to a copy in %TEMP% and exit at
    /// once, and those are caught by the app's own folder instead (or not
    /// at all, which is why the user can always use Task Manager).
    private readonly Dictionary<string, Process> _launchedUninstallers = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _forceRemoved = new(StringComparer.OrdinalIgnoreCase);

    private async Task OfferForceRemoveAsync(AppMatchResult selected, string problem)
    {
        var go = ConfirmDialog.Show(this,
            problem + "\n\n" + AppLocalization.T(
                "Wil je het programma geforceerd verwijderen? Je ziet eerst precies welke mappen en registry-sleutels dan weggaan.",
                "Do you want to force remove the program? You'll first see exactly which folders and registry keys would go."),
            AppLocalization.T("Uninstaller werkt niet", "Uninstaller doesn't work"),
            AppLocalization.T("Geforceerd verwijderen…", "Force remove…"),
            AppLocalization.T("Annuleren", "Cancel"), _settings.Theme == "dark");
        if (go)
            await ForceRemoveAsync(selected);
    }

    /// Removes a program without (or after a failed run of) its own
    /// uninstaller: stops it and any uninstaller of it still running, then
    /// lets the user confirm, per item, its install folder, uninstall entry,
    /// shortcut and leftovers (ForcedRemoval) in the leftover window.
    private async Task ForceRemoveAsync(AppMatchResult selected)
    {
        var app = selected.App;

        if (_launchedUninstallers.TryGetValue(app.RegistryKeyPath, out var uninstaller) && ProcessStopper.IsRunning(uninstaller))
        {
            var stop = ConfirmDialog.Show(this,
                AppLocalization.TF("De uninstaller van '{0}' die eerder gestart is, draait nog. Die wordt eerst gestopt.", "The uninstaller of '{0}' started earlier is still running. It will be stopped first.", app.DisplayName),
                AppLocalization.T("Uninstaller stoppen", "Stop uninstaller"),
                AppLocalization.T("Stoppen en doorgaan", "Stop and continue"),
                AppLocalization.T("Annuleren", "Cancel"), _settings.Theme == "dark");
            if (!stop)
                return;

            using (new WaitCursor())
                await ProcessStopper.ForceStopAsync(new[] { uninstaller });
        }

        // The program itself, its services and its hidden parts: removing
        // just the entry of a program that's still installed or running
        // would only hide it from Windows (seen with a VPN bundle whose
        // service and MSI product stayed behind).
        var family = await Task.Run(() => ProgramFamily.Build(app));
        if (!await MakeSureProgramIsInactiveAsync(family))
            return;

        ForcedRemoval.Plan plan;
        using (new WaitCursor())
        {
            plan = await Task.Run(() =>
                // The family from before any MSI part was uninstalled: its
                // entries (and so their install folders) may be gone now.
                ForcedRemoval.Build(selected, new RegistryUninstallScanner().ScanAll().ToList(), family));
        }

        if (plan.Items.Count == 0)
        {
            MessageBox.Show(this,
                AppLocalization.TF("Er is niets meer van '{0}' gevonden om te verwijderen.", "Nothing of '{0}' was found to remove.", app.DisplayName),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Information);
            Rescan();
            return;
        }

        // A leftover watch from an earlier (failed) uninstall of this app
        // would otherwise offer the unticked items a second time.
        _forceRemoved.Add(app.RegistryKeyPath);

        LeftoverWindow.ShowForced(this, app.DisplayName, plan, _settings.Theme == "dark", _settings);

        // Its uninstall entry gone = it's off the programs list: record it
        // (unless the earlier uninstall attempt already did, as pending).
        if (!DeletionHistory.RegistryKeyExists(app.RegistryKeyPath) && !_launchedUninstallers.ContainsKey(app.RegistryKeyPath))
        {
            DeletionHistory.Record(app.DisplayName, DeletionKind.Program, _settings,
                app.InstallLocation ?? selected.Shortcut?.TargetPath ?? "", app.RegistryKeyPath);
        }

        Rescan();
    }

    /// Before a forced removal: nothing of the program may still run, and
    /// none of its parts may still be installed through Windows Installer.
    /// Offers to close what runs (processes and services) and to run the MSI
    /// uninstaller of its hidden parts. Returns false when the user stops,
    /// or when something can't be got rid of — force removing is then
    /// refused rather than hiding a program that's still there.
    private async Task<bool> MakeSureProgramIsInactiveAsync(ProgramFamily family)
    {
        var name = family.Main.DisplayName;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var live = await Task.Run(family.CheckLive);
            if (!live.IsAlive)
                return true;

            if (live.HasRunning)
            {
                var close = Ask(
                    AppLocalization.TF(
                        "'{0}' is nog actief op deze pc:\n\n{1}\n\nAls je het nu geforceerd verwijdert, verdwijnt het alleen uit de lijst van Windows terwijl het blijft draaien. Eerst afsluiten? Niet-opgeslagen werk erin gaat verloren.",
                        "'{0}' is still active on this PC:\n\n{1}\n\nForce removing it now would only take it off Windows' list while it keeps running. Close it first? Unsaved work in it is lost.",
                        name, DescribeLive(live)),
                    AppLocalization.T("Programma is nog actief", "Program is still active"),
                    AppLocalization.T("Afsluiten en doorgaan", "Close and continue"),
                    AppLocalization.T("Annuleren", "Cancel"));
                if (!close || !await StopLiveAsync(live))
                    return false;
                continue;
            }

            var uninstallParts = Ask(
                AppLocalization.TF(
                    "'{0}' is nog geïnstalleerd via Windows Installer:\n\n{1}\n\nAlleen de vermelding verwijderen zou het verbergen voor Windows terwijl het op je pc blijft. Eerst de uninstaller van deze onderdelen uitvoeren?",
                    "'{0}' is still installed through Windows Installer:\n\n{1}\n\nRemoving only its entry would hide it from Windows while it stays on your PC. Run the uninstaller of these parts first?",
                    name, DescribeLive(live)),
                AppLocalization.T("Programma is nog geïnstalleerd", "Program is still installed"),
                AppLocalization.T("Onderdelen de-installeren", "Uninstall parts"),
                AppLocalization.T("Annuleren", "Cancel"));
            if (!uninstallParts || !await UninstallMsiPartsAsync(live.RegisteredMsiProducts))
                return false;
        }

        using var still = await Task.Run(family.CheckLive);
        if (!still.IsAlive)
            return true;

        Inform(
            AppLocalization.TF(
                "'{0}' is nog niet weg:\n\n{1}\n\nGeforceerd verwijderen gaat daarom niet door: het programma zou dan onzichtbaar worden voor Windows terwijl het nog op je pc staat. Start de pc opnieuw op en probeer het daarna nog eens.",
                "'{0}' is not gone yet:\n\n{1}\n\nSo force removal won't go ahead: the program would become invisible to Windows while it's still on your PC. Restart the PC and try again afterwards.",
                name, DescribeLive(still)),
            AppLocalization.T("Kan niet geforceerd verwijderen", "Can't force remove"));
        return false;
    }

    /// One line per thing that's still there.
    private static string DescribeLive(ProgramLiveState live)
    {
        var lines = new List<string>();
        lines.AddRange(live.Processes.Select(SafeProcessName).Distinct(StringComparer.OrdinalIgnoreCase));
        lines.AddRange(live.Services.Where(s => s.Running)
            .Select(s => AppLocalization.TF("{0} (dienst)", "{0} (service)", s.DisplayName)));
        lines.AddRange(live.RegisteredMsiProducts
            .Select(p => AppLocalization.TF("{0} (Windows Installer)", "{0} (Windows Installer)", p.DisplayName)));
        return string.Join("\n", lines.Select(l => "• " + l));
    }

    /// Closes the program's processes (politely first) and stops its
    /// services. Whatever this app may not stop itself — services, and
    /// processes running as administrator — goes to one elevated step.
    private async Task<bool> StopLiveAsync(ProgramLiveState live)
    {
        List<Process> remaining;
        using (new WaitCursor())
        {
            remaining = await ProcessStopper.CloseGracefullyAsync(live.Processes, TimeSpan.FromSeconds(5));
            if (remaining.Count > 0)
                remaining = await ProcessStopper.ForceStopAsync(remaining);
        }

        var services = live.Services.Where(s => s.Running).ToList();
        if (remaining.Count == 0 && services.Count == 0)
            return true;

        try
        {
            var ids = remaining.Select(p => p.Id).ToList();
            using (new WaitCursor())
                await Task.Run(() => ProgramFamily.StopElevated(services, ids));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "Stopping program processes/services");
            return true; // the next check shows what's still running
        }
    }

    /// Runs `msiexec /x` for each hidden MSI part, one after the other.
    /// False when the user declined a UAC prompt.
    private static async Task<bool> UninstallMsiPartsAsync(IEnumerable<InstalledApp> products)
    {
        foreach (var product in products)
        {
            if (product.ProductCode is not { } code)
                continue;
            try
            {
                using var msi = new UninstallLauncher().Launch($"msiexec.exe /x {code}");
                await msi.WaitForExitAsync();
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                return false;
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex, $"msiexec /x {code}");
            }
        }

        return true;
    }

    /// A yes/no question that also works while the main window is hidden
    /// (a quick action waiting for its uninstall to finish).
    private bool Ask(string message, string title, string yesText, string noText)
    {
        var dark = _settings.Theme == "dark";
        return IsVisible
            ? ConfirmDialog.Show(this, message, title, yesText, noText, dark)
            : ConfirmDialog.ShowStandalone(message, title, yesText, noText, dark);
    }

    private void Inform(string message, string title)
    {
        var dark = _settings.Theme == "dark";
        var ok = AppLocalization.T("OK", "OK");
        if (IsVisible)
            InfoDialog.Show(this, message, title, ok, dark);
        else
            InfoDialog.ShowStandalone(message, title, ok, dark);
    }

    private async void ForceRemoveAppMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().ToList();
        if (selected.Count != 1 || selected[0].App.IsAppx)
            return;

        await ForceRemoveAsync(selected[0]);
    }

    /// Store/UWP apps have no UninstallString to launch — they're removed
    /// directly via Remove-AppxPackage instead (see AppxPackageScanner),
    /// which runs synchronously, so the list is rescanned right after.
    private async Task TryUninstallAppxAsync(AppMatchResult selected)
    {
        if (string.IsNullOrWhiteSpace(selected.App.AppxPackageFullName))
            return;

        if (!_settings.InstantUninstall)
        {
            var confirmed = MessageBox.Show(this,
                AppLocalization.TF("'{0}' (Microsoft Store-app) de-installeren?\n\nDit kan niet ongedaan gemaakt worden.", "Uninstall '{0}' (Microsoft Store app)?\n\nThis cannot be undone.", selected.App.DisplayName),
                AppLocalization.T("Bevestig uninstall", "Confirm uninstall"), MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

            if (confirmed != MessageBoxResult.Yes)
                return;
        }

        try
        {
            await Task.Run(() => AppxPackageScanner.Remove(selected.App.AppxPackageFullName));
            DeletionHistory.Record(selected.App.DisplayName, DeletionKind.Program, _settings, selected.App.InstallLocation ?? "");
            Rescan();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon Store-app niet verwijderen:\n{0}", "Could not remove Store app:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // Store apps get no leftover scan: Windows removes their data
    // (AppData\Local\Packages\<family>) itself, and a name-only search
    // would just risk matching an unrelated desktop app's folders.

    private static readonly TimeSpan LeftoverWatchTimeout = TimeSpan.FromMinutes(30);
    private readonly SemaphoreSlim _leftoverDialogGate = new(1, 1);
    private readonly List<Task> _leftoverWatches = new();

    /// Started for a single drop-onto-icon / context-menu action rather than
    /// opened to browse the list.
    private bool _isQuickAction;

    /// A quick action used to close the app the moment the uninstaller was
    /// launched — which also ended the leftover watch, so the cleanup offer
    /// never came for exactly the way most uninstalls are started. Now the
    /// (already minimised) window steps out of sight and the app only exits
    /// once the uninstall has finished and any leftovers were dealt with,
    /// or the watch timed out.
    private async Task FinishQuickActionAsync()
    {
        if (_leftoverWatches.Count > 0)
        {
            Hide();
            await Task.WhenAll(_leftoverWatches);
        }

        Close();
    }

    /// The .lnk the user dropped to start an uninstall, by registry key:
    /// it may live outside the desktop/Start menu folders the leftover
    /// scan looks in, and once the app is gone it's a dead shortcut too.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _droppedShortcuts =
        new(StringComparer.OrdinalIgnoreCase);

    private void WatchForLeftovers(InstalledApp app, ProgramFamily family) =>
        _leftoverWatches.Add(WatchForLeftoversAsync(app, family));

    /// Launching an uninstaller isn't the same as it being done — the user
    /// can still be clicking through it, or cancel. Its registry key
    /// disappearing is the one reliable "finished" signal (the same one
    /// DeletionHistory uses), so that's polled here, independently of the
    /// list's auto-refresh, which may be switched off or paused while the
    /// window is hidden. Gives up silently after LeftoverWatchTimeout
    /// (cancelled, or an uninstaller that never removes its own key).
    private async Task WatchForLeftoversAsync(InstalledApp app, ProgramFamily family)
    {
        var deadline = DateTime.UtcNow + LeftoverWatchTimeout;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2));
            if (DeletionHistory.RegistryKeyExists(app.RegistryKeyPath))
                continue;

            if (!await VerifyFullyRemovedAsync(family))
                return;

            await OfferLeftoverCleanup(app, family);
            return;
        }
    }

    /// The entry being gone doesn't prove the program is: a bundle can drop
    /// its own entry while its MSI part or service stays. Checked a few
    /// times over ~10 seconds (an uninstaller may still be finishing up);
    /// if something is still there, the user is told what, and offered to
    /// remove the rest. False when the program is (still) not gone — the
    /// leftover scan is skipped then, it'd only find the live program.
    private async Task<bool> VerifyFullyRemovedAsync(ProgramFamily family)
    {
        if (_forceRemoved.Contains(family.Main.RegistryKeyPath))
            return true;

        for (var i = 0; i < 5; i++)
        {
            using var live = await Task.Run(family.CheckLive);
            if (!live.IsAlive)
                return true;
            if (i < 4)
            {
                await Task.Delay(TimeSpan.FromSeconds(2));
                continue;
            }

            await _leftoverDialogGate.WaitAsync();
            try
            {
                if (!IsLoaded)
                    return false;
                if (!_isQuickAction && !IsVisible)
                    ShowFromTray();

                var removeRest = Ask(
                    AppLocalization.TF(
                        "De uninstaller van '{0}' is klaar en het staat niet meer in de lijst, maar het is niet volledig verwijderd:\n\n{1}\n\nDe rest ook verwijderen?",
                        "The uninstaller of '{0}' has finished and it's no longer listed, but it wasn't fully removed:\n\n{1}\n\nRemove the rest too?",
                        family.Main.DisplayName, DescribeLive(live)),
                    AppLocalization.T("Niet volledig verwijderd", "Not fully removed"),
                    AppLocalization.T("Rest verwijderen", "Remove the rest"),
                    AppLocalization.T("Niet nu", "Not now"));
                if (!removeRest)
                    return false;
            }
            finally
            {
                _leftoverDialogGate.Release();
            }

            return await MakeSureProgramIsInactiveAsync(family);
        }

        return true;
    }

    private async Task OfferLeftoverCleanup(InstalledApp app, ProgramFamily family)
    {
        // Already handled in full by a forced removal.
        if (_forceRemoved.Contains(app.RegistryKeyPath))
            return;

        List<LeftoverItem> items;
        var preselected = new HashSet<LeftoverItem>();
        var autoRemove = _settings.AutoRemoveBrokenShortcuts;
        _droppedShortcuts.Remove(app.RegistryKeyPath, out var droppedLnk);
        try
        {
            // A fresh scan, not _apps: that list can be minutes old (or not
            // refreshed at all), and whatever is installed *now* decides
            // what still counts as in use.
            items = await Task.Run(() =>
            {
                var installed = new RegistryUninstallScanner().ScanAll().ToList();
                var found = LeftoverScanner.Scan(app, installed);

                // The program's own install folders (also those of hidden
                // parts, e.g. Program Files\Vendor\1.2.3 of a bundle) when
                // the uninstaller left them: the scanner only looks in
                // AppData/ProgramData. Ticked only when named after the app.
                foreach (var folder in family.Folders)
                {
                    if (!Directory.Exists(folder)
                        || found.Any(i => string.Equals(i.Path.TrimEnd('\\'), folder, StringComparison.OrdinalIgnoreCase))
                        || ForcedRemoval.CheckInstallFolder(folder, installed) is not null)
                        continue;
                    var item = new LeftoverItem(LeftoverKind.Folder, folder);
                    found.Add(item);
                    if (LeftoverScanner.NameBelongsTo(Path.GetFileName(folder), app))
                        preselected.Add(item);
                }

                // Services, drivers, tasks, startup entries, firewall rules,
                // shell extensions and companion programs it left behind.
                foreach (var system in SystemLeftoverScanner.Scan(
                             app, family.Folders, installed, family.All.Select(a => a.RegistryKeyPath).ToList()))
                {
                    // A traced folder or key the name scan found as well.
                    var item = found.FirstOrDefault(i => i.Kind == system.Item.Kind
                                                         && string.Equals(i.Path.TrimEnd('\\'), system.Item.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                                                         && string.Equals(i.Name, system.Item.Name, StringComparison.OrdinalIgnoreCase));
                    if (item is null)
                    {
                        item = system.Item;
                        found.Add(item);
                    }
                    if (system.Dead && item.Kind is not (LeftoverKind.DriverPackage or LeftoverKind.Program))
                        preselected.Add(item);
                }

                var extra = droppedLnk is null ? Array.Empty<string>() : new[] { droppedLnk };
                var shortcuts = LeftoverScanner.ScanShortcuts(app, installed, extra);

                // Broken ones can't open anything anymore: with the setting
                // on they go to the Recycle Bin right away. Any that can't
                // be removed without admin rights (Public desktop, the
                // all-users Start menu) still show up below, ticked — only
                // the user's own profile is tried silently, since the shell
                // would pop up its own permission dialog for the rest.
                var failed = new HashSet<LeftoverItem>();
                if (autoRemove)
                {
                    var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\') + "\\";
                    var broken = shortcuts.Where(s => s.Broken).Select(s => s.Item).ToList();
                    var tryNow = broken
                        .Where(i => i.Path.StartsWith(profile, StringComparison.OrdinalIgnoreCase) && !LeftoverRemover.NeedsAdmin(i))
                        .ToList();
                    failed.UnionWith(broken.Except(tryNow));
                    failed.UnionWith(LeftoverRemover.Remove(tryNow).Select(f => f.Item));
                }

                foreach (var (shortcut, broken) in shortcuts)
                {
                    if (autoRemove && broken && !failed.Contains(shortcut))
                        continue;
                    found.Add(shortcut);
                    if (broken)
                        preselected.Add(shortcut);
                }
                return found;
            });
        }
        catch
        {
            return; // a best-effort extra; never let it surface as an error
        }

        if (items.Count == 0)
            return;

        // One window at a time when several uninstalls finish together.
        await _leftoverDialogGate.WaitAsync();
        try
        {
            if (!IsLoaded)
                return;

            var dark = _settings.Theme == "dark";
            if (_isQuickAction)
            {
                // No list window to come back to — just the question itself.
                LeftoverWindow.ShowStandalone(app.DisplayName, items, dark, preselected);
                return;
            }

            if (!IsVisible)
                ShowFromTray();
            Activate();

            LeftoverWindow.Show(this, app.DisplayName, items, dark, preselected);
        }
        finally
        {
            _leftoverDialogGate.Release();
        }
    }

    private void AppsContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().ToList();
        var hasSelection = selected.Count > 0;
        var single = selected.Count == 1 ? selected[0] : null;
        var hasPath = single is not null && !string.IsNullOrWhiteSpace(GetAppPath(single));
        var isAppx = single?.App.IsAppx ?? false;

        // Making a desktop shortcut is a hassle for Store apps (no .exe to
        // point at), so that option is offered for them, first in the menu.
        CreateDesktopShortcutMenuItem.Visibility = isAppx ? Visibility.Visible : Visibility.Collapsed;
        CreateDesktopShortcutMenuItem.IsEnabled = isAppx && !string.IsNullOrWhiteSpace(single?.App.AppUserModelId);

        // Both actions for every app, whatever double-click is set to. A
        // Store app's own package folder inside WindowsApps can be opened
        // directly (only WindowsApps itself can't be browsed).
        OpenAppMenuItem.IsEnabled = isAppx ? !string.IsNullOrWhiteSpace(single?.App.AppUserModelId) : hasPath;
        CopyAppAddressMenuItem.IsEnabled = hasPath;
        OpenAppLocationMenuItem.Visibility = Visibility.Visible;
        OpenAppLocationMenuItem.IsEnabled = hasPath;
        DeleteAppMenuItem.IsEnabled = hasSelection;
        // One desktop program at a time: Store apps are removed by Windows
        // itself and have nothing to force.
        ForceRemoveAppMenuItem.Visibility = isAppx ? Visibility.Collapsed : Visibility.Visible;
        ForceRemoveAppMenuItem.IsEnabled = single is not null && !isAppx;
        AppPropertiesMenuItem.IsEnabled = hasPath;
    }

    private void CreateDesktopShortcutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().FirstOrDefault();
        var aumid = selected?.App.AppUserModelId;
        if (string.IsNullOrWhiteSpace(aumid))
            return;

        try
        {
            AppxShortcutCreator.CreateDesktopShortcut(aumid, selected!.App.DisplayName);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon snelkoppeling niet maken:\n{0}", "Could not create shortcut:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static string GetAppPath(AppMatchResult result) =>
        result.App.InstallLocation ?? result.Shortcut?.TargetPath ?? "";

    private void OpenAppMenuItem_Click(object sender, RoutedEventArgs e) => StartSelectedApp();

    private void StartSelectedApp()
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().FirstOrDefault();
        if (selected is null)
            return;

        try
        {
            // A Store app has no .exe to start (its install folder is all
            // the old code had, so "Open" landed in WindowsApps instead);
            // the shell starts it by its AppUserModelID.
            if (selected.App.IsAppx && !string.IsNullOrWhiteSpace(selected.App.AppUserModelId))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{selected.App.AppUserModelId}")
                {
                    UseShellExecute = true
                });
                return;
            }

            var path = selected.Shortcut?.TargetPath ?? selected.App.InstallLocation ?? "";
            if (string.IsNullOrWhiteSpace(path))
                return;

            Process.Start(new ProcessStartInfo(path)
            {
                WorkingDirectory = Path.GetDirectoryName(path) ?? "",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon niet openen:\n{0}", "Could not open:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyAppAddressMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().FirstOrDefault();
        if (selected is null)
            return;

        var path = GetAppPath(selected);
        if (!string.IsNullOrWhiteSpace(path))
            Clipboard.SetText(path);
    }

    private void OpenAppLocationMenuItem_Click(object sender, RoutedEventArgs e) => OpenSelectedAppLocation();

    private void OpenSelectedAppLocation()
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().FirstOrDefault();
        if (selected is null)
            return;

        var path = GetAppPath(selected);
        if (string.IsNullOrWhiteSpace(path))
            return;

        OpenInExplorer(path);
    }

    private async void DeleteAppMenuItem_Click(object sender, RoutedEventArgs e) => await UninstallSelectedAppsAsync();

    private void AppPropertiesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = AppsListView.SelectedItems.Cast<AppMatchResult>().FirstOrDefault();
        if (selected is null)
            return;

        ShowProperties(GetAppPath(selected));
    }

    /// Opens the native Windows "Properties" dialog for a path, or a short
    /// error if the item no longer exists on disk — used by every "Eigenschappen"
    /// menu item (Apps, Recycle Bin, Verwijderd).
    private void ShowProperties(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !(File.Exists(path) || Directory.Exists(path)))
        {
            MessageBox.Show(this, AppLocalization.T("Dit item bestaat niet meer op deze locatie.", "This item no longer exists at this location."),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ShellProperties.Show(new WindowInteropHelper(this).Handle, path);
    }

    /// Opens Explorer selecting the given file/folder if it still exists,
    /// otherwise walks up to the nearest existing ancestor folder and opens
    /// that instead — used for "Open locatie"/"Open oud adres" where the
    /// original item itself may already be gone.
    private void OpenInExplorer(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return;
            }

            var dir = Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                dir = Path.GetDirectoryName(dir);

            if (string.IsNullOrEmpty(dir))
            {
                MessageBox.Show(this, AppLocalization.T("Geen van de mappen in dit adres bestaat nog.", "None of the folders in this address still exist."),
                    "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Kon locatie niet openen:\n{0}", "Could not open location:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void DeletedAppsContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        var hasSelection = selected is not null;
        var hasPath = selected is not null && !string.IsNullOrWhiteSpace(selected.OriginalPath);

        CopyDeletedNameMenuItem.IsEnabled = hasSelection;
        CopyDeletedOldPathMenuItem.IsEnabled = hasPath;
        OpenDeletedOldPathMenuItem.IsEnabled = hasPath;
        DeletedAppsPropertiesMenuItem.IsEnabled = hasPath;

        // Only for a program whose leftover cleanup can still be undone.
        UndoCleanupMenuItem.Visibility = selected is { IsProgram: true } && CleanupLogs.LatestUndoable(selected.Name) is not null
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private bool _trackBusy;

    private void UpdateTrackInstallButton()
    {
        var tracking = InstallMonitor.IsTracking;
        TrackInstallButtonText.Text = tracking
            ? AppLocalization.T("Klaar met installeren", "Done installing")
            : AppLocalization.T("Installatie volgen", "Track an installation");
        TrackInstallButtonIcon.Text = tracking ? "\uE73E" : "\uE7B3";
        TrackInstallButton.ToolTip = tracking
            ? AppLocalization.T("Vergelijk met de momentopname van vóór de installatie",
                "Compare with the snapshot from before the installation")
            : AppLocalization.T("Leg vast wat een installatie toevoegt, zodat verwijderen later alles vindt",
                "Record what an installation adds, so uninstalling finds all of it later");
    }

    /// First click: a snapshot of where installers write. The user then
    /// installs the program. Second click: compare, and keep what was added
    /// for that program — its leftover cleanup then ticks exactly those.
    /// The snapshot is on disk, so a restart in between (some installers
    /// ask for one) doesn't lose it.
    private async void TrackInstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_trackBusy)
            return;
        _trackBusy = true;
        TrackInstallButton.IsEnabled = false;
        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            if (!InstallMonitor.IsTracking)
            {
                await StaTask.Run(() => { InstallMonitor.Start(); return true; });
                Mouse.OverrideCursor = null;
                Inform(AppLocalization.T(
                        "Momentopname gemaakt. Installeer nu het programma en klik daarna op 'Klaar met installeren'.\n\nSluit tijdens het installeren liefst andere installaties en updates af: alles wat in de tussentijd verschijnt, wordt meegeteld.",
                        "Snapshot taken. Install the program now, then click 'Done installing'.\n\nPreferably avoid other installs and updates meanwhile: anything that appears in between is counted."),
                    AppLocalization.T("Installatie volgen", "Track an installation"));
                return;
            }

            var trace = await StaTask.Run(InstallMonitor.Finish);
            Mouse.OverrideCursor = null;
            if (trace.Apps.Count == 0)
            {
                Inform(AppLocalization.T(
                        "Er is geen nieuw programma in de lijst verschenen, dus er is niets vastgelegd.",
                        "No new program appeared in the list, so nothing was recorded."),
                    AppLocalization.T("Installatie volgen", "Track an installation"));
            }
            else
            {
                var lines = string.Join("\n", trace.Items.Take(15).Select(i => "• " + i.ToItem().Display));
                if (trace.Items.Count > 15)
                    lines += "\n…";
                Inform(AppLocalization.TF(
                        "Vastgelegd voor {0}: {1} onderdeel/onderdelen.\n\n{2}\n\nBij het verwijderen worden deze meteen aangevinkt in het opruimvenster.",
                        "Recorded for {0}: {1} item(s).\n\n{2}\n\nWhen it's uninstalled, these are ticked right away in the cleanup window.",
                        string.Join(", ", trace.Apps), trace.Items.Count, lines),
                    AppLocalization.T("Installatie volgen", "Track an installation"));
                Rescan();
            }
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "TrackInstall");
            InstallMonitor.Cancel();
            Mouse.OverrideCursor = null;
            Inform(ex.Message, AppLocalization.T("Installatie volgen", "Track an installation"));
        }
        finally
        {
            Mouse.OverrideCursor = null;
            TrackInstallButton.IsEnabled = true;
            _trackBusy = false;
            UpdateTrackInstallButton();
            UpdateToolbarTextVisibility();
        }
    }

    /// Puts back what the last leftover cleanup of this program removed:
    /// folders from the Recycle Bin, registry keys, services, startup entries
    /// and firewall rules from their .reg backup, tasks from their .xml.
    private async void UndoCleanupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        if (selected is null || CleanupLogs.LatestUndoable(selected.Name) is not { } log)
            return;

        var removed = log.Items.Where(i => i.Outcome == "removed").ToList();
        var lines = string.Join("\n", removed.Take(12).Select(i => "• " + i.ToItem().Display));
        if (removed.Count > 12)
            lines += "\n…";
        if (!Ask(
                AppLocalization.TF(
                    "Dit zet terug wat de opruiming van '{0}' op {1} heeft verwijderd ({2} item(s)):\n\n{3}\n\nEen verwijderde driver of een meegeïnstalleerd programma komt niet terug. Doorgaan?",
                    "This puts back what the cleanup of '{0}' on {1} removed ({2} item(s)):\n\n{3}\n\nA removed driver or a program installed along with it doesn't come back. Continue?",
                    log.AppName, log.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), removed.Count, lines),
                AppLocalization.T("Opruiming ongedaan maken", "Undo cleanup"),
                AppLocalization.T("Terugzetten", "Put back"),
                AppLocalization.T("Annuleren", "Cancel")))
            return;

        List<string> problems;
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            problems = await StaTask.Run(() => CleanupLogs.Undo(log));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "UndoCleanup");
            problems = new List<string> { ex.Message };
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        var restartNote = removed.Any(i => i.Kind == LeftoverKind.Service)
            ? "\n\n" + AppLocalization.T("Teruggezette diensten werken pas weer na een herstart van Windows.", "Restored services only work again after Windows restarts.")
            : "";
        Inform((problems.Count == 0
                ? AppLocalization.T("Alles is teruggezet.", "Everything was put back.")
                : AppLocalization.T("Niet alles kon worden teruggezet:", "Not everything could be put back:") + "\n\n" + string.Join("\n", problems)) + restartNote,
            AppLocalization.T("Opruiming ongedaan maken", "Undo cleanup"));
    }

    private void CopyDeletedNameMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        if (selected is not null)
            Clipboard.SetText(selected.Name);
    }

    private void CopyDeletedOldPathMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        if (selected is not null && !string.IsNullOrWhiteSpace(selected.OriginalPath))
            Clipboard.SetText(selected.OriginalPath);
    }

    private void DeletedAppsPropertiesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        if (selected is not null)
            ShowProperties(selected.OriginalPath);
    }

    private void OpenDeletedOldPathMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var selected = DeletedAppsListView.SelectedItems.Cast<DeletedAppsRow>().FirstOrDefault();
        if (selected is not null && !string.IsNullOrWhiteSpace(selected.OriginalPath))
            OpenInExplorer(selected.OriginalPath);
    }
}
