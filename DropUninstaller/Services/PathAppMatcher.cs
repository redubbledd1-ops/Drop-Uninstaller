using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed record PathMatch(InstalledApp App, int Confidence);

/// Matches a dropped file/folder path to the registry Uninstall entry whose
/// InstallLocation/DisplayIcon/UninstallString folder best contains it —
/// the reverse direction of AppShortcutMatcher (which starts from the app).
public sealed class PathAppMatcher
{
    public PathMatch? FindBestMatch(string droppedPath, IEnumerable<InstalledApp> apps)
    {
        var targetFolder = Directory.Exists(droppedPath)
            ? PathHelpers.NormalizeFolder(droppedPath)
            : PathHelpers.GetFolder(droppedPath);

        if (targetFolder is null)
            return null;

        PathMatch? best = null;
        foreach (var app in apps)
        {
            if (app.IsSystemComponent)
                continue;

            var referenceFolder = PathHelpers.GetReferenceFolder(app);
            if (referenceFolder is null)
                continue;

            var score = PathHelpers.FolderOverlapScore(referenceFolder, targetFolder);
            if (score > 0 && (best is null || score > best.Confidence))
                best = new PathMatch(app, score);
        }

        return best;
    }
}
