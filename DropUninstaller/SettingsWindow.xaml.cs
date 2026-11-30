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
        InstantUninstallCheckBox.IsChecked = _settings.InstantUninstall;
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

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Close();
}
