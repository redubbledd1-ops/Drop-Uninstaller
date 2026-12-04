using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DropUninstaller.Services;

public enum BinIconState { Empty, Filled, Overflow }

/// Picks which of the three app icons matches the Recycle Bin right now:
/// nothing in it (Assets/app-empty.ico), something in it (Assets/app.ico,
/// the regular icon), or so much in it — or a watched drive so full —
/// that it deserves a warning (Assets/app-overflow.ico, with a red "!"
/// through the bin). The window — and with it the taskbar button while the
/// app runs — switches icon at runtime; the .exe file's own icon and
/// shortcuts stay the regular one.
public static class BinIcon
{
    public static BinIconState Resolve(AppSettings settings, int itemCount, long totalBytes)
    {
        // Drive fullness is purely about the drive, not the Recycle Bin —
        // it can warn even with an empty bin.
        if (DriveOverflow(settings))
            return BinIconState.Overflow;

        if (itemCount <= 0)
            return BinIconState.Empty;

        if (settings.IconOverflowBySizeEnabled && totalBytes >= OverflowBytes(settings))
            return BinIconState.Overflow;

        return BinIconState.Filled;
    }

    public static long OverflowBytes(AppSettings settings)
    {
        var value = Math.Max(1, settings.IconOverflowValue);
        var unit = settings.IconOverflowUnit == "MB" ? 1024L * 1024 : 1024L * 1024 * 1024;
        return value * unit;
    }

    public static bool DriveOverflow(AppSettings settings)
    {
        foreach (var warning in settings.DriveFullWarnings)
        {
            if (!warning.Enabled)
                continue;

            try
            {
                var drive = new DriveInfo(warning.Drive);
                if (!drive.IsReady || drive.TotalSize <= 0)
                    continue;

                var percentFull = 100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
                if (percentFull >= warning.PercentFull)
                    return true;
            }
            catch
            {
                // Drive unavailable (unplugged, no media) — skip it.
            }
        }

        return false;
    }

    public static ImageSource Load(BinIconState state)
    {
        var file = state switch
        {
            BinIconState.Empty => "app-empty.ico",
            BinIconState.Overflow => "app-overflow.ico",
            _ => "app.ico"
        };

        // Keeps the .ico's decoder (all its sizes), so Windows can pick the
        // right one for the title bar, taskbar and Alt+Tab.
        return BitmapFrame.Create(new Uri($"pack://application:,,,/Assets/{file}", UriKind.Absolute));
    }
}
