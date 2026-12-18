using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;

namespace DropUninstaller.Services;

/// Export/import of the app's own settings and Deleted-history as one .zip,
/// e.g. to move to a new PC or to keep a copy before a reinstall.
///
/// Deliberately not "zip the whole %AppData%\DropUninstaller folder": that
/// also holds registry backups of other programs, logs and caches that don't
/// belong on another machine. Only settings.json and deletion-history.json
/// go in, next to a small manifest that marks the file as ours.
public static class SettingsTransfer
{
    public const string FileExtension = ".dropbackup";

    private const string ManifestEntry = "manifest.json";
    private const string SettingsEntry = "settings.json";
    private const string HistoryEntry = "deletion-history.json";
    private const string AppId = "DropUninstaller";

    /// An exported file is a few KB; anything far bigger is not ours (or a
    /// zip bomb) and isn't decompressed at all.
    private const long MaxEntryBytes = 10 * 1024 * 1024;

    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppId);

    /// Settings that describe this PC's screen layout rather than a choice
    /// the user made — importing another monitor's window position could put
    /// the window off-screen, so these keep their current value.
    private static readonly HashSet<string> MachineOnlySettings = new()
    {
        nameof(AppSettings.WindowWidth), nameof(AppSettings.WindowHeight),
        nameof(AppSettings.WindowLeft), nameof(AppSettings.WindowTop),
        nameof(AppSettings.WindowMaximized),
    };

    private sealed class Manifest
    {
        public string App { get; set; } = "";
        public int Format { get; set; }
        public string AppVersion { get; set; } = "";
        public DateTime ExportedAtUtc { get; set; }
    }

    public sealed record ImportResult(int HistoryAdded, int HistoryTotal);

    /// A file refused on import, with a message meant for the user. Nothing
    /// was changed when this is thrown.
    public sealed class RejectedException : Exception
    {
        public RejectedException(string message, Exception? inner = null) : base(message, inner) { }
    }

    public static string DefaultFileName() => $"DropUninstaller-{DateTime.Now:yyyy-MM-dd}{FileExtension}";

    /// Writes the current settings (as saved on disk — every setting saves
    /// itself the moment it's changed) and the full history to `path`.
    public static void Export(AppSettings settings, string path)
    {
        settings.Save();

        var temp = path + ".tmp";
        using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
        {
            WriteJson(zip, ManifestEntry, new Manifest
            {
                App = AppId,
                Format = 1,
                AppVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "",
                ExportedAtUtc = DateTime.UtcNow
            });
            WriteJson(zip, SettingsEntry, settings);
            WriteJson(zip, HistoryEntry, DeletionHistory.LoadAll());
        }

        // Only replace an existing file once the new one is complete.
        File.Move(temp, path, overwrite: true);
    }

    /// Reads and fully validates `path` before touching anything: a wrong,
    /// damaged or foreign file throws RejectedException and changes
    /// nothing. Then copies the imported settings into `settings` (the live
    /// instance the app uses) and merges the history — entries already
    /// present aren't duplicated, and nothing already in the history is lost.
    /// A safety copy of the current state is exported first.
    public static ImportResult Import(AppSettings settings, string path)
    {
        AppSettings imported;
        List<DeletionEntry> importedHistory;

        try
        {
            using var zip = ZipFile.OpenRead(path);

            var manifest = ReadJson<Manifest>(zip, ManifestEntry);
            if (manifest?.App != AppId)
                throw new RejectedException(AppLocalization.T(
                    "Dit is geen back-up van Drop Uninstaller.",
                    "This is not a Drop Uninstaller backup."));
            if (manifest.Format > 1)
                throw new RejectedException(AppLocalization.T(
                    "Deze back-up is gemaakt met een nieuwere versie van Drop Uninstaller. Werk de app eerst bij.",
                    "This backup was made by a newer version of Drop Uninstaller. Update the app first."));

            imported = ReadJson<AppSettings>(zip, SettingsEntry)
                ?? throw new RejectedException(Damaged());
            importedHistory = ReadJson<List<DeletionEntry>>(zip, HistoryEntry) ?? new List<DeletionEntry>();
        }
        catch (RejectedException)
        {
            // One of our own, already user-readable messages.
            throw;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or IOException or NotSupportedException)
        {
            throw new RejectedException(Damaged(), ex);
        }

        Validate(imported);

        Directory.CreateDirectory(BackupFolder);
        Export(settings, Path.Combine(BackupFolder, $"before-import-{DateTime.Now:yyyyMMdd-HHmmss}{FileExtension}"));

        foreach (var property in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.CanRead && property.CanWrite && !MachineOnlySettings.Contains(property.Name))
                property.SetValue(settings, property.GetValue(imported));
        }
        settings.Save();

        var added = DeletionHistory.Merge(importedHistory);
        return new ImportResult(added, importedHistory.Count);
    }

    /// Where the automatic "before import" copies go.
    public static string BackupFolder => Path.Combine(DataFolder, "backups");

    private static string Damaged() => AppLocalization.T(
        "Het bestand is beschadigd of onleesbaar.",
        "The file is damaged or unreadable.");

    /// Values the app only ever writes from a fixed set; anything else came
    /// from a hand-edited file and would otherwise surface as odd behaviour.
    private static void Validate(AppSettings s)
    {
        static bool OneOf(string value, params string[] allowed) => allowed.Contains(value);

        var ok = (s.Language == "auto" || AppLocalization.Languages.Any(l => l.Code == s.Language))
                 && OneOf(s.Theme, "light", "dark")
                 && OneOf(s.StartPage, "apps", "recyclebin")
                 && OneOf(s.RecycleBinViewMode, "details", "icons")
                 && OneOf(s.AutoDeleteAgeUnit, "hours", "days", "weeks", "months")
                 && OneOf(s.AutoDeleteMaxSizeUnit, "MB", "GB")
                 && OneOf(s.IconOverflowUnit, "MB", "GB")
                 && s.AutoRefreshIntervalSeconds is >= 0 and <= 3600
                 && s.AutoDeleteAgeValue > 0 && s.AutoDeleteMaxSizeValue > 0 && s.IconOverflowValue > 0
                 && s.FileHistoryRetentionDays >= -1 && s.ProgramHistoryRetentionDays >= -1
                 && s.DriveFullWarnings is not null && s.HiddenColumns is not null
                 && s.ColumnWidths is not null && s.ColumnOrder is not null
                 && s.DriveFullWarnings.All(d => d is not null && d.PercentFull is >= 1 and <= 100);

        if (!ok)
            throw new RejectedException(AppLocalization.T(
                "De back-up bevat ongeldige instellingen en is niet geïmporteerd.",
                "The backup contains invalid settings and was not imported."));
    }

    private static void WriteJson<T>(ZipArchive zip, string name, T value)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var stream = entry.Open();
        JsonSerializer.Serialize(stream, value, new JsonSerializerOptions { WriteIndented = true });
    }

    private static T? ReadJson<T>(ZipArchive zip, string name)
    {
        var entry = zip.GetEntry(name) ?? throw new RejectedException(Damaged());
        if (entry.Length > MaxEntryBytes)
            throw new RejectedException(Damaged());

        using var stream = entry.Open();
        return JsonSerializer.Deserialize<T>(stream);
    }
}
