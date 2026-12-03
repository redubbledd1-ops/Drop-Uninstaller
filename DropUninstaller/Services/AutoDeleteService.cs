using System.Globalization;
using System.IO;

namespace DropUninstaller.Services;

public enum AutoDeleteReason { Age, Size }

public sealed class AutoDeleteCandidate
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public DateTime? DeletedAtLocal { get; set; }
    public long SizeBytes { get; set; }
    public AutoDeleteReason Reason { get; set; }
}

public sealed class AutoDeleteResult
{
    public int Count { get; set; }
    public long Bytes { get; set; }
}

/// Permanently removes items from the Recycle Bin based on the user's
/// auto-delete rules (AppSettings.AutoDelete*): items older than a set
/// time, and/or — when the bin grows past a maximum size — the oldest items
/// until it fits again. Plan() reads the bin through Shell.Application COM,
/// so it must run on an STA thread (use StaTask.Run); Execute() reuses
/// RecycleBinService.DeletePermanently.
public static class AutoDeleteService
{
    private static readonly object RunLock = new();
    private static bool _running;

    public static bool IsActive(AppSettings s) => s.AutoDeleteByAge || s.AutoDeleteBySize;

    public static TimeSpan MaxAge(AppSettings s)
    {
        var value = Math.Max(1, s.AutoDeleteAgeValue);
        return s.AutoDeleteAgeUnit switch
        {
            "hours" => TimeSpan.FromHours(value),
            "weeks" => TimeSpan.FromDays(value * 7.0),
            "months" => TimeSpan.FromDays(value * 30.0),
            _ => TimeSpan.FromDays(value)
        };
    }

    public static long MaxBytes(AppSettings s)
    {
        var value = Math.Max(1, s.AutoDeleteMaxSizeValue);
        var unit = s.AutoDeleteMaxSizeUnit == "MB" ? 1024L * 1024 : 1024L * 1024 * 1024;
        return value * unit;
    }

    /// Works out which items the current rules would delete, without
    /// deleting anything.
    public static List<AutoDeleteCandidate> Plan(AppSettings s)
    {
        var result = new List<AutoDeleteCandidate>();
        if (!IsActive(s))
            return result;

        var items = ReadBin();
        var remaining = new List<BinEntry>();

        if (s.AutoDeleteByAge)
        {
            var cutoff = DateTime.Now - MaxAge(s);
            foreach (var item in items)
            {
                // An item whose deletion date couldn't be read is never
                // removed by age — better to keep it than to guess.
                if (item.DeletedAt is { } at && at < cutoff)
                    result.Add(ToCandidate(item, AutoDeleteReason.Age));
                else
                    remaining.Add(item);
            }
        }
        else
        {
            remaining.AddRange(items);
        }

        if (s.AutoDeleteBySize)
        {
            var max = MaxBytes(s);
            var total = remaining.Sum(i => i.SizeBytes);

            if (total > max)
            {
                // Oldest first; items with an unknown date count as newest
                // so they're the last ones to go.
                foreach (var item in remaining.OrderBy(i => i.DeletedAt ?? DateTime.MaxValue))
                {
                    if (total <= max)
                        break;

                    result.Add(ToCandidate(item, AutoDeleteReason.Size));
                    total -= item.SizeBytes;
                }
            }
        }

        return result;
    }

    public static AutoDeleteResult Execute(IReadOnlyList<AutoDeleteCandidate> candidates)
    {
        var done = new AutoDeleteResult();
        var service = new RecycleBinService();

        // Chunked so one locked or failing item only costs its own chunk.
        foreach (var chunk in candidates.Chunk(25))
        {
            try
            {
                service.DeletePermanently(chunk.Select(c => c.Path));
                done.Count += chunk.Length;
                done.Bytes += chunk.Sum(c => c.SizeBytes);
            }
            catch
            {
                // Best-effort — try the remaining chunks.
            }
        }

        return done;
    }

    /// Plan + Execute in one go, skipped if another run is still going.
    /// Call from an STA thread.
    public static AutoDeleteResult Run(AppSettings s)
    {
        lock (RunLock)
        {
            if (_running)
                return new AutoDeleteResult();
            _running = true;
        }

        try
        {
            return Execute(Plan(s));
        }
        finally
        {
            lock (RunLock)
                _running = false;
        }
    }

    public static string FormatBytes(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0
            ? $"{bytes} B"
            : $"{value.ToString("0.#", CultureInfo.CurrentCulture)} {units[unit]}";
    }

    private sealed class BinEntry
    {
        public string Name = "";
        public string Path = "";
        public DateTime? DeletedAt;
        public long SizeBytes;
    }

    private static AutoDeleteCandidate ToCandidate(BinEntry e, AutoDeleteReason reason) => new()
    {
        Name = e.Name,
        Path = e.Path,
        DeletedAtLocal = e.DeletedAt,
        SizeBytes = e.SizeBytes,
        Reason = reason
    };

    private static List<BinEntry> ReadBin()
    {
        var entries = new List<BinEntry>();

        var shellType = Type.GetTypeFromProgID("Shell.Application");
        if (shellType is null)
            return entries;

        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic bin = shell.Namespace(10); // CSIDL_BITBUCKET
        if (bin is null)
            return entries;

        dynamic folderItems = bin.Items();
        int count = folderItems.Count;

        for (var i = 0; i < count; i++)
        {
            try
            {
                dynamic item = folderItems.Item(i);
                var path = (string)item.Path;
                entries.Add(new BinEntry
                {
                    Name = (string)bin.GetDetailsOf(item, 0),
                    Path = path,
                    DeletedAt = (DateTime?)ReadDeletedAt(bin, item),
                    SizeBytes = (long)ReadSize(item, path)
                });
            }
            catch
            {
                // Skip items the Shell can't describe.
            }
        }

        return entries;
    }

    /// The "Date deleted" detail column is shown in local time, formatted
    /// for the user's locale (with invisible LTR/RTL marks around it), so
    /// parse that first; the DateDeleted property is the fallback.
    private static DateTime? ReadDeletedAt(dynamic bin, dynamic item)
    {
        try
        {
            var text = ((string)bin.GetDetailsOf(item, 2))
                .Replace("‎", "").Replace("‏", "").Trim();
            if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed))
                return parsed;
        }
        catch
        {
        }

        try
        {
            object? value = item.ExtendedProperty("System.Recycle.DateDeleted");
            if (value is DateTime dt)
                return dt.Kind == DateTimeKind.Utc ? dt.ToLocalTime() : dt;
        }
        catch
        {
        }

        return null;
    }

    /// Real size from the $Recycle.Bin path (the Shell's own size column is
    /// a formatted string and unreliable for folders).
    private static long ReadSize(dynamic item, string path)
    {
        try
        {
            if (File.Exists(path))
                return new FileInfo(path).Length;

            if (Directory.Exists(path))
            {
                long total = 0;
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                foreach (var file in Directory.EnumerateFiles(path, "*", options))
                {
                    try { total += new FileInfo(file).Length; } catch { }
                }
                return total;
            }
        }
        catch
        {
        }

        try
        {
            return (long)item.Size;
        }
        catch
        {
            return 0;
        }
    }
}
