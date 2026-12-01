using System.IO;
using System.Text.Json;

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
}

/// Persisted on disk (not just in memory) because the app often closes
/// itself right after a single drop-onto-icon action, which would
/// otherwise wipe an in-memory history immediately.
public static class DeletionHistory
{
    private static readonly string HistoryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "deletion-history.json");

    public static void Record(string name, DeletionKind kind, AppSettings settings, string originalPath = "")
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
        entries.Add(new DeletionEntry { Name = name, Kind = kind, DeletedAtUtc = DateTime.UtcNow, OriginalPath = originalPath });
        Save(entries);
    }

    /// Loads the history, dropping (and persisting the removal of) entries
    /// older than the configured retention period for their kind.
    public static List<DeletionEntry> LoadPruned(AppSettings settings)
    {
        var entries = Load();
        var now = DateTime.UtcNow;

        var kept = entries.Where(e =>
        {
            var retentionDays = e.Kind == DeletionKind.File
                ? settings.FileHistoryRetentionDays
                : settings.ProgramHistoryRetentionDays;
            // Negative retention means "never" — keep the entry forever.
            return retentionDays < 0 || (now - e.DeletedAtUtc).TotalDays <= retentionDays;
        }).ToList();

        if (kept.Count != entries.Count)
            Save(kept);

        return kept;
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
