using System.Globalization;
using System.IO;
using System.Windows.Data;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller.Converters;

/// Appends the resolved .exe/shortcut's extension after the app's display
/// name when AppDisplayOptions.ShowFileExtensions is on (e.g. "Google
/// Chrome" -> "Google Chrome.exe").
public sealed class AppDisplayNameConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not AppMatchResult result)
            return "";

        var name = result.App.DisplayName;
        if (!AppDisplayOptions.ShowFileExtensions)
            return name;

        var path = result.Shortcut?.TargetPath ?? result.App.InstallLocation ?? "";
        var extension = Path.GetExtension(path);
        if (string.IsNullOrEmpty(extension) || name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            return name;

        return name + extension;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
