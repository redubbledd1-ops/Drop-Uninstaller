namespace DropUninstaller.Services;

public sealed class RecycleBinItem
{
    public string Name { get; set; } = "";
    public string OriginalLocation { get; set; } = "";
    public string DeletedAt { get; set; } = "";
    public string Size { get; set; } = "";

    /// The item's actual path inside the hidden $Recycle.Bin folder —
    /// a stable identifier for later restore/delete, unlike the
    /// Shell-formatted display columns above.
    public string Path { get; set; } = "";

    public string IconGlyph => FileTypeIcon.GetGlyph(Name, Path);
}

/// Lists Recycle Bin contents via Shell.Application COM automation. Column
/// indices 0-3 (Name/Original location/Date deleted/Size) are the Shell's
/// fixed detail-column positions for the Recycle Bin and are stable across
/// Windows UI languages — only the column labels are translated, not the
/// order.
public static class RecycleBinContents
{
    /// Only one thread at a time may enumerate the bin through the Shell
    /// (list refresh, the icon check, auto delete): overlapping reads made
    /// the Shell throw now and then.
    public static readonly object BinLock = new();

    public static List<RecycleBinItem> List()
    {
        lock (BinLock)
            return ListCore();
    }

    private static List<RecycleBinItem> ListCore()
    {
        var items = new List<RecycleBinItem>();

        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
            return items;

        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic bin = shell.Namespace(10); // CSIDL_BITBUCKET
        if (bin is null)
            return items;

        dynamic folderItems = bin.Items();
        int count = folderItems.Count;

        for (var i = 0; i < count; i++)
        {
            try
            {
                dynamic item = folderItems.Item(i);
                items.Add(new RecycleBinItem
                {
                    Name = (string)bin.GetDetailsOf(item, 0),
                    OriginalLocation = (string)bin.GetDetailsOf(item, 1),
                    DeletedAt = (string)bin.GetDetailsOf(item, 2),
                    Size = (string)bin.GetDetailsOf(item, 3),
                    Path = (string)item.Path
                });
            }
            catch
            {
                // An item that vanished while we were reading (restored or
                // deleted in the meantime) — skip it instead of failing the
                // whole list.
            }
        }

        return items;
    }
}
