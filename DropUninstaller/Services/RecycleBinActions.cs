namespace DropUninstaller.Services;

/// Restores specific Recycle Bin items via Shell.Application COM automation,
/// matched by RecycleBinItem.Path. There's no documented API for restoring a
/// specific recycled item — it goes through the item's own shell verb,
/// matched by name fragment since the exact label is locale-specific (same
/// trick as the installer's taskbar-pin verb matching). Permanent delete
/// uses RecycleBinService.DeletePermanently instead — a proper Win32 API
/// call, since matching a "delete" verb this way turned out not to reliably
/// remove anything.
public static class RecycleBinActions
{
    public static void Restore(IEnumerable<string> paths) =>
        InvokeVerb(paths, "restore", "terugzetten");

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
        // restore/delete removes an entry from the live collection.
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
