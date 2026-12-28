using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DropUninstaller.Services;

namespace DropUninstaller;

/// Settings: a sidebar with one page per category (General, Behavior,
/// Recycle Bin, History, Background, About). Every setting still saves the
/// moment it's changed — there is no Save button. The main window picks up
/// what changed when this dialog closes (MainWindow.SettingsButton_Click).
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Dictionary<RadioButton, FrameworkElement> _pages;
    private bool _loaded;
    private UpdateChecker.UpdateInfo? _foundUpdate;
    private bool _aboutRefreshed;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        _pages = new Dictionary<RadioButton, FrameworkElement>
        {
            [NavGeneralButton] = PageGeneral,
            [NavBehaviorButton] = PageBehavior,
            [NavBinButton] = PageBin,
            [NavHistoryButton] = PageHistory,
            [NavNotificationsButton] = PageNotifications,
            [NavAboutButton] = PageAbout
        };

        PreviewKeyDown += (_, e) =>
        {
            // Every setting already saves itself the moment it's changed
            // (see each *_Changed handler below) — Escape just closes.
            if (e.Key == Key.Escape)
                Close();
        };

        foreach (var comboBox in AllComboBoxes())
        {
            // The dropdown occasionally opens upward instead of below the
            // control — force it to always drop down underneath.
            comboBox.Loaded += (_, _) =>
            {
                var popup = comboBox.Template.FindName("PART_Popup", comboBox) as Popup
                    ?? comboBox.Template.FindName("Popup", comboBox) as Popup;
                if (popup is not null)
                    popup.Placement = PlacementMode.Bottom;
            };
        }

        ApplyLanguageTexts();
        ApplyTheme();

        InstantDeleteCheckBox.IsChecked = _settings.InstantDeleteNonPrograms;
        InstantUninstallCheckBox.IsChecked = _settings.InstantUninstall;
        AutoRemoveShortcutsCheckBox.IsChecked = _settings.AutoRemoveBrokenShortcuts;
        ContextMenuUninstallCheckBox.IsChecked = _settings.ContextMenuUninstall;
        ShowFileExtensionsCheckBox.IsChecked = _settings.ShowFileExtensions;
        BackgroundServiceCheckBox.IsChecked = _settings.BackgroundService;
        AutoUpdateCheckBox.IsChecked = _settings.AutoCheckForUpdates;
        DynamicIconCheckBox.IsChecked = _settings.DynamicIcon;
        NotifyInAppCheckBox.IsChecked = _settings.NotifyInAppOnStartup;
        NotifyWindowsCheckBox.IsChecked = _settings.NotifyWindowsOnStartup;

        // Each language in its own name, so it can be found by someone who
        // can't read the language the app is in right now.
        foreach (var language in AppLocalization.Available)
            LanguageComboBox.Items.Add(new ComboBoxItem { Tag = language.Code, Content = language.NativeName });

        LanguageComboBox.SelectedItem = LanguageComboBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == _settings.Language) ?? LanguageAutoItem;

        SelectRetention(FileRetentionComboBox, _settings.FileHistoryRetentionDays);
        SelectRetention(ProgramRetentionComboBox, _settings.ProgramHistoryRetentionDays);

        ThemeComboBox.SelectedItem = _settings.Theme == "dark" ? ThemeDarkItem : ThemeLightItem;
        StartPageComboBox.SelectedItem = _settings.StartPage == "recyclebin" ? StartPageRecycleBinItem : StartPageAppsItem;
        DoubleClickComboBox.SelectedItem = _settings.AppsDoubleClick == "folder" ? DoubleClickFolderItem : DoubleClickAppItem;

        AutoRefreshComboBox.SelectedItem = _settings.AutoRefreshIntervalSeconds switch
        {
            1 => AutoRefresh1Item,
            3 => AutoRefresh3Item,
            5 => AutoRefresh5Item,
            10 => AutoRefresh10Item,
            15 => AutoRefresh15Item,
            30 => AutoRefresh30Item,
            60 => AutoRefresh60Item,
            _ => AutoRefreshOffItem
        };

        AgeEnabledCheckBox.IsChecked = _settings.AutoDeleteByAge;
        AgeValueTextBox.Text = _settings.AutoDeleteAgeValue.ToString();
        AgeUnitComboBox.SelectedItem = _settings.AutoDeleteAgeUnit switch
        {
            "hours" => AgeUnitHoursItem,
            "weeks" => AgeUnitWeeksItem,
            "months" => AgeUnitMonthsItem,
            _ => AgeUnitDaysItem
        };

        SizeEnabledCheckBox.IsChecked = _settings.AutoDeleteBySize;
        SizeValueTextBox.Text = _settings.AutoDeleteMaxSizeValue.ToString();
        SizeUnitComboBox.SelectedItem = SizeUnitComboBox.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == (_settings.AutoDeleteMaxSizeUnit == "MB" ? "MB" : "GB"));

        IconOverflowEnabledCheckBox.IsChecked = _settings.IconOverflowBySizeEnabled;
        IconOverflowTextBox.Text = _settings.IconOverflowValue.ToString();
        IconOverflowUnitComboBox.SelectedItem = IconOverflowUnitComboBox.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == (_settings.IconOverflowUnit == "MB" ? "MB" : "GB"));

        UpdateEnabledStates();
        _loaded = true;

        NavGeneralButton.IsChecked = true;
    }

    private IEnumerable<ComboBox> AllComboBoxes() => new[]
    {
        LanguageComboBox, ThemeComboBox, StartPageComboBox, AutoRefreshComboBox, DoubleClickComboBox,
        AgeUnitComboBox, SizeUnitComboBox, IconOverflowUnitComboBox,
        FileRetentionComboBox, ProgramRetentionComboBox
    };

    private static void SelectRetention(ComboBox comboBox, int days)
    {
        comboBox.SelectedItem = comboBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == days.ToString())
            ?? comboBox.Items.Cast<ComboBoxItem>().First(item => item.Tag.Equals("30"));
    }

    // ---- Sidebar ----

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_pages is null)
            return;

        foreach (var (button, page) in _pages)
            page.Visibility = ReferenceEquals(button, sender) ? Visibility.Visible : Visibility.Collapsed;

        RootScrollViewer?.ScrollToTop();

        if (ReferenceEquals(sender, NavAboutButton))
            _ = RefreshAboutIntroAsync();
    }

    // The intro on the About page is the README intro from GitHub: show the
    // cached copy straight away, then refresh it once per window.
    private async Task RefreshAboutIntroAsync()
    {
        if (_aboutRefreshed)
            return;
        _aboutRefreshed = true;

        var intro = await AboutInfo.FetchAsync();
        if (intro is not null)
            AboutIntroText.Text = intro;
    }

    // ---- Texts ----

    private static void SetText(TextBlock block, string text)
    {
        block.Text = text;
        block.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyLanguageTexts()
    {
        var t = AppLocalization.T;

        Title = t("Instellingen", "Settings");

        NavGeneralText.Text = t("Algemeen", "General");
        NavBehaviorText.Text = t("Gedrag", "Behavior");
        NavBinText.Text = t("Prullenbak", "Recycle Bin");
        NavHistoryText.Text = t("Geschiedenis", "History");
        NavNotificationsText.Text = t("Meldingen", "Notifications");
        NavAboutText.Text = t("Over", "About");

        // General
        GeneralTitle.Text = t("Algemeen", "General");
        SetText(GeneralSub, t("Taal, uiterlijk en hoe de app opent.", "Language, appearance and how the app opens."));

        LanguageTitle.Text = t("Taal", "Language");
        SetText(LanguageHint, t("Automatisch volgt de taal van Windows, en valt terug op Engels als die er niet bij zit. Andere talen dan Nederlands en Engels zijn automatisch vertaald — verbeteringen zijn welkom via GitHub.",
            "Automatic follows Windows' language, and falls back to English if it isn't available. Languages other than Dutch and English were translated automatically — improvements are welcome on GitHub."));
        LanguageAutoItem.Content = t("Automatisch", "Automatic");

        ThemeTitle.Text = t("Thema", "Theme");
        SetText(ThemeHint, t("Licht of donker venster.", "Light or dark window."));
        ThemeLightItem.Content = t("Licht", "Light");
        ThemeDarkItem.Content = t("Donker", "Dark");

        StartPageTitle.Text = t("Startpagina", "Start page");
        SetText(StartPageHint, t("Welk tabblad opent als je de app start.", "Which tab opens when you start the app."));
        StartPageAppsItem.Content = t("Programma-selectie", "Program selection");
        StartPageRecycleBinItem.Content = t("Prullenbak", "Recycle Bin");

        AutoRefreshTitle.Text = t("Automatisch verversen", "Auto-refresh");
        SetText(AutoRefreshHint, t("Hoe vaak de lijst op het open tabblad ververst wordt.",
            "How often the list on the open tab is refreshed."));
        AutoRefreshOffItem.Content = t("Uit", "Off");
        AutoRefresh1Item.Content = t("Elke seconde", "Every second");
        AutoRefresh3Item.Content = t("Elke 3 seconden", "Every 3 seconds");
        AutoRefresh5Item.Content = t("Elke 5 seconden", "Every 5 seconds");
        AutoRefresh10Item.Content = t("Elke 10 seconden", "Every 10 seconds");
        AutoRefresh15Item.Content = t("Elke 15 seconden", "Every 15 seconds");
        AutoRefresh30Item.Content = t("Elke 30 seconden", "Every 30 seconds");
        AutoRefresh60Item.Content = t("Elke 60 seconden", "Every 60 seconds");

        AutoUpdateTitle.Text = t("Automatisch zoeken naar updates", "Automatically check for updates");
        SetText(AutoUpdateHint, t(
            "Kijkt bij elke start op GitHub naar een nieuwe versie en biedt aan die te installeren.",
            "Checks GitHub for a new version on every start and offers to install it."));

        BackgroundServiceTitle.Text = t("Achtergrondservice (systeemvak)", "Background service (system tray)");
        SetText(BackgroundServiceHint, t(
            "Houdt Drop Uninstaller draaiend in het systeemvak naast de klok en start mee met Windows, zonder venster. Zo blijven automatisch opruimen en het prullenbak-icoon werken met het venster dicht. Het sluitkruisje verbergt dan alleen het venster; stoppen doe je via het tray-icoon > Afsluiten. Staat standaard uit.",
            "Keeps Drop Uninstaller running in the system tray next to the clock and starts it with Windows, without a window. That way automatic cleanup and the Recycle Bin icon keep working with the window closed. The close button then only hides the window; quit via the tray icon > Exit. Off by default."));

        // Behavior
        BehaviorTitle.Text = t("Gedrag", "Behavior");
        SetText(BehaviorSub, t("Wat er gebeurt als je iets op het venster of het icoon sleept.",
            "What happens when you drop something on the window or the icon."));

        InstantDeleteTitle.Text = t("Niet-programma bestanden direct verwijderen", "Instantly delete non-program files");
        SetText(InstantDeleteHint, t(
            "Gedropte bestanden die geen programma lijken (geen .exe/.lnk) gaan meteen naar de Prullenbak, zonder bevestiging.",
            "Dropped files that don't look like a program (not .exe/.lnk) go straight to the Recycle Bin, with no confirmation."));

        InstantUninstallTitle.Text = t("Programma's direct uninstallen", "Instantly uninstall programs");
        SetText(InstantUninstallHint, t(
            "Een herkend programma start meteen zijn uninstaller, zonder bevestiging.",
            "A recognized program starts its uninstaller immediately, with no confirmation."));

        AutoRemoveShortcutsTitle.Text = t("Kapotte snelkoppelingen automatisch verwijderen", "Automatically delete broken shortcuts");
        SetText(AutoRemoveShortcutsHint, t(
            "Snelkoppelingen van een verwijderd programma die nergens meer naartoe wijzen, gaan na het uninstallen meteen naar de Prullenbak, zonder melding.",
            "Shortcuts of an uninstalled program that no longer point anywhere go straight to the Recycle Bin after the uninstall, with no notification."));

        ContextMenuUninstallTitle.Text = t("'Verwijder app' tonen bij rechtermuisklik", "Show 'Delete app' on right-click");
        SetText(ContextMenuUninstallHint, t(
            "Voegt een optie toe aan het rechtermuisklik-menu van .exe-bestanden en snelkoppelingen om ze direct met Drop Uninstaller te uninstallen.",
            "Adds an option to the right-click menu of .exe files and shortcuts to uninstall them directly with Drop Uninstaller."));

        DoubleClickTitle.Text = t("Dubbelklikken in Applicaties", "Double-click in Applications");
        SetText(DoubleClickHint, t(
            "Wat er gebeurt als je dubbelklikt op een programma. Via rechtermuisklik kun je altijd allebei.",
            "What happens when you double-click a program. Both are always available on right-click."));
        DoubleClickAppItem.Content = t("Programma starten", "Start the program");
        DoubleClickFolderItem.Content = t("Map openen", "Open the folder");

        ShowFileExtensionsTitle.Text = t("Bestandsextensie tonen bij programmanamen", "Show file extension on program names");
        SetText(ShowFileExtensionsHint, t(
            "Toont bijvoorbeeld \"Google Chrome.exe\" in plaats van \"Google Chrome\" in de lijst Applicaties.",
            "Shows e.g. \"Google Chrome.exe\" instead of \"Google Chrome\" in the Applications list."));

        // Recycle Bin
        BinTitle.Text = t("Prullenbak", "Recycle Bin");
        SetText(BinSub, t("Opruimen en het icoon van de app.", "Cleanup and the app icon."));

        BinAutoLabel.Text = t("Automatisch opruimen", "Automatic cleanup");

        AutoDeleteAgeTitle.Text = t("Verwijderen na een bepaalde tijd", "Delete after a set time");
        SetText(AutoDeleteAgeHint, t(
            "Items die langer in de Prullenbak staan, worden definitief verwijderd.",
            "Items that have been in the Recycle Bin longer are permanently deleted."));
        AgeUnitHoursItem.Content = t("Uur", "Hours");
        AgeUnitDaysItem.Content = t("Dagen", "Days");
        AgeUnitWeeksItem.Content = t("Weken", "Weeks");
        AgeUnitMonthsItem.Content = t("Maanden", "Months");

        AutoDeleteSizeTitle.Text = t("Maximale grootte van de Prullenbak", "Maximum Recycle Bin size");
        SetText(AutoDeleteSizeHint, t(
            "Wordt hij groter, dan gaan de oudste bestanden eruit tot hij er weer onder zit.",
            "If it grows larger, the oldest files are removed until it is back under the limit."));

        AutoDeleteRunTitle.Text = t("Nu uitvoeren", "Run now");
        SetText(AutoDeleteRunHint, t(
            "Past de regels hierboven meteen toe. Wat wordt verwijderd, kun je niet meer terugzetten. Draait ook bij het opstarten en daarna elke 10 minuten zolang de app draait.",
            "Applies the rules above right away. Anything deleted can't be restored. Also runs at start-up and then every 10 minutes while the app is running."));
        RunNowButton.Content = t("Nu uitvoeren…", "Run now…");

        BinIconLabel.Text = t("Icoon", "Icon");

        DynamicIconTitle.Text = t("Icoon volgt de Prullenbak", "Icon follows the Recycle Bin");
        SetText(DynamicIconHint, t(
            "Taakbalk, titelbalk en de snelkoppelingen van Drop Uninstaller tonen een lege, volle of bijna-overvolle prullenbak (met een !). Werkt alleen terwijl de app draait.",
            "The taskbar, title bar and Drop Uninstaller's shortcuts show an empty, filled or overflowing Recycle Bin (with a !). Only works while the app is running."));

        IconOverflowTitle.Text = t("Uitroepteken (!) vanaf", "Show warning (!) from");
        SetText(IconOverflowHint, t("Zodra de Prullenbak zo groot is, krijgt het icoon een !.",
            "Once the Recycle Bin is this big, the icon gets a !."));

        DriveWarningsTitle.Text = t("Schijfruimte", "Drive space");
        SetText(DriveWarningsHint, t(
            "Los van de Prullenbak: zodra een schijf zo vol zit, krijgt het icoon een !.",
            "Separate from the Recycle Bin: once a drive is this full, the icon gets a !."));

        BuildDriveWarningRows();

        // History
        HistoryTitle.Text = t("Geschiedenis", "History");
        SetText(HistorySub, t("Hoe lang de lijst Verwijderd items bewaart.", "How long the Deleted list keeps items."));

        FileRetentionTitle.Text = t("Bestanden-geschiedenis bewaren", "Keep file history");
        SetText(FileRetentionHint, t("Aantal dagen dat verwijderde bestanden in de lijst blijven staan.",
            "Number of days deleted files stay in the list."));
        ProgramRetentionTitle.Text = t("Programma's-geschiedenis bewaren", "Keep program history");
        SetText(ProgramRetentionHint, t("Aantal dagen dat verwijderde programma's in de lijst blijven staan.",
            "Number of days uninstalled programs stay in the list."));
        FileRetentionForeverItem.Content = t("Oneindig", "Forever");
        ProgramRetentionForeverItem.Content = t("Oneindig", "Forever");
        FileRetentionNeverItem.Content = t("Nooit (niet bewaren)", "Never (don't keep)");
        ProgramRetentionNeverItem.Content = t("Nooit (niet bewaren)", "Never (don't keep)");

        ExportTitle.Text = t("Instellingen en geschiedenis exporteren", "Export settings and history");
        SetText(ExportHint, t("Bewaar alles in één bestand, bijvoorbeeld voor een nieuwe pc.",
            "Save everything in one file, for example for a new PC."));
        ExportButton.Content = t("Exporteren…", "Export…");
        ImportTitle.Text = t("Importeren", "Import");
        SetText(ImportHint, t("Zet een export terug. Je huidige instellingen worden vervangen; geschiedenis wordt aangevuld. Er wordt eerst automatisch een kopie van de huidige staat gemaakt.",
            "Restore an export. Your current settings are replaced; history is added to. A copy of the current state is saved automatically first."));
        ImportButton.Content = t("Importeren…", "Import…");

        // Notifications
        NotificationsTitle.Text = t("Meldingen", "Notifications");
        SetText(NotificationsSub, t(
            "Waarschuwt bij het opstarten als er iets aan de hand is, bijvoorbeeld een schijf die bijna vol zit.",
            "Warns at start-up if something's wrong, for example a drive that's almost full."));

        NotifyInAppTitle.Text = t("Melding in de app", "In-app notification");
        SetText(NotifyInAppHint, t(
            "Toont bij het opstarten een duidelijke melding in de app zelf, in de gekozen taal.",
            "Shows a clear message in the app itself at start-up, in the chosen language."));

        NotifyWindowsTitle.Text = t("Windows-melding", "Windows notification");
        SetText(NotifyWindowsHint, t(
            "Toont een melding buiten de app, als Windows-systeemmelding.",
            "Shows a notification outside the app, as a Windows system notification."));

        // About
        AboutTitle.Text = t("Over", "About");
        SetText(AboutSub, t("Versie en updates.", "Version and updates."));

        AboutIntroText.Text = AboutInfo.LoadCachedOrFallback();
        AboutFeaturesText.Text = t(
            "Daarnaast: een Prullenbak-tab met zoeken, sorteren en een icoon- of lijstweergave; bestanden of mappen " +
            "terugzetten of definitief verwijderen; automatisch oude of te grote inhoud opruimen; een rechtermuisknop-" +
            "optie \"Uninstall with Drop Uninstaller\" op .exe's en snelkoppelingen; een taakbalk-icoon dat leeg, vol of " +
            "(bijna) te vol laat zien — ook op basis van hoe vol een schijf zit; en een achtergrondservice die dit alles " +
            "laat doorlopen zonder open venster.",
            "Beyond that: a Recycle Bin tab with search, sorting and an icon or list view; restoring or permanently " +
            "deleting files and folders; automatically cleaning up old or oversized contents; a right-click " +
            "\"Uninstall with Drop Uninstaller\" option on .exe's and shortcuts; a taskbar icon that shows empty, full " +
            "or (nearly) overflowing — including when a drive itself is getting full; and a background service that " +
            "keeps all of this running without an open window.");
        AboutCreditText.Text = t("Gemaakt door Frank Vermeulen", "Created by Frank Vermeulen");

        VersionTitle.Text = t("Versie", "Version");
        SetText(VersionHint, $"v{UpdateChecker.CurrentVersion}");
        CheckUpdatesButton.Content = t("Zoek naar updates", "Check for updates");

        InstallUpdateTitle.Text = t("Nieuwe versie beschikbaar", "New version available");
        SetText(InstallUpdateHint, _foundUpdate is null ? "" : $"v{_foundUpdate.Version}");
        InstallUpdateButton.Content = t("Downloaden en installeren", "Download and install");

        GitHubTitle.Text = "GitHub";
        SetText(GitHubHint, "github.com/redubbledd1-ops/Drop-Uninstaller");
        OpenGitHubButton.Content = t("Openen", "Open");
    }

    // ---- Theme ----

    private void ApplyTheme()
    {
        // Every colour and control style comes from the shared theme
        // (Styles/Theme.xaml + AppTheme); switching it here restyles the
        // main window behind this dialog live as well.
        var dark = _settings.Theme == "dark";
        AppTheme.Apply(dark);
        ThemeColors.Apply(Resources, dark);
        TitleBar.Apply(this, dark);
        if (Owner is Window owner)
            TitleBar.Apply(owner, dark);
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || ThemeComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.Theme = (string)item.Tag;
        _settings.Save();
        ApplyTheme();
    }

    // ---- General ----

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || LanguageComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.Language = (string)item.Tag;
        _settings.Save();

        AppLocalization.Apply(_settings.Language);
        ApplyLanguageTexts();
    }

    private void StartPageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || StartPageComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.StartPage = (string)item.Tag;
        _settings.Save();
    }

    private void DoubleClickComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || DoubleClickComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.AppsDoubleClick = (string)item.Tag;
        _settings.Save();
    }

    private void AutoRefreshComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || AutoRefreshComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.AutoRefreshIntervalSeconds = int.Parse((string)item.Tag);
        _settings.Save();
    }

    // ---- Behavior ----

    private void InstantDeleteCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.InstantDeleteNonPrograms = InstantDeleteCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void InstantUninstallCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.InstantUninstall = InstantUninstallCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void AutoRemoveShortcutsCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.AutoRemoveBrokenShortcuts = AutoRemoveShortcutsCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void ContextMenuUninstallCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.ContextMenuUninstall = ContextMenuUninstallCheckBox.IsChecked == true;
        _settings.Save();
        ContextMenuIntegration.SetEnabled(_settings.ContextMenuUninstall);
    }

    private void ShowFileExtensionsCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.ShowFileExtensions = ShowFileExtensionsCheckBox.IsChecked == true;
        _settings.Save();
    }

    // ---- Recycle Bin: auto delete ----

    private void UpdateEnabledStates()
    {
        var ageOn = AgeEnabledCheckBox.IsChecked == true;
        AgePanel.IsEnabled = ageOn;
        AgePanel.Opacity = ageOn ? 1 : 0.5;

        var sizeOn = SizeEnabledCheckBox.IsChecked == true;
        SizePanel.IsEnabled = sizeOn;
        SizePanel.Opacity = sizeOn ? 1 : 0.5;

        var iconOn = DynamicIconCheckBox.IsChecked == true;
        foreach (var control in new FrameworkElement[] { IconOverflowEnabledCheckBox, DriveWarningsPanel })
        {
            control.IsEnabled = iconOn;
            control.Opacity = iconOn ? 1 : 0.5;
        }

        var overflowOn = iconOn && IconOverflowEnabledCheckBox.IsChecked == true;
        foreach (var control in new Control[] { IconOverflowTextBox, IconOverflowUnitComboBox })
        {
            control.IsEnabled = overflowOn;
            control.Opacity = overflowOn ? 1 : 0.5;
        }

        foreach (var row in _driveRows)
        {
            var driveOn = iconOn && row.Enabled.IsChecked == true;
            row.Percent.IsEnabled = driveOn;
            row.Percent.Opacity = driveOn ? 1 : 0.5;
        }
    }

    private void NumberTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private static bool TryParseValue(string text, out int value) =>
        int.TryParse(text, out value) && value > 0;

    private void AgeEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
            return;

        _settings.AutoDeleteByAge = AgeEnabledCheckBox.IsChecked == true;
        _settings.Save();
        UpdateEnabledStates();
    }

    private void AgeValueTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded || !TryParseValue(AgeValueTextBox.Text, out var value))
            return;

        _settings.AutoDeleteAgeValue = value;
        _settings.Save();
    }

    // An empty or zero value isn't saved while typing; on leaving the box,
    // snap back to the last valid value so what's shown is what's active.
    private void AgeValueTextBox_LostFocus(object sender, RoutedEventArgs e) =>
        AgeValueTextBox.Text = _settings.AutoDeleteAgeValue.ToString();

    private void AgeUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || AgeUnitComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.AutoDeleteAgeUnit = (string)item.Tag;
        _settings.Save();
    }

    private void SizeEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
            return;

        _settings.AutoDeleteBySize = SizeEnabledCheckBox.IsChecked == true;
        _settings.Save();
        UpdateEnabledStates();
    }

    private void SizeValueTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded || !TryParseValue(SizeValueTextBox.Text, out var value))
            return;

        _settings.AutoDeleteMaxSizeValue = value;
        _settings.Save();
    }

    private void SizeValueTextBox_LostFocus(object sender, RoutedEventArgs e) =>
        SizeValueTextBox.Text = _settings.AutoDeleteMaxSizeValue.ToString();

    private void SizeUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || SizeUnitComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.AutoDeleteMaxSizeUnit = (string)item.Tag;
        _settings.Save();
    }

    private void SetAutoDeleteStatus(string text)
    {
        AutoDeleteStatusText.Text = text;
        AutoDeleteStatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void RunNowButton_Click(object sender, RoutedEventArgs e)
    {
        var t = AppLocalization.T;

        if (!AutoDeleteService.IsActive(_settings))
        {
            SetAutoDeleteStatus(t("Zet eerst minstens één regel aan.", "Turn on at least one rule first."));
            return;
        }

        RunNowButton.IsEnabled = false;
        SetAutoDeleteStatus(t("Bezig met controleren…", "Checking…"));

        try
        {
            var plan = await StaTask.Run(() => AutoDeleteService.Plan(_settings));
            if (plan.Count == 0)
            {
                SetAutoDeleteStatus(t("Niets te verwijderen.", "Nothing to delete."));
                return;
            }

            var totalBytes = plan.Sum(c => c.SizeBytes);
            var answer = MessageBox.Show(this,
                AppLocalization.TF("{0} item(s) ({1}) worden permanent verwijderd uit de Prullenbak en kunnen niet worden teruggezet.\n\nDoorgaan?",
                  "{0} item(s) ({1}) will be permanently deleted from the Recycle Bin and can't be restored.\n\nContinue?",
                  plan.Count, AutoDeleteService.FormatBytes(totalBytes)),
                "Drop Uninstaller", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                SetAutoDeleteStatus("");
                return;
            }

            SetAutoDeleteStatus(t("Bezig met verwijderen…", "Deleting…"));
            var done = await StaTask.Run(() => AutoDeleteService.Execute(plan, _settings));
            SetAutoDeleteStatus(AppLocalization.TF(
                "{0} item(s) verwijderd ({1}).",
                "{0} item(s) deleted ({1}).",
                done.Count, AutoDeleteService.FormatBytes(done.Bytes)));
        }
        catch (Exception ex)
        {
            SetAutoDeleteStatus("");
            MessageBox.Show(this,
                AppLocalization.TF("Auto delete mislukt:\n{0}", "Auto delete failed:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RunNowButton.IsEnabled = true;
        }
    }

    // ---- Recycle Bin: icon ----

    private void DynamicIconCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.DynamicIcon = DynamicIconCheckBox.IsChecked == true;
        _settings.Save();
        UpdateEnabledStates();
    }

    private void IconOverflowTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void IconOverflowTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded || !TryParseValue(IconOverflowTextBox.Text, out var value))
            return;

        _settings.IconOverflowValue = value;
        _settings.Save();
    }

    private void IconOverflowTextBox_LostFocus(object sender, RoutedEventArgs e) =>
        IconOverflowTextBox.Text = _settings.IconOverflowValue.ToString();

    private void IconOverflowUnitComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || IconOverflowUnitComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.IconOverflowUnit = (string)item.Tag;
        _settings.Save();
    }

    private void IconOverflowEnabledCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_loaded)
            return;

        _settings.IconOverflowBySizeEnabled = IconOverflowEnabledCheckBox.IsChecked == true;
        _settings.Save();
        UpdateEnabledStates();
    }

    // Generated per fixed drive the machine has (plus any drive already
    // saved in settings but not currently present, e.g. unplugged) — unlike
    // the rest of this window, these rows have no fixed x:Name in XAML.
    private sealed class DriveWarningRow
    {
        public required CheckBox Enabled { get; init; }
        public required TextBox Percent { get; init; }
    }

    private readonly List<DriveWarningRow> _driveRows = new();

    private void BuildDriveWarningRows()
    {
        DriveWarningsPanel.Children.Clear();
        _driveRows.Clear();

        var drives = DriveInfo.GetDrives()
            .Where(d => d.DriveType == DriveType.Fixed)
            .Select(d => d.Name.Substring(0, 1).ToUpperInvariant())
            .ToList();

        foreach (var saved in _settings.DriveFullWarnings)
            if (!drives.Contains(saved.Drive, StringComparer.OrdinalIgnoreCase))
                drives.Add(saved.Drive.ToUpperInvariant());

        foreach (var drive in drives.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(d => d))
        {
            var setting = _settings.DriveFullWarnings.FirstOrDefault(
                w => string.Equals(w.Drive, drive, StringComparison.OrdinalIgnoreCase));
            if (setting is null)
            {
                setting = new DriveFullWarning { Drive = drive, Enabled = false, PercentFull = 90 };
                _settings.DriveFullWarnings.Add(setting);
            }

            var title = new TextBlock { Style = (Style)FindResource("RowTitleStyle"), Text = $"{drive}:" };

            var percentBox = new TextBox
            {
                Width = 58,
                MaxLength = 3,
                Padding = new Thickness(4, 3, 4, 3),
                VerticalContentAlignment = VerticalAlignment.Center,
                Text = setting.PercentFull.ToString()
            };
            percentBox.PreviewTextInput += NumberTextBox_PreviewTextInput;

            var checkBox = new CheckBox
            {
                Style = (Style)FindResource("SwitchStyle"),
                IsChecked = setting.Enabled,
                Margin = new Thickness(12, 0, 0, 0)
            };

            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            controls.Children.Add(percentBox);
            controls.Children.Add(new TextBlock { Text = "%", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) });
            controls.Children.Add(checkBox);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(title, 0);
            Grid.SetColumn(controls, 1);
            title.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(title);
            grid.Children.Add(controls);

            DriveWarningsPanel.Children.Add(new Border { Style = (Style)FindResource("RowStyle"), Child = grid });

            checkBox.Checked += (_, _) => DriveWarningEnabledChanged(setting, checkBox);
            checkBox.Unchecked += (_, _) => DriveWarningEnabledChanged(setting, checkBox);
            percentBox.TextChanged += (_, _) => DriveWarningPercentChanged(setting, percentBox);
            percentBox.LostFocus += (_, _) => percentBox.Text = setting.PercentFull.ToString();

            _driveRows.Add(new DriveWarningRow { Enabled = checkBox, Percent = percentBox });
        }
    }

    private void DriveWarningEnabledChanged(DriveFullWarning setting, CheckBox checkBox)
    {
        if (!_loaded)
            return;

        setting.Enabled = checkBox.IsChecked == true;
        _settings.Save();
        UpdateEnabledStates();
    }

    private void DriveWarningPercentChanged(DriveFullWarning setting, TextBox percentBox)
    {
        if (!_loaded || !int.TryParse(percentBox.Text, out var value) || value < 1 || value > 100)
            return;

        setting.PercentFull = value;
        _settings.Save();
    }

    // ---- History ----

    private void FileRetentionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || FileRetentionComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.FileHistoryRetentionDays = int.Parse((string)item.Tag);
        _settings.Save();
    }

    private void ProgramRetentionComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loaded || ProgramRetentionComboBox.SelectedItem is not ComboBoxItem item)
            return;

        _settings.ProgramHistoryRetentionDays = int.Parse((string)item.Tag);
        _settings.Save();
    }

    // ---- General: auto-update, background service ----

    private void AutoUpdateCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.AutoCheckForUpdates = AutoUpdateCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void BackgroundServiceCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        // The main window starts/stops the tray icon and the "start with
        // Windows" entry when this dialog closes (SettingsButton_Click).
        _settings.BackgroundService = BackgroundServiceCheckBox.IsChecked == true;
        _settings.Save();
    }

    // ---- Notifications ----

    private void NotifyInAppCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.NotifyInAppOnStartup = NotifyInAppCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void NotifyWindowsCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.NotifyWindowsOnStartup = NotifyWindowsCheckBox.IsChecked == true;
        _settings.Save();
    }

    // ---- About ----

    private async void CheckUpdatesButton_Click(object sender, RoutedEventArgs e)
    {
        var t = AppLocalization.T;

        CheckUpdatesButton.IsEnabled = false;
        UpdateStatusText.Text = t("Bezig met controleren…", "Checking…");
        UpdateStatusText.Visibility = Visibility.Visible;

        try
        {
            var update = await UpdateChecker.CheckForUpdateAsync();
            _foundUpdate = update;

            if (update is null)
            {
                UpdateStatusText.Text = AppLocalization.TF(
                    "Geen nieuwere versie gevonden (je hebt v{0}).",
                    "No newer version found (you have v{0}).",
                    UpdateChecker.CurrentVersion);
                InstallUpdateRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                UpdateStatusText.Text = AppLocalization.TF("Nieuwe versie beschikbaar: v{0}.", "New version available: v{0}.", update.Version);
                SetText(InstallUpdateHint, $"v{update.Version}");
                InstallUpdateRow.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void InstallUpdateButton_Click(object sender, RoutedEventArgs e)
    {
        if (_foundUpdate is null)
            return;

        if (Owner is MainWindow main)
        {
            await main.InstallUpdateAsync(_foundUpdate);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(_foundUpdate.ReleaseUrl) { UseShellExecute = true });
        }
        catch
        {
            // Best effort.
        }
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        var t = AppLocalization.T;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = t("Instellingen exporteren", "Export settings"),
            FileName = SettingsTransfer.DefaultFileName(),
            DefaultExt = SettingsTransfer.FileExtension,
            Filter = t("Drop Uninstaller-back-up", "Drop Uninstaller backup") + $" (*{SettingsTransfer.FileExtension})|*{SettingsTransfer.FileExtension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            SettingsTransfer.Export(_settings, dialog.FileName);
            InfoDialog.Show(this, AppLocalization.TF("Geëxporteerd naar:\n{0}", "Exported to:\n{0}", dialog.FileName),
                t("Exporteren", "Export"), "OK", _settings.Theme == "dark");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Exporteren mislukt:\n{0}", "Export failed:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ImportButton_Click(object sender, RoutedEventArgs e)
    {
        var t = AppLocalization.T;
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = t("Instellingen importeren", "Import settings"),
            Filter = t("Drop Uninstaller-back-up", "Drop Uninstaller backup") + $" (*{SettingsTransfer.FileExtension})|*{SettingsTransfer.FileExtension}",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };
        if (dialog.ShowDialog(this) != true)
            return;

        var dark = _settings.Theme == "dark";
        if (!ConfirmDialog.Show(this,
                t("Je huidige instellingen worden vervangen door die uit de back-up. De geschiedenis wordt aangevuld, er gaat niets uit verloren.\n\nEr wordt eerst automatisch een kopie van je huidige instellingen gemaakt.",
                  "Your current settings will be replaced by the ones in the backup. The history is added to; nothing in it is lost.\n\nA copy of your current settings is saved automatically first."),
                t("Importeren", "Import"), t("Importeren", "Import"), t("Annuleren", "Cancel"), dark))
            return;

        SettingsTransfer.ImportResult result;
        try
        {
            result = SettingsTransfer.Import(_settings, dialog.FileName);
        }
        catch (SettingsTransfer.RejectedException ex)
        {
            MessageBox.Show(this, ex.Message + "\n\n" + t("Er is niets veranderd.", "Nothing was changed."),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, AppLocalization.TF("Importeren mislukt:\n{0}", "Import failed:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        // Settings with a side effect outside this app's own file — the
        // main window re-applies the rest (theme, language, background
        // service, icon) when this dialog closes.
        try
        {
            ContextMenuIntegration.SetEnabled(_settings.ContextMenuUninstall);
        }
        catch
        {
            // Best effort, same as the switch itself.
        }

        InfoDialog.Show(this,
            AppLocalization.TF("Geïmporteerd. {0} van {1} geschiedenis-items toegevoegd (de rest stond er al).\n\nKolomindeling wordt bij de volgende start toegepast.",
              "Imported. {0} of {1} history items added (the rest were already there).\n\nColumn layout is applied at the next start.",
              result.HistoryAdded, result.HistoryTotal),
            t("Importeren", "Import"), "OK", _settings.Theme == "dark");

        // The controls on this page still show the old values; closing lets
        // the main window apply everything, and reopening shows the new ones.
        Close();
    }

    private void OpenGitHubButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/redubbledd1-ops/Drop-Uninstaller") { UseShellExecute = true });
        }
        catch
        {
            // Best effort — opening the browser failed.
        }
    }
}
