using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DropUninstaller.Services;

namespace DropUninstaller;

/// Settings page for auto delete of the Recycle Bin: delete items after a
/// set time and/or keep the bin under a maximum size by removing the oldest
/// items first. Like SettingsWindow, every change saves immediately.
public partial class AutoDeleteWindow : Window
{
    private readonly AppSettings _settings;
    private bool _loaded;

    public AutoDeleteWindow(AppSettings settings, ResourceDictionary sharedStyles)
    {
        InitializeComponent();
        _settings = settings;

        foreach (var key in new[] { "DarkComboBoxItemStyle", "DarkComboBoxStyle", "DarkButtonStyle" })
        {
            if (sharedStyles.Contains(key))
                Resources[key] = sharedStyles[key];
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };

        foreach (var comboBox in new[] { AgeUnitComboBox, SizeUnitComboBox })
        {
            // Same fix as SettingsWindow: always drop down underneath.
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

        UpdateEnabledStates();
        _loaded = true;
    }

    private void ApplyLanguageTexts()
    {
        var t = AppLocalization.T;

        Title = t("Auto delete", "Auto delete");
        IntroText.Text = t(
            "Verwijdert oude items automatisch en permanent uit de Prullenbak. Zet één of beide regels aan. Wordt uitgevoerd bij het opstarten van Drop Uninstaller en daarna elke 10 minuten zolang de app open staat.",
            "Automatically and permanently removes old items from the Recycle Bin. Turn on one or both rules. Runs when Drop Uninstaller starts and then every 10 minutes while the app is open.");

        AgeEnabledCheckBox.Content = t("Verwijderen na een bepaalde tijd", "Delete after a set time");
        AgeHint.Text = t(
            "Items die langer dan dit in de Prullenbak staan, worden permanent verwijderd.",
            "Items that have been in the Recycle Bin longer than this are permanently deleted.");
        AgeUnitHoursItem.Content = t("Uur", "Hours");
        AgeUnitDaysItem.Content = t("Dagen", "Days");
        AgeUnitWeeksItem.Content = t("Weken", "Weeks");
        AgeUnitMonthsItem.Content = t("Maanden", "Months");

        SizeEnabledCheckBox.Content = t("Maximale grootte van de Prullenbak", "Maximum Recycle Bin size");
        SizeHint.Text = t(
            "Wordt de Prullenbak groter dan dit, dan worden de oudste bestanden permanent verwijderd tot hij er weer onder zit.",
            "If the Recycle Bin grows larger than this, the oldest files are permanently deleted until it is back under the limit.");

        WarningText.Text = t(
            "Let op: wat hier wordt verwijderd, kun je niet meer terugzetten.",
            "Note: anything deleted here can't be restored.");

        RunNowButton.Content = t("Nu uitvoeren…", "Run now…");
        CloseButton.Content = t("Sluiten", "Close");
    }

    private void ApplyTheme()
    {
        var dark = _settings.Theme == "dark";

        ThemeColors.Apply(Resources, dark);

        Background = dark ? System.Windows.Media.Brushes.Black : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 240));
        Foreground = dark ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;

        var controlFg = Foreground;
        AgeEnabledCheckBox.Foreground = controlFg;
        SizeEnabledCheckBox.Foreground = controlFg;
        StatusText.Foreground = controlFg;

        var darkButtonStyle = dark ? (Style)FindResource("DarkButtonStyle") : null;
        foreach (var button in new[] { RunNowButton, CloseButton })
        {
            button.Style = darkButtonStyle;
            button.Background = dark
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24))
                : System.Windows.SystemColors.ControlBrush;
            button.Foreground = controlFg;
        }

        var darkComboStyle = dark ? (Style)FindResource("DarkComboBoxStyle") : null;
        foreach (var comboBox in new[] { AgeUnitComboBox, SizeUnitComboBox })
        {
            comboBox.Foreground = controlFg;
            comboBox.Style = darkComboStyle;
        }

        foreach (var textBox in new[] { AgeValueTextBox, SizeValueTextBox })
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

    private void UpdateEnabledStates()
    {
        var ageOn = AgeEnabledCheckBox.IsChecked == true;
        AgePanel.IsEnabled = ageOn;
        AgePanel.Opacity = ageOn ? 1 : 0.5;

        var sizeOn = SizeEnabledCheckBox.IsChecked == true;
        SizePanel.IsEnabled = sizeOn;
        SizePanel.Opacity = sizeOn ? 1 : 0.5;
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

    private async void RunNowButton_Click(object sender, RoutedEventArgs e)
    {
        var t = AppLocalization.T;

        if (!AutoDeleteService.IsActive(_settings))
        {
            StatusText.Text = t("Zet eerst minstens één regel aan.", "Turn on at least one rule first.");
            return;
        }

        RunNowButton.IsEnabled = false;
        StatusText.Text = t("Bezig met controleren…", "Checking…");

        try
        {
            var plan = await StaTask.Run(() => AutoDeleteService.Plan(_settings));
            if (plan.Count == 0)
            {
                StatusText.Text = t("Niets te verwijderen.", "Nothing to delete.");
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
                StatusText.Text = "";
                return;
            }

            StatusText.Text = t("Bezig met verwijderen…", "Deleting…");
            var done = await StaTask.Run(() => AutoDeleteService.Execute(plan, _settings));
            StatusText.Text = AppLocalization.TF(
                "{0} item(s) verwijderd ({1}).",
                "{0} item(s) deleted ({1}).",
                done.Count, AutoDeleteService.FormatBytes(done.Bytes));
        }
        catch (Exception ex)
        {
            StatusText.Text = "";
            MessageBox.Show(this,
                AppLocalization.TF("Auto delete mislukt:\n{0}", "Auto delete failed:\n{0}", ex.Message),
                "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            RunNowButton.IsEnabled = true;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
