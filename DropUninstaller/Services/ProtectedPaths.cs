using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DropUninstaller.Services;

/// Refuses to delete a handful of folders whose loss would break Windows
/// outright (System32, the Windows folder, Program Files, drive roots, the
/// user's own profile root, ...). Dropping one of these onto the app — by
/// accident, via a bad shortcut, or via a stray drag of the wrong window —
/// must never queue a delete, no matter what the user's settings say.
public static class ProtectedPaths
{
    public static bool IsProtected(string path)
    {
        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd('\\');
        }
        catch
        {
            return false;
        }

        if (ProtectedRoots.Value.Contains(full))
            return true;

        // Any drive root (C:\, D:\, ...) is just as fatal to drop as the
        // folders above, and there's no fixed list of drive letters.
        return full.Length == 2 && full[1] == ':';
    }

    private static readonly Lazy<HashSet<string>> ProtectedRoots = new(BuildProtectedRoots);

    private static HashSet<string> BuildProtectedRoots()
    {
        var candidates = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            // The parent of every user profile (normally C:\Users) — losing
            // it is as bad as losing one profile, just for everyone at once.
            Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)),
        };

        return candidates
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => p!.TrimEnd('\\'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
