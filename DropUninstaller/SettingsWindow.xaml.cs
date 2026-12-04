using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private bool _loaded;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        PreviewKeyDown += (_, e) =>
        {
            // Every setting already saves itself the moment it's changed
            // (see each *_Changed handler below) — Escape just needs to
            // close the window, same as Enter.
            if (e.Key is Key.Enter or Key.Escape)
                Close();
        };

        foreach (var comboBox in new[]
                 {
                     LanguageComboBox, FileRetentionComboBox, ProgramRetentionComboBox,
                     ThemeComboBox, StartPageComboBox, AutoRefreshComboBox, IconOverflowUnitComboBox
                 })
        {
            // The dropdown occasionally opens upward instead of below the
            // control — force it to always drop down underneath.
            comboBox.Loaded += (_, _) =>
            {
                if (comboBox.Template.FindName("PART_Popup", comboBox) is Popup popup)
                    popup.Placement = PlacementMode.Bottom;
            };
        }

        ApplyLanguageTexts();
        ApplyTheme();

        InstantDeleteCheckBox.IsChecked = _settings.InstantDeleteNonPrograms;
        InstantUninstallCheckBox.IsChecked = _settings.InstantUninstall;
        ContextMenuUninstallCheckBox.IsChecked = _settings.ContextMenuUninstall;
        ShowFileExtensionsCheckBox.IsChecked = _settings.ShowFileExtensions;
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

        DynamicIconCheckBox.IsChecked = _settings.DynamicIcon;
        IconOverflowTextBox.Text = _settings.IconOverflowValue.ToString();
        IconOverflowUnitComboBox.SelectedItem = IconOverflowUnitComboBox.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == (_settings.IconOverflowUnit == "MB" ? "MB" : "GB"));
        UpdateIconEnabledState();

        _loaded = true;
    }

    private static void SelectRetention(ComboBox comboBox, int days)
    {
        comboBox.SelectedItem = comboBox.Items.Cast<ComboBoxItem>()
            .FirstOrDefault(item => (string)item.Tag == days.ToString())
            ?? comboBox.Items.Cast<ComboBoxItem>().First(item => item.Tag.Equals("30"));
    }

    private void ApplyLanguageTexts()
    {
        var t = AppLocalization.T;

        Title = t("Instellingen", "Settings");
        InstantDeleteCheckBox.Content = t("Niet-programma bestanden direct verwijderen (geen bevestiging)",
            "Instantly delete non-program files (no confirmation)");
        InstantDeleteHint.Text = t(
            "Sleep je iets dat geen programma lijkt (geen .exe/.lnk) naar het venster, dan gaat het meteen naar de Prullenbak. Staat dit uit, dan wordt elke keer eerst om bevestiging gevraagd.",
            "Drop something that doesn't look like a program (not .exe/.lnk) onto the window, and it goes straight to the Recycle Bin. Turn this off to be asked for confirmation every time.");

        InstantUninstallCheckBox.Content = t("Programma's direct uninstallen (geen bevestiging)",
            "Instantly uninstall programs (no confirmation)");
        InstantUninstallHint.Text = t(
            "Herkent de app een gedropt bestand als een geïnstalleerd programma, dan start de uninstaller meteen zonder bevestiging. Staat dit uit, dan wordt elke keer eerst om bevestiging gevraagd.",
            "When the app recognizes a dropped file as an installed program, it starts the uninstaller immediately with no confirmation. Turn this off to be asked for confirmation every time.");

        ContextMenuUninstallCheckBox.Content = t("'Verwijder app' tonen bij rechtermuisklik",
            "Show 'Delete app' on right-click");
        ContextMenuUninstallHint.Text = t(
            "Voegt een optie toe aan het rechtermuisklik-menu van .exe-bestanden en snelkoppelingen om ze direct met Drop Uninstaller te uninstallen.",
            "Adds an option to the right-click menu of .exe files and shortcuts to uninstall them directly with Drop Uninstaller.");

        ShowFileExtensionsCheckBox.Content = t("Bestandsextensie tonen bij programmanamen",
            "Show file extension on program names");
        ShowFileExtensionsHint.Text = t(
            "Toont de extensie van het gekoppelde .exe-bestand of snelkoppeling achter de naam in de lijst Applicaties, bijvoorbeeld \"Google Chrome.exe\" in plaats van \"Google Chrome\".",
            "Shows the extension of the linked .exe file or shortcut after the name in the Applications list, e.g. \"Google Chrome.exe\" instead of \"Google Chrome\".");

        LanguageLabel.Text = t("Taal", "Language");
        LanguageAutoItem.Content = t("Automatisch herkennen (standaard Engels, herkent Nederlands)",
            "Automatic detection (defaults to English, recognizes Dutch)");
        LanguageDutchItem.Content = "Nederlands";
        LanguageEnglishItem.Content = "English";

        FileRetentionLabel.Text = t("Bestanden-geschiedenis bewaren (dagen)", "Keep file history for (days)");
        ProgramRetentionLabel.Text = t("Programma's-geschiedenis bewaren (dagen)", "Keep program history for (days)");

        ThemeLabel.Text = t("Thema", "Theme");
        ThemeLightItem.Content = t("Licht", "Light");
        ThemeDarkItem.Content = t("Donker", "Dark");

        StartPageLabel.Text = t("Startpagina", "Start page");
        StartPageAppsItem.Content = t("Programma-selectie", "Program selection");
        StartPageRecycleBinItem.Content = t("Prullenbak", "Recycle Bin");

        FileRetentionForeverItem.Content = t("Oneindig", "Forever");
        ProgramRetentionForeverItem.Content = t("Oneindig", "Forever");
        FileRetentionNeverItem.Content = t("Nooit (niet bewaren)", "Never (don't keep)");
        ProgramRetentionNeverItem.Content = t("Nooit (niet bewaren)", "Never (don't keep)");

        AutoRefreshLabel.Text = t("Automatisch verversen", "Auto-refresh");
        AutoRefreshOffItem.Content = t("Uit", "Off");
        AutoRefresh1Item.Content = t("Elke seconde", "Every second");
        AutoRefresh3Item.Content = t("Elke 3 seconden", "Every 3 seconds");
        AutoRefresh5Item.Content = t("Elke 5 seconden", "Every 5 seconds");
        AutoRefresh10Item.Content = t("Elke 10 seconden", "Every 10 seconds");
        AutoRefresh15Item.Content = t("Elke 15 seconden", "Every 15 seconds");
        AutoRefresh30Item.Content = t("Elke 30 seconden", "Every 30 seconds");
        AutoRefresh60Item.Content = t("Elke 60 seconden", "Every 60 seconds");

        DynamicIconCheckBox.Content = t("Icoon volgt de Prullenbak", "Icon follows the Recycle Bin");
        DynamicIconHint.Text = t(
            "Het app-icoon (taakbalk, titelbalk en de snelkoppelingen van Drop Uninstaller op je bureaublad en in het Startmenu) toont een lege, volle of bijna-overvolle prullenbak (met een !). Dit werkt alleen terwijl de app draait; het icoon van het .exe-bestand zelf blijft hetzelfde.",
            "The app icon (taskbar, title bar and Drop Uninstaller's shortcuts on your desktop and in the Start menu) shows an empty, filled or overflowing Recycle Bin (with a !). This only works while the app is running; the icon of the .exe file itself stays the same.");
        IconOverflowLabel.Text = t("Uitroepteken (!) vanaf", "Show warning (!) from");

        AutoDeleteLabel.Text = t("Prullenbak automatisch opruimen", "Auto-clean the Recycle Bin");
        AutoDeleteButton.Content = t("Auto delete instellen…", "Configure auto delete…");
        AutoDeleteHint.Text = AutoDeleteSummary();

        CloseButton.Content = t("Sluiten", "Close");
    }

    private string AutoDeleteSummary()
    {
        var t = AppLocalization.T;
        var parts = new System.Collections.Generic.List<string>();

        if (_settings.AutoDeleteByAge)
        {
            var unit = _settings.AutoDeleteAgeUnit switch
            {
                "hours" => t("uur", "hours"),
                "weeks" => t("weken", "weeks"),
                "months" => t("maanden", "months"),
                _ => t("dagen", "days")
            };
            parts.Add(t($"ouder dan {_settings.AutoDeleteAgeValue} {unit}", $"older than {_settings.AutoDeleteAgeValue} {unit}"));
        }

        if (_settings.AutoDeleteBySize)
        {
            parts.Add(t($"boven {_settings.AutoDeleteMaxSizeValue} {_settings.AutoDeleteMaxSizeUnit} (oudste eerst)",
                $"over {_settings.AutoDeleteMaxSizeValue} {_settings.AutoDeleteMaxSizeUnit} (oldest first)"));
        }

        return parts.Count == 0
            ? t("Uit.", "Off.")
            : t("Aan: ", "On: ") + string.Join(t(" en ", " and "), parts) + ".";
    }

    private void AutoDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        new AutoDeleteWindow(_settings, Resources) { Owner = this }.ShowDialog();
        AutoDeleteHint.Text = AutoDeleteSummary();
    }

    private void UpdateIconEnabledState()
    {
        var on = DynamicIconCheckBox.IsChecked == true;
        IconOverflowPanel.IsEnabled = on;
        IconOverflowPanel.Opacity = on ? 1 : 0.5;
    }

    private void DynamicIconCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.DynamicIcon = DynamicIconCheckBox.IsChecked == true;
        _settings.Save();
        UpdateIconEnabledState();
    }

    private void IconOverflowTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = !e.Text.All(char.IsDigit);

    private void IconOverflowTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_loaded || !int.TryParse(IconOverflowTextBox.Text, out var value) || value <= 0)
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

    private void LanguageComboBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (!_loaded || LanguageComboBox.SelectedItem is not System.Windows.Controls.ComboBoxItem item)
            return;

        _settings.Language = (string)item.Tag;
        _settings.Save();

        AppLocalization.Apply(_settings.Language);
        ApplyLanguageTexts();
    }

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

    private void ApplyTheme()
    {
        var dark = _settings.Theme == "dark";

        ThemeColors.Apply(Resources, dark);

        Background = dark ? System.Windows.Media.Brushes.Black : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 240));
        Foreground = dark ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;

        var controlFg = Foreground;
        foreach (var checkBox in new ContentControl[] { InstantDeleteCheckBox, InstantUninstallCheckBox, ContextMenuUninstallCheckBox, ShowFileExtensionsCheckBox, DynamicIconCheckBox })
            checkBox.Foreground = controlFg;

        // Button's keyboard-focus/pressed chrome and ScrollBar's track/thumb
        // are both baked-in Fluent visual states (the focus state in
        // particular draws the system accent blue), same as elsewhere in
        // the app — both need a real template swap, not a color override.
        foreach (var button in new[] { CloseButton, AutoDeleteButton })
        {
            button.Style = dark ? (Style)FindResource("DarkButtonStyle") : null;
            button.Background = dark
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24))
                : System.Windows.SystemColors.ControlBrush;
            button.Foreground = controlFg;
        }
        if (dark)
            RootScrollViewer.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = FindResource("DarkScrollBarStyle");
        else
            RootScrollViewer.Resources.Remove(typeof(System.Windows.Controls.Primitives.ScrollBar));

        var darkComboStyle = dark ? (Style)FindResource("DarkComboBoxStyle") : null;
        foreach (var comboBox in new[] { LanguageComboBox, FileRetentionComboBox, ProgramRetentionComboBox, ThemeComboBox, StartPageComboBox, AutoRefreshComboBox, IconOverflowUnitComboBox })
        {
            comboBox.Foreground = controlFg;
            comboBox.Style = darkComboStyle;
        }

        if (dark)
        {
            IconOverflowTextBox.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24));
            IconOverflowTextBox.Foreground = System.Windows.Media.Brushes.White;
            IconOverflowTextBox.CaretBrush = System.Windows.Media.Brushes.White;
            IconOverflowTextBox.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(85, 85, 85));
        }
        else
        {
            IconOverflowTextBox.ClearValue(Control.BackgroundProperty);
            IconOverflowTextBox.ClearValue(Control.ForegroundProperty);
            IconOverflowTextBox.ClearValue(TextBoxBase.CaretBrushProperty);
            IconOverflowTextBox.ClearValue(Control.BorderBrushProperty);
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

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
