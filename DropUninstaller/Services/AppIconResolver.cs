using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public static class AppIconResolver
{
    /// Picks a file to pull an icon from: DisplayIcon first (stripping a trailing
    /// ",iconIndex"), then the first .exe directly under InstallLocation, then the
    /// matched shortcut's own TargetPath.
    public static string? ResolveIconSourcePath(AppMatchResult result)
    {
        if (result.App.IsAppx && !string.IsNullOrWhiteSpace(result.App.InstallLocation))
        {
            var appxLogo = AppxIconResolver.ResolveLogoPath(result.App.InstallLocation);
            if (appxLogo is not null)
                return appxLogo;
        }

        var fromDisplayIcon = StripIconIndex(result.App.DisplayIcon);
        if (fromDisplayIcon is not null && File.Exists(fromDisplayIcon))
            return fromDisplayIcon;

        if (!string.IsNullOrWhiteSpace(result.App.InstallLocation) && Directory.Exists(result.App.InstallLocation))
        {
            try
            {
                // WindowsApps package folders (Store/MSIX apps) are
                // ACL-restricted — Exists() can say yes while actually
                // enumerating throws, so this needs its own guard.
                var firstExe = Directory.EnumerateFiles(result.App.InstallLocation, "*.exe", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault();
                if (firstExe is not null)
                    return firstExe;
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        if (result.Shortcut is { TargetPath: { Length: > 0 } target } && File.Exists(target))
            return target;

        return null;
    }

    private static string? StripIconIndex(string? displayIcon)
    {
        if (string.IsNullOrWhiteSpace(displayIcon))
            return null;

        var value = displayIcon.Trim().TrimStart('"');
        var closingQuote = value.IndexOf('"');
        if (closingQuote >= 0)
            return value[..closingQuote];

        var lastComma = value.LastIndexOf(',');
        return lastComma > 0 ? value[..lastComma] : value;
    }
}
