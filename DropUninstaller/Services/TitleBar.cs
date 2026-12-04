using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DropUninstaller.Services;

/// Colours the native Windows title bar of a window to match the app theme:
/// the second background level (SurfaceBg) in both dark and light mode, with
/// the theme's text colour. Windows 11 (build 22000+) gets the exact colours;
/// on Windows 10 only the dark/light switch exists, so the bar is dark grey or
/// light but not an exact match.
public static class TitleBar
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// Call after AppTheme.Apply so the brushes already hold the new colours.
    /// Safe to call before the window has a handle; it then waits for one.
    public static void Apply(Window window, bool dark)
    {
        if (new WindowInteropHelper(window).Handle == IntPtr.Zero)
        {
            window.SourceInitialized += (_, _) => Apply(window, dark);
            return;
        }

        try
        {
            var handle = new WindowInteropHelper(window).Handle;

            var useDark = dark ? 1 : 0;
            DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));

            if (Environment.OSVersion.Version.Build < 22000)
                return;

            var caption = ToColorRef(Application.Current.Resources["SurfaceBg"] as SolidColorBrush);
            var text = ToColorRef(Application.Current.Resources["TextBr"] as SolidColorBrush);
            DwmSetWindowAttribute(handle, DwmwaCaptionColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, DwmwaBorderColor, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, DwmwaTextColor, ref text, sizeof(int));
        }
        catch
        {
            // Cosmetic only: if DWM refuses, the title bar just stays system-coloured.
        }
    }

    /// Paints the 1 px outer border Windows 11 draws around a window or popup
    /// (it defaults to the accent colour, i.e. blue). Used for the tray menu,
    /// which isn't a WPF window. No-op before Windows 11.
    public static void SetBorderColor(IntPtr handle, System.Drawing.Color color)
    {
        if (handle == IntPtr.Zero || Environment.OSVersion.Version.Build < 22000)
            return;

        try
        {
            var value = color.R | (color.G << 8) | (color.B << 16);
            DwmSetWindowAttribute(handle, DwmwaBorderColor, ref value, sizeof(int));
        }
        catch
        {
            // Cosmetic only.
        }
    }

    // COLORREF is 0x00BBGGRR; 0xFFFFFFFF (DWMWA_COLOR_DEFAULT) means "use the system colour".
    private static int ToColorRef(SolidColorBrush? brush)
    {
        if (brush is null)
            return unchecked((int)0xFFFFFFFF);

        var c = brush.Color;
        return c.R | (c.G << 8) | (c.B << 16);
    }
}
