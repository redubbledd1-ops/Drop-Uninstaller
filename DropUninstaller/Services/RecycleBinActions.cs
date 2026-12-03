using System.IO;

namespace DropUninstaller.Services;

/// Restores specific Recycle Bin items, matched by RecycleBinItem.Path.
///
/// The old implementation clicked the item's Shell "Restore" verb by
/// matching its label ("restore"/"terugzetten") — that only works on
/// English and Dutch Windows and silently did nothing anywhere else (and
/// whenever the Shell didn't expose the verb). Restore now moves the item
/// back itself using the original path Windows stores in the matching "$I"
/// record (see RecycleBinMetadata), which is the same on every language, and
/// only falls back to the verb when that record can't be read. Permanent
/// delete uses RecycleBinService.DeletePermanently instead.
public static class RecycleBinActions
{
    // Labels of the Shell's "Restore" verb in the common Windows languages,
    // matched as fragments (case-insensitive) for the fallback path.
    private static readonly string[] RestoreVerbFragments =
    {
        "restore", "terugzetten", "herstel", "wiederherstellen", "restaur", "ripristin",
        "återställ", "przywr", "восстанов", "还原", "復元", "복원"
    };

    /// Returns the paths that could NOT be restored (empty = all done).
    public static List<string> Restore(IEnumerable<string> paths)
    {
        var failed = new List<string>();
        var needVerb = new List<string>();

        foreach (var path in paths)
        {
            try
            {
                if (TryRestoreDirectly(path))
                    continue;
            }
            catch
            {
                // Fall through to the Shell verb.
            }

            needVerb.Add(path);
        }

        if (needVerb.Count > 0)
        {
            try
            {
                InvokeVerb(needVerb, RestoreVerbFragments);
            }
            catch
            {
                // Judged below by whether the items are really gone.
            }

            failed.AddRange(needVerb.Where(Exists));
        }

        return failed;
    }

    private static bool TryRestoreDirectly(string rPath)
    {
        var original = RecycleBinMetadata.TryReadOriginalPath(rPath);
        if (original is null || !Exists(rPath))
            return false;

        var folder = Path.GetDirectoryName(original);
        if (string.IsNullOrEmpty(folder))
            return false;

        // The original folder may itself have been deleted since.
        Directory.CreateDirectory(folder);

        // Never overwrite something that has taken the old name in the meantime.
        var target = GetUniquePath(original);

        if (Directory.Exists(rPath))
            Directory.Move(rPath, target);
        else
            File.Move(rPath, target);

        RecycleBinMetadata.TryDeleteRecord(rPath);
        return true;
    }

    private static string GetUniquePath(string path)
    {
        if (!Exists(path))
            return path;

        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);

        for (var i = 2; ; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Exists(candidate))
                return candidate;
        }
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static void InvokeVerb(IEnumerable<string> paths, params string[] verbNameFragments)
    {
        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
            return;

        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic bin = shell.Namespace(10); // CSIDL_BITBUCKET
        if (bin is null)
            return;

        dynamic folderItems = bin.Items();
        int count = folderItems.Count;

        var pathSet = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);

        // Collect the matching COM item references in a first pass — acting
        // immediately while enumerating would shift later indices as each
        // restore removes an entry from the live collection.
        var targets = new List<dynamic>();
        for (var i = 0; i < count; i++)
        {
            dynamic item = folderItems.Item(i);
            if (pathSet.Contains((string)item.Path))
                targets.Add(item);
        }

        foreach (var item in targets)
        {
            try
            {
                dynamic verbs = item.Verbs();
                int verbCount = verbs.Count;
                for (var v = 0; v < verbCount; v++)
                {
                    dynamic verb = verbs.Item(v);
                    var name = ((string)verb.Name).ToLowerInvariant();
                    if (Array.Exists(verbNameFragments, f => name.Contains(f)))
                    {
                        verb.DoIt();
                        break;
                    }
                }
            }
            catch
            {
                // Best-effort per item — one failure shouldn't abort the rest.
            }
        }
    }
}
