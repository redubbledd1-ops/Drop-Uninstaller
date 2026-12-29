using System.IO;
using System.Text.Json;

namespace DropUninstaller.Services;

public sealed class AppSettings
{
    private static readonly string SettingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "settings.json");

    public bool InstantDeleteNonPrograms { get; set; } = true;
    public bool InstantUninstall { get; set; } = true;

    /// After an uninstall, shortcuts left behind that no longer open
    /// anything go straight to the Recycle Bin instead of being listed in
    /// the leftovers window.
    public bool AutoRemoveBrokenShortcuts { get; set; } = true;

    /// "app" (start the program) or "folder" (open its install folder) —
    /// what a double-click on a row in Applications does, for every app.
    public string AppsDoubleClick { get; set; } = "app";

    /// Forced removal: tick "create a Windows restore point first" (remembered).
    public bool RestorePointBeforeForce { get; set; } = true;

    /// "auto" (detect Dutch, else English), "nl", or "en".
    public string Language { get; set; } = "auto";

    public int FileHistoryRetentionDays { get; set; } = 90;
    public int ProgramHistoryRetentionDays { get; set; } = 90;

    /// "apps" or "recyclebin" — which tab is selected when the app opens.
    public string StartPage { get; set; } = "recyclebin";

    /// "light" or "dark".
    public string Theme { get; set; } = "light";

    /// "details" (column list) or "icons" (icon grid) for the Recycle Bin tab.
    public string RecycleBinViewMode { get; set; } = "details";

    public double RecycleBinIconSize { get; set; } = 48;

    /// "Name", "OriginalLocation", "DeletedAt" or "Size".
    public string RecycleBinSortBy { get; set; } = "DeletedAt";
    public bool RecycleBinSortDescending { get; set; } = true;

    /// Adds an "Uninstall with Drop Uninstaller" entry to the right-click
    /// menu of .exe files and shortcuts (HKCU, no admin rights needed).
    public bool ContextMenuUninstall { get; set; } = true;

    /// Seconds between automatic refreshes of the active tab's list, or 0 to
    /// disable auto-refresh entirely.
    public int AutoRefreshIntervalSeconds { get; set; } = 3;

    /// "DeletedAt" or "Kind" — sort field for the "Verwijderd" history tab.
    public string DeletedAppsSortBy { get; set; } = "DeletedAt";
    public bool DeletedAppsSortDescending { get; set; } = true;

    /// Appends the resolved .exe/shortcut's file extension after the app's
    /// display name in the Apps list (e.g. "Google Chrome.exe"), off by
    /// default to match the app's existing plain-name look.
    public bool ShowFileExtensions { get; set; }

    /// Auto delete (see AutoDeleteService): permanently remove items from
    /// the Recycle Bin once they're older than AutoDeleteAgeValue
    /// AutoDeleteAgeUnit ("hours", "days", "weeks" or "months"). Off by
    /// default — this deletes for good.
    public bool AutoDeleteByAge { get; set; }
    public int AutoDeleteAgeValue { get; set; } = 30;
    public string AutoDeleteAgeUnit { get; set; } = "days";

    /// Auto delete: when the Recycle Bin grows past AutoDeleteMaxSizeValue
    /// AutoDeleteMaxSizeUnit ("MB" or "GB"), permanently remove the oldest
    /// items until it fits again.
    public bool AutoDeleteBySize { get; set; }
    public int AutoDeleteMaxSizeValue { get; set; } = 5;
    public string AutoDeleteMaxSizeUnit { get; set; } = "GB";

    /// Set once the one-time cleanup of "Verwijderd" entries for programs
    /// that were never actually uninstalled (cancelled uninstallers) has run.
    public bool LegacyHistoryCleaned { get; set; }

    /// The window/taskbar icon follows the Recycle Bin: empty, filled, or —
    /// once it holds IconOverflowValue IconOverflowUnit ("MB" or "GB") or
    /// more, or a drive in DriveFullWarnings is full enough — a red "!"
    /// warning icon. See BinIcon.
    public bool DynamicIcon { get; set; } = true;

    /// Off by default — DriveFullWarnings (below) is the default "!" trigger.
    public bool IconOverflowBySizeEnabled { get; set; }
    public int IconOverflowValue { get; set; } = 5;
    public string IconOverflowUnit { get; set; } = "GB";

    /// Per-drive "!" warning once a drive is this full, independent of the
    /// Recycle Bin's own contents. "C" starts on at 95%; other drives are
    /// added (off, 90%) the first time Settings sees them.
    public List<DriveFullWarning> DriveFullWarnings { get; set; } = new()
    {
        new DriveFullWarning { Drive = "C", Enabled = true, PercentFull = 95 }
    };

    /// Checks GitHub for a new release on every normal start-up (Settings >
    /// General), offering to download and install it. On by default.
    public bool AutoCheckForUpdates { get; set; } = true;

    /// Settings > Notifications: at every normal start, check for a problem
    /// (a drive in DriveFullWarnings full enough, or the Recycle Bin bigger
    /// than IconOverflowValue) and explain what's wrong, in the app and/or
    /// as a Windows notification — see StartupNotifications. The in-app one
    /// is on by default; the Windows one (useful with BackgroundService, but
    /// works without it too) is off by default.
    public bool NotifyInAppOnStartup { get; set; } = true;
    public bool NotifyWindowsOnStartup { get; set; }

    /// Background service (see BackgroundHost / TrayService): keeps the app
    /// running in the system tray and starts it with Windows, so auto delete
    /// and the Recycle Bin icon keep working with the window closed.
    /// Off by default.
    public bool BackgroundService { get; set; }

    /// Columns the user switched off through the right-click menu on a column
    /// header, as "List.Column" ids (e.g. "Apps.Reason", "Bin.Size").
    public List<string> HiddenColumns { get; set; } = new();

    /// Sort of the Applications list: a binding path such as "App.DisplayName"
    /// or "" for the default order (status, then name).
    public string AppsSortBy { get; set; } = "";
    public bool AppsSortDescending { get; set; }

    /// Main window size and position, remembered across restarts (and
    /// survives app updates — this file lives in %AppData%, not the install
    /// folder). Left/Top are null the first time the app ever runs, so it
    /// opens at Windows' own default position.
    public double WindowWidth { get; set; } = 1000;
    public double WindowHeight { get; set; } = 684;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool WindowMaximized { get; set; }

    /// Column widths the user dragged, per list, as "List.Column" ids
    /// (same ids as HiddenColumns) mapped to a pixel width.
    public Dictionary<string, double> ColumnWidths { get; set; } = new();

    /// Column order the user dragged, per list ("Apps", "Bin", "Deleted"),
    /// as the ordered list of that list's column ids.
    public Dictionary<string, List<string>> ColumnOrder { get; set; } = new();

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath));
                if (loaded is not null)
                    return loaded;
            }
        }
        catch
        {
            // Corrupt or unreadable settings file — fall back to defaults.
        }

        return new AppSettings();
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(SettingsPath)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this));
    }
}

/// One drive's "!" threshold — see AppSettings.DriveFullWarnings.
public sealed class DriveFullWarning
{
    public string Drive { get; set; } = "";
    public bool Enabled { get; set; }
    public int PercentFull { get; set; } = 90;
}
