using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace DropUninstaller.Services;

public enum DeletionKind { File, Program }

public sealed class DeletionEntry
{
    public string Name { get; set; } = "";
    public DeletionKind Kind { get; set; }
    public DateTime DeletedAtUtc { get; set; }

    /// The file's or install location's path before it was deleted — used
    /// by the "Verwijderd" tab's "Kopieer oud adres"/"Open oud adres"
    /// actions. May be empty for older entries recorded before this field
    /// existed.
    public string OriginalPath { get; set; } = "";

    /// Registry uninstall key (full path, e.g. HKEY_LOCAL_MACHINE\...\Uninstall\{id})
    /// of a program whose uninstaller was started but may not have finished
    /// — empty for files, Store apps and entries from before this field
    /// existed.
    public string RegistryKeyPath { get; set; } = "";

    /// True while the uninstaller has been launched but the program's
    /// registry key is still there: the user may have cancelled, so the
    /// entry stays hidden from the history until the key is actually gone
    /// (see LoadPruned).
    public bool Pending { get; set; }
}

/// Persisted on disk (not just in memory) because the app often closes
/// itself right after a single drop-onto-icon action, which would
/// otherwise wipe an in-memory history immediately.
public static class DeletionHistory
{
    /// A launched uninstaller that never removed its registry key within
    /// this long is treated as cancelled and forgotten.
    private static readonly TimeSpan PendingExpiry = TimeSpan.FromHours(24);

    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "deletion-history.json");

    /// For a program removed through its own uninstaller, pass its
    /// registryKeyPath: launching the uninstaller doesn't mean the program
    /// is gone (the user can still hit Cancel in it), so the entry is stored
    /// as pending and only shows up in the history once that key has really
    /// disappeared.
    public static void Record(string name, DeletionKind kind, AppSettings settings, string originalPath = "", string registryKeyPath = "")
    {
        // A retention of 0 ("Nooit"/"Never") means don't keep history at all
        // for this kind — distinct from a negative retention ("Oneindig"/
        // "Forever"), which keeps it indefinitely. Skip writing the entry
        // entirely rather than recording it and pruning it on next load, so
        // it's never written to disk even briefly.
        var retentionDays = kind == DeletionKind.File
            ? settings.FileHistoryRetentionDays
            : settings.ProgramHistoryRetentionDays;
        if (retentionDays == 0)
            return;

        var entries = Load();
        entries.Add(new DeletionEntry
        {
            Name = name,
            Kind = kind,
            DeletedAtUtc = DateTime.UtcNow,
            OriginalPath = originalPath,
            RegistryKeyPath = registryKeyPath,
            Pending = !string.IsNullOrEmpty(registryKeyPath)
        });
        Save(entries);
    }

    /// Records Recycle Bin items that were just deleted for good (selected
    /// items, emptying the bin, automatic cleanup). Before this, only files
    /// dropped onto the app and programs uninstalled through it were ever
    /// recorded — someone who deletes in Explorer and empties the bin with
    /// Drop Uninstaller saw an empty "Deleted" tab forever. An item that's
    /// already in the history (it was dropped onto the app earlier) isn't
    /// added a second time; the bin's display name may lack the extension,
    /// so that comparison ignores it.
    public static void RecordPermanentlyDeleted(IEnumerable<(string Name, string OriginalLocation)> items, AppSettings settings)
    {
        if (settings.FileHistoryRetentionDays == 0)
            return;

        var entries = Load();
        var known = entries
            .Where(e => e.Kind == DeletionKind.File && !string.IsNullOrEmpty(e.OriginalPath))
            .SelectMany(e => new[] { e.OriginalPath, WithoutExtension(e.OriginalPath) })
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var now = DateTime.UtcNow;
        var added = 0;
        foreach (var (name, location) in items)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;

            string path;
            try
            {
                path = string.IsNullOrWhiteSpace(location) ? "" : Path.Combine(location, name);
            }
            catch (ArgumentException)
            {
                path = "";
            }

            if (path.Length > 0 && (known.Contains(path) || known.Contains(WithoutExtension(path))))
                continue;

            entries.Add(new DeletionEntry { Name = name, Kind = DeletionKind.File, DeletedAtUtc = now, OriginalPath = path });
            if (path.Length > 0)
                known.Add(path);
            added++;
        }

        if (added > 0)
            Save(entries);

        static string WithoutExtension(string p)
        {
            try
            {
                return Path.Combine(Path.GetDirectoryName(p) ?? "", Path.GetFileNameWithoutExtension(p));
            }
            catch (ArgumentException)
            {
                return p;
            }
        }
    }

    /// Loads the history, dropping (and persisting the removal of) entries
    /// older than the configured retention period for their kind. Pending
    /// uninstalls are settled first: confirmed once their registry key is
    /// gone, forgotten when it's still there after PendingExpiry (cancelled).
    /// Pending entries that are still undecided aren't returned.
    public static List<DeletionEntry> LoadPruned(AppSettings settings)
    {
        var entries = Load();
        var now = DateTime.UtcNow;
        var changed = false;

        var kept = new List<DeletionEntry>();
        foreach (var entry in entries)
        {
            if (entry.Pending)
            {
                if (!RegistryKeyExists(entry.RegistryKeyPath))
                {
                    entry.Pending = false;
                    changed = true;
                }
                else if (now - entry.DeletedAtUtc > PendingExpiry)
                {
                    changed = true;
                    continue;
                }
            }

            var retentionDays = entry.Kind == DeletionKind.File
                ? settings.FileHistoryRetentionDays
                : settings.ProgramHistoryRetentionDays;
            // Negative retention means "never" — keep the entry forever.
            if (retentionDays >= 0 && (now - entry.DeletedAtUtc).TotalDays > retentionDays)
            {
                changed = true;
                continue;
            }

            kept.Add(entry);
        }

        if (changed)
            Save(kept);

        return kept.Where(e => !e.Pending).ToList();
    }

    /// One-time cleanup of history written before cancelled uninstalls were
    /// told apart from finished ones: removes program entries (those with no
    /// registry key stored) whose name is still among the currently
    /// installed programs. Returns how many were removed.
    public static int RemoveLegacyStillInstalled(IEnumerable<string> installedNames)
    {
        var names = new HashSet<string>(installedNames, StringComparer.OrdinalIgnoreCase);
        var entries = Load();

        var kept = entries.Where(e => !(e.Kind == DeletionKind.Program
                                        && !e.Pending
                                        && string.IsNullOrEmpty(e.RegistryKeyPath)
                                        && names.Contains(e.Name))).ToList();

        var removed = entries.Count - kept.Count;
        if (removed > 0)
            Save(kept);

        return removed;
    }

    /// Everything on disk, pending entries included — for export.
    internal static List<DeletionEntry> LoadAll() => Load();

    /// Adds imported entries that aren't already there (same name, kind and
    /// time). Returns how many were added; existing entries are kept as-is.
    internal static int Merge(IEnumerable<DeletionEntry> imported)
    {
        var entries = Load();
        var seen = entries.Select(Key).ToHashSet();

        var added = 0;
        foreach (var entry in imported)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || !seen.Add(Key(entry)))
                continue;

            entries.Add(entry);
            added++;
        }

        if (added > 0)
            Save(entries.OrderBy(e => e.DeletedAtUtc).ToList());

        return added;

        static (string, DeletionKind, DateTime) Key(DeletionEntry e) =>
            (e.Name.ToUpperInvariant(), e.Kind, e.DeletedAtUtc);
    }

    internal static bool RegistryKeyExists(string fullPath)
    {
        var separator = fullPath.IndexOf('\\');
        if (separator <= 0)
            return false;

        var root = fullPath[..separator].ToUpperInvariant() switch
        {
            "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            "HKEY_CURRENT_USER" => Registry.CurrentUser,
            _ => null
        };

        // Unknown hive or unreadable key: assume the program is still there,
        // so the entry stays pending (and expires) instead of being
        // confirmed on a guess.
        if (root is null)
            return true;

        try
        {
            using var key = root.OpenSubKey(fullPath[(separator + 1)..]);
            return key is not null;
        }
        catch
        {
            return true;
        }
    }

    private static List<DeletionEntry> Load()
    {
        try
        {
            if (File.Exists(HistoryPath))
            {
                var loaded = JsonSerializer.Deserialize<List<DeletionEntry>>(File.ReadAllText(HistoryPath));
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // Corrupt or unreadable history file — start fresh.
        }

        return new List<DeletionEntry>();
    }

    private static void Save(List<DeletionEntry> entries)
    {
        var dir = Path.GetDirectoryName(HistoryPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(HistoryPath, JsonSerializer.Serialize(entries));
    }
}
