using System.Drawing;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DropUninstaller.Models;
using DropUninstaller.Services;

namespace DropUninstaller.Converters;

/// Extracts an app's icon on demand and caches the result by resolved file path,
/// since Icon.ExtractAssociatedIcon hits the filesystem/shell every call.
public sealed class AppIconConverter : IValueConverter
{
    private static readonly Dictionary<string, ImageSource?> Cache = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not AppMatchResult result)
            return null;

        var path = AppIconResolver.ResolveIconSourcePath(result);
        if (path is null)
            return null;

        if (Cache.TryGetValue(path, out var cached))
            return cached;

        var image = TryExtractIcon(path);
        Cache[path] = image;
        return image;
    }

    private static ImageSource? TryExtractIcon(string path)
    {
        try
        {
            // A Store/UWP app's logo (from AppxIconResolver) is a plain
            // raster image, not a PE file with an embedded icon resource —
            // Icon.ExtractAssociatedIcon can't read it, it needs loading
            // as a bitmap directly instead.
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(path);
                image.EndInit();
                image.Freeze();
                return image;
            }

            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon is null)
                return null;

            var bitmap = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            // Corrupt icon resource, locked file, access denied, ... — just show no icon.
            return null;
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
