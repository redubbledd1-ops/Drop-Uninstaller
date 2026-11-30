using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed class AppShortcutMatcher
{
    public IReadOnlyList<AppMatchResult> Match(IEnumerable<InstalledApp> apps, IEnumerable<ShortcutInfo> shortcuts)
    {
        var shortcutList = shortcuts.ToList();
        var results = new List<AppMatchResult>();

        foreach (var app in apps)
        {
            if (app.IsSystemComponent)
                continue;

            var candidate = FindBestCandidate(app, shortcutList);
            if (candidate is null)
            {
                results.Add(new AppMatchResult
                {
                    App = app,
                    Shortcut = null,
                    Status = MatchStatus.NoShortcut,
                    Reason = "Geen .lnk gevonden met passende naam in Start Menu."
                });
                continue;
            }

            var referenceFolder = PathHelpers.GetReferenceFolder(app);
            var targetFolder = PathHelpers.GetFolder(candidate.TargetPath);

            if (referenceFolder is null || PathHelpers.IsSameOrAncestorFolder(referenceFolder, targetFolder))
            {
                results.Add(new AppMatchResult { App = app, Shortcut = candidate, Status = MatchStatus.Matched });
            }
            else
            {
                results.Add(new AppMatchResult
                {
                    App = app,
                    Shortcut = candidate,
                    Status = MatchStatus.Mismatch,
                    Reason = $"Shortcut wijst naar '{targetFolder}', registry naar '{referenceFolder}'."
                });
            }
        }

        return results;
    }

    private static ShortcutInfo? FindBestCandidate(InstalledApp app, List<ShortcutInfo> shortcuts)
    {
        var normalizedName = Normalize(app.DisplayName);

        return shortcuts
            .Select(s => new { Shortcut = s, Score = NameSimilarity(normalizedName, Normalize(Path.GetFileNameWithoutExtension(s.LnkPath))) })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Select(x => x.Shortcut)
            .FirstOrDefault();
    }

    /// Longer shared substring between the two normalized names, in characters.
    /// Favors "discord" matching "Discord" over an unrelated short overlap.
    private static int NameSimilarity(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0)
            return 0;
        if (a == b)
            return int.MaxValue;
        if (a.Contains(b) || b.Contains(a))
            return Math.Min(a.Length, b.Length);
        return 0;
    }

    private static string Normalize(string s) =>
        new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}
