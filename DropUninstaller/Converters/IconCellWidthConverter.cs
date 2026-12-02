using System.Globalization;
using System.Windows.Data;

namespace DropUninstaller.Converters;

/// Scales a Recycle Bin icon-view cell's width with the current icon size,
/// so a smaller icon (Ctrl+scroll/View menu) takes up less horizontal
/// space and more items fit per row — a fixed cell width made every size
/// use the same total width regardless of how small the icons got.
public sealed class IconCellWidthConverter : IValueConverter
{
    private const double MinWidth = 72;
    private const double PaddingAroundIcon = 32;

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var iconSize = value is double size ? size : 48.0;
        return Math.Max(MinWidth, iconSize + PaddingAroundIcon);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
