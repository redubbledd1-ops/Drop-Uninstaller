using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

internal static class PathHelpers
{
    public static string? GetReferenceFolder(InstalledApp app)
    {
        if (!string.IsNullOrWhiteSpace(app.InstallLocation))
            return NormalizeFolder(app.InstallLocation);

        var fromIcon = GetFolder(StripArgs(app.DisplayIcon));
        if (fromIcon is not null)
            return fromIcon;

        return GetFolder(StripArgs(app.UninstallString));
    }

    public static string? GetFolder(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;
        try
        {
            return NormalizeFolder(Path.GetDirectoryName(path));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static string? NormalizeFolder(string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : path.TrimEnd('\\', '/').ToLowerInvariant();

    /// UninstallString/DisplayIcon sometimes carry "C:\path\uninstall.exe" /args or extra ",0" icon index.
    public static string? StripArgs(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var trimmed = value.Trim().TrimStart('"');
        var endQuote = trimmed.IndexOf('"');
        return endQuote >= 0 ? trimmed[..endQuote] : trimmed.Split(',')[0];
    }

    public static bool IsSameOrAncestorFolder(string reference, string? target) =>
        target is not null && (target == reference || target.StartsWith(reference + "\\") || reference.StartsWith(target + "\\"));

    /// Length of the shared trailing-free prefix between two folders when one contains
    /// the other, 0 when neither does — used to rank which registry entry a dropped
    /// file's folder "belongs to" most specifically.
    public static int FolderOverlapScore(string reference, string target)
    {
        if (target == reference)
            return int.MaxValue;
        if (target.StartsWith(reference + "\\"))
            return reference.Length;
        if (reference.StartsWith(target + "\\"))
            return target.Length;
        return 0;
    }
}
