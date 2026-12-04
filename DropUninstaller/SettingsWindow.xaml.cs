using System.Diagnostics;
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
            [NavBackgroundButton] = PageBackground,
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
        ContextMenuUninstallCheckBox.IsChecked = _settings.ContextMenuUninstall;
        ShowFileExtensionsCheckBox.IsChecked = _settings.ShowFileExtensions;
        BackgroundServiceCheckBox.IsChecked = _settings.BackgroundService;
        DynamicIconCheckBox.IsChecked = _settings.DynamicIcon;

        LanguageComboBox.SelectedItem = _settings.Language switch
        {
            "nl" => LanguageDutchItem,
            "en" => LanguageEnglishItem,
            _ => LanguageAutoItem
        };

        SelectRetention(FileRetentionComboBox, _settings.FileHistoryRetentionDays);
        SelectRetention(ProgramRetentionComboBox, _settings.ProgramHistoryRetentionDays);

        ThemeComboBox.SelectedItem = _settings.Theme == "dark" ? ThemeDarkItem : ThemeLightItem;
        StartPageComboBox.SelectedItem = _settings.StartPage == "recyclebin" ? StartPageRecycleBinItem : StartPageAppsItem;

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

        IconOverflowTextBox.Text = _settings.IconOverflowValue.ToString();
        IconOverflowUnitComboBox.SelectedItem = IconOverflowUnitComboBox.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == (_settings.IconOverflowUnit == "MB" ? "MB" : "GB"));

        UpdateEnabledStates();
        _loaded = true;

        NavGeneralButton.IsChecked = true;
    }

    private IEnumerable<ComboBox> AllComboBoxes() => new[]
    {
        LanguageComboBox, ThemeComboBox, StartPageComboBox, AutoRefreshComboBox,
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
        NavBackgroundText.Text = t("Achtergrond", "Background");
        NavAboutText.Text = t("Over", "About");

        // General
        GeneralTitle.Text = t("Algemeen", "General");
        SetText(GeneralSub, t("Taal, uiterlijk en hoe de app opent.", "Language, appearance and how the app opens."));

        LanguageTitle.Text = t("Taal", "Language");
        SetText(LanguageHint, t("Automatisch herkent Nederlands en valt anders terug op Engels.",
            "Automatic detects Dutch and falls back to English."));
        LanguageAutoItem.Content = t("Automatisch", "Automatic");
        LanguageDutchItem.Content = "Nederlands";
        LanguageEnglishItem.Content = "English";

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

        ContextMenuUninstallTitle.Text = t("'Verwijder app' tonen bij rechtermuisklik", "Show 'Delete app' on right-click");
        SetText(ContextMenuUninstallHint, t(
            "Voegt een optie toe aan het rechtermuisklik-menu van .exe-bestanden en snelkoppelingen om ze direct met Drop Uninstaller te uninstallen.",
            "Adds an option to the right-click menu of .exe files and shortcuts to uninstall them directly with Drop Uninstaller."));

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

        // Background
        BackgroundTitle.Text = t("Achtergrond", "Background");
        SetText(BackgroundSub, t("Laat de app doorlopen met het venster dicht.", "Keep the app running with the window closed."));

        BackgroundServiceTitle.Text = t("Achtergrondservice (systeemvak)", "Background service (system tray)");
        SetText(BackgroundServiceHint, t(
            "Houdt Drop Uninstaller draaiend in het systeemvak naast de klok en start mee met Windows, zonder venster. Zo blijven automatisch opruimen en het prullenbak-icoon werken met het venster dicht. Het sluitkruisje verbergt dan alleen het venster; stoppen doe je via het tray-icoon > Afsluiten. Staat standaard uit.",
            "Keeps Drop Uninstaller running in the system tray next to the clock and starts it with Windows, without a window. That way automatic cleanup and the Recycle Bin icon keep working with the window closed. The close button then only hides the window; quit via the tray icon > Exit. Off by default."));

        // About
        AboutTitle.Text = t("Over", "About");
        SetText(AboutSub, t("Versie en updates.", "Version and updates."));

        AboutIntroText.Text = AboutInfo.LoadCachedOrFallback();
        AboutCreditText.Text = t("Gemaakt door Frank Vermeulen", "Created by Frank Vermeulen");

        VersionTitle.Text = "Drop Uninstaller";
        SetText(VersionHint, t($"Versie {UpdateChecker.CurrentVersion}", $"Version {UpdateChecker.CurrentVersion}"));
        CheckUpdatesButton.Content = t("Zoek naar updates", "Check for updates");

        InstallUpdateTitle.Text = t("Nieuwe versie beschikbaar", "New version available");
        SetText(InstallUpdateHint, _foundUpdate is null ? "" : $"v{_foundUpdate.Version}");
        InstallUpdateButton.Content = t("Downloaden en installeren", "Download and install");

        GitHubTitle.Text = "GitHub";
        SetText(GitHubHint, "github.com/redubbledd1-ops/Drop-Uninstaller");
        OpenGitHubButton.Content = t("Openen", "Open");
    }

    // ---- Theme ----

    private static System.Windows.Media.SolidColorBrush Brush(string hex)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private void ApplyTheme()
    {
        var dark = _settings.Theme == "dark";

        ThemeColors.Apply(Resources, dark);

        // Brushes used by the layout styles in the XAML (DynamicResource).
        Resources["NavFg"] = Brush(dark ? "#9A9A9A" : "#555555");
        Resources["NavFgSelected"] = Brush(dark ? "#FFFFFF" : "#000000");
        Resources["NavSelectedBg"] = Brush(dark ? "#1C1C1C" : "#DCDCDC");
        Resources["NavHoverBg"] = Brush(dark ? "#141414" : "#E8E8E8");
        Resources["SidebarBorder"] = Brush(dark ? "#222222" : "#D6D6D6");
        Resources["CardBg"] = Brush(dark ? "#111111" : "#FAFAFA");
        Resources["CardBorder"] = Brush(dark ? "#262626" : "#D9D9D9");
        Resources["Divider"] = Brush(dark ? "#222222" : "#E6E6E6");
        Resources["HintFg"] = Brush(dark ? "#8A8A8A" : "#6D6D6D");
        Resources["SectionFg"] = Brush(dark ? "#7A7A7A" : "#6D6D6D");
        Resources["SwitchOffTrack"] = Brush(dark ? "#333333" : "#BDBDBD");
        Resources["SwitchOffThumb"] = Brush(dark ? "#AAAAAA" : "#FFFFFF");
        Resources["SwitchOnTrack"] = Brush(dark ? "#E8E8E8" : "#1A1A1A");
        Resources["SwitchOnThumb"] = Brush(dark ? "#0A0A0A" : "#FFFFFF");

        Background = dark ? Brush("#0A0A0A") : Brush("#F0F0F0");
        Foreground = dark ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;

        var controlFg = Foreground;

        // Button's keyboard-focus/pressed chrome and ScrollBar's track/thumb
        // are both baked-in Fluent visual states (the focus state in
        // particular draws the system accent blue), same as elsewhere in
        // the app — both need a real template swap, not a color override.
        foreach (var button in new[] { RunNowButton, CheckUpdatesButton, InstallUpdateButton, OpenGitHubButton })
        {
            button.Style = dark ? (Style)FindResource("DarkButtonStyle") : null;
            button.Background = dark
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24))
                : System.Windows.SystemColors.ControlBrush;
            button.Foreground = controlFg;
        }

        if (dark)
            RootScrollViewer.Resources[typeof(ScrollBar)] = FindResource("DarkScrollBarStyle");
        else
            RootScrollViewer.Resources.Remove(typeof(ScrollBar));

        var darkComboStyle = dark ? (Style)FindResource("DarkComboBoxStyle") : null;
        foreach (var comboBox in AllComboBoxes())
        {
            comboBox.Foreground = controlFg;
            comboBox.Style = darkComboStyle;
        }

        foreach (var textBox in new[] { AgeValueTextBox, SizeValueTextBox, IconOverflowTextBox })
        {
            if (dark)
            {
                textBox.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24));
                textBox.Foreground = System.Windows.Media.Brushes.White;
                textBox.CaretBrush = System.Windows.Media.Brushes.White;
                textBox.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(85, 85, 85));
            }
            else
            {
                textBox.ClearValue(Control.BackgroundProperty);
                textBox.ClearValue(Control.ForegroundProperty);
                textBox.ClearValue(TextBoxBase.CaretBrushProperty);
                textBox.ClearValue(Control.BorderBrushProperty);
            }
        }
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
        foreach (var control in new Control[] { IconOverflowTextBox, IconOverflowUnitComboBox })
        {
            control.IsEnabled = iconOn;
            control.Opacity = iconOn ? 1 : 0.5;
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
                t($"{plan.Count} item(s) ({AutoDeleteService.FormatBytes(totalBytes)}) worden permanent verwijderd uit de Prullenbak en kunnen niet worden teruggezet.\n\nDoorgaan?",
                  $"{plan.Count} item(s) ({AutoDeleteService.FormatBytes(totalBytes)}) will be permanently deleted from the Recycle Bin and can't be restored.\n\nContinue?"),
                "Drop Uninstaller", MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (answer != MessageBoxResult.Yes)
            {
                SetAutoDeleteStatus("");
                return;
            }

            SetAutoDeleteStatus(t("Bezig met verwijderen…", "Deleting…"));
            var done = await StaTask.Run(() => AutoDeleteService.Execute(plan));
            SetAutoDeleteStatus(t(
                $"{done.Count} item(s) verwijderd ({AutoDeleteService.FormatBytes(done.Bytes)}).",
                $"{done.Count} item(s) deleted ({AutoDeleteService.FormatBytes(done.Bytes)})."));
        }
        catch (Exception ex)
        {
            SetAutoDeleteStatus("");
            MessageBox.Show(this,
                t($"Auto delete mislukt:\n{ex.Message}", $"Auto delete failed:\n{ex.Message}"),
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

    // ---- Background ----

    private void BackgroundServiceCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        // The main window starts/stops the tray icon and the "start with
        // Windows" entry when this dialog closes (SettingsButton_Click).
        _settings.BackgroundService = BackgroundServiceCheckBox.IsChecked == true;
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
                UpdateStatusText.Text = t(
                    $"Geen nieuwere versie gevonden (je hebt v{UpdateChecker.CurrentVersion}).",
                    $"No newer version found (you have v{UpdateChecker.CurrentVersion}).");
                InstallUpdateRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                UpdateStatusText.Text = t($"Nieuwe versie beschikbaar: v{update.Version}.", $"New version available: v{update.Version}.");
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
