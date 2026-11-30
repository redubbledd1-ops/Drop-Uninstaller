using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        InstantDeleteCheckBox.IsChecked = _settings.InstantDeleteNonPrograms;
    }

    private void InstantDeleteCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        _settings.InstantDeleteNonPrograms = InstantDeleteCheckBox.IsChecked == true;
        _settings.Save();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
