using System.IO;
using System.Runtime.InteropServices;

namespace DropUninstaller.Services;

public sealed record StagedDragItem(string BinPath, string TempPath);

public sealed class StagedDrag
{
    public string Root { get; init; } = "";
    public List<StagedDragItem> Items { get; } = new();
}

/// Makes Recycle Bin items draggable out of the app into Explorer, the
/// desktop or any folder. The bin's own files carry scrambled "$R..." names,
/// so dragging them directly would drop files with the wrong names. Instead
/// each item is staged under its real name in a temp folder (a hard link
/// when the temp folder is on the same drive — instant, no extra space —
/// otherwise a copy) and that is what gets dragged.
public static class RecycleBinDrag
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);

    private static string DragRoot => Path.Combine(Path.GetTempPath(), "DropUninstaller", "drag");

    public static StagedDrag Stage(IEnumerable<RecycleBinItem> items)
    {
        var root = Path.Combine(DragRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var staged = new StagedDrag { Root = root };

        foreach (var item in items)
        {
            try
            {
                var name = ResolveName(item);
                var temp = UniquePath(Path.Combine(root, name));

                if (Directory.Exists(item.Path))
                {
                    CopyDirectory(item.Path, temp);
                }
                else if (File.Exists(item.Path))
                {
                    if (!CreateHardLinkW(temp, item.Path, IntPtr.Zero))
                        File.Copy(item.Path, temp);
                }
                else
                {
                    continue;
                }

                staged.Items.Add(new StagedDragItem(item.Path, temp));
            }
            catch
            {
                // Skip an item that can't be staged; the rest still drag.
            }
        }

        return staged;
    }

    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public static void Cleanup(StagedDrag staged) => TryDelete(staged.Root);

    /// Removes staging folders left behind by an earlier run that was closed
    /// mid-drag.
    public static void CleanStale()
    {
        try
        {
            if (!Directory.Exists(DragRoot))
                return;

            foreach (var dir in Directory.GetDirectories(DragRoot))
            {
                if (DateTime.UtcNow - Directory.GetCreationTimeUtc(dir) > TimeSpan.FromHours(1))
                    TryDelete(dir);
            }
        }
        catch
        {
        }
    }

    private static string ResolveName(RecycleBinItem item)
    {
        var original = RecycleBinMetadata.TryReadOriginalPath(item.Path);
        var name = original is null ? "" : Path.GetFileName(original.TrimEnd('\\'));

        if (string.IsNullOrWhiteSpace(name))
        {
            // The Shell's display name can lack the extension (when Explorer
            // hides known extensions) — the "$R" item itself keeps it.
            name = item.Name;
            var ext = Path.GetExtension(item.Path);
            if (!string.IsNullOrEmpty(ext) && !name.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                name += ext;
        }

        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');

        return string.IsNullOrWhiteSpace(name) ? "item" : name;
    }

    private static string UniquePath(string path)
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

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);

        foreach (var file in Directory.GetFiles(source))
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)));

        foreach (var dir in Directory.GetDirectories(source))
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, true);
        }
        catch
        {
            // A locked file just stays in temp until the next stale sweep.
        }
    }
}
