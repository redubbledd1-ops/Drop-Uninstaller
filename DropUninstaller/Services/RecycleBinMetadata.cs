using System.IO;
using System.Text;

namespace DropUninstaller.Services;

/// Reads the bookkeeping Windows keeps next to every Recycle Bin item. A
/// deleted "C:\x\foo.txt" lives in C:\$Recycle.Bin\&lt;SID&gt; as two entries:
/// "$R&lt;id&gt;.txt" (the file itself, under a scrambled name) and
/// "$I&lt;id&gt;.txt" (a small record holding the original full path). That
/// pairing is the same on every Windows language, unlike the Shell's verb
/// names.
public static class RecycleBinMetadata
{
    /// The original full path of a "$R..." item, or null when its "$I..."
    /// record is missing or unreadable.
    public static string? TryReadOriginalPath(string rPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(rPath);
            var name = Path.GetFileName(rPath.TrimEnd('\\'));
            if (dir is null || !name.StartsWith("$R", StringComparison.OrdinalIgnoreCase))
                return null;

            var iPath = Path.Combine(dir, "$I" + name[2..]);
            if (!File.Exists(iPath))
                return null;

            using var stream = new FileStream(iPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new BinaryReader(stream);

            var version = reader.ReadInt64();
            reader.ReadInt64(); // original size
            reader.ReadInt64(); // deletion time (FILETIME)

            string path;
            if (version == 2)
            {
                // Windows 10+: character count, then the path (UTF-16).
                var length = reader.ReadInt32();
                if (length <= 0 || length > 32768)
                    return null;
                path = Encoding.Unicode.GetString(reader.ReadBytes(length * 2));
            }
            else
            {
                // Vista/7: fixed 520-byte (260 char) UTF-16 buffer.
                path = Encoding.Unicode.GetString(reader.ReadBytes(520));
            }

            var end = path.IndexOf('\0');
            if (end >= 0)
                path = path[..end];

            return Path.IsPathRooted(path) ? path : null;
        }
        catch
        {
            return null;
        }
    }

    /// Deletes the "$I..." record belonging to a "$R..." item.
    public static void TryDeleteRecord(string rPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(rPath);
            var name = Path.GetFileName(rPath.TrimEnd('\\'));
            if (dir is null || !name.StartsWith("$R", StringComparison.OrdinalIgnoreCase))
                return;

            var iPath = Path.Combine(dir, "$I" + name[2..]);
            if (File.Exists(iPath))
                File.Delete(iPath);
        }
        catch
        {
            // Best effort.
        }
    }
}
