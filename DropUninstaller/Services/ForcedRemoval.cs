using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// What "force remove" offers for a program whose own uninstaller is
/// missing, crashes or hangs: its install folder, its entry in the
/// uninstall list (registry), its Start Menu shortcut, and whatever
/// LeftoverScanner finds. The first three are pre-ticked — the user asked
/// for exactly those to go — the scanner's finds are not.
///
/// The install folder is the dangerous one: a wrong InstallLocation can
/// point at a shared folder. It is only offered when it passes every check
/// in CheckInstallFolder; otherwise the reason is reported and the rest is
/// still offered.
public static class ForcedRemoval
{
    /// InstallFolderNote: why the install folder isn't offered, or why it's
    /// offered but not ticked; null when it's offered and ticked.
    public sealed record Plan(
        IReadOnlyList<LeftoverItem> Items,
        IReadOnlySet<LeftoverItem> Preselected,
        string? InstallFolderNote);

    /// family: the program with its hidden parts (see ProgramFamily) — by
    /// the time this runs, MakeSureProgramIsInactiveAsync has made sure none
    /// of it runs or is still MSI-installed, so their entries and install
    /// folder belong to this removal too.
    public static Plan Build(AppMatchResult target, IReadOnlyCollection<InstalledApp> installed, ProgramFamily? family = null)
    {
        var app = target.App;
        var familyKeys = new HashSet<string>(
            (family?.All ?? new[] { app }).Select(a => a.RegistryKeyPath), StringComparer.OrdinalIgnoreCase);
        familyKeys.Add(app.RegistryKeyPath);
        var others = installed
            .Where(a => !familyKeys.Contains(a.RegistryKeyPath))
            .ToList();

        var items = new List<LeftoverItem>();
        var preselected = new HashSet<LeftoverItem>();

        string? skipped = null;
        string? note = null;
        var (folder, fromInstallLocation) = FindInstallFolder(app);

        // A bundle's own entry only points at its installer cache; the
        // program's folder is the InstallLocation of a hidden part.
        if (folder is null || (!fromInstallLocation && !LeftoverScanner.NameBelongsTo(Path.GetFileName(folder), app)))
        {
            foreach (var member in family?.Related ?? Array.Empty<InstalledApp>())
            {
                var (relatedFolder, relatedFromLocation) = FindInstallFolder(member);
                if (relatedFolder is not null && relatedFromLocation)
                {
                    (folder, fromInstallLocation) = (relatedFolder, true);
                    break;
                }
            }
        }

        // Without InstallLocation the folder is guessed from the uninstaller
        // or icon path — which often is an installer cache (ProgramData\
        // Package Cache\{guid}, "InstallShield Installation Information",
        // a "...\Uninstall" subfolder), not the program. Such a guess is only
        // kept when its name is clearly the app's.
        if (folder is not null && !fromInstallLocation && !LeftoverScanner.NameBelongsTo(Path.GetFileName(folder), app))
            folder = null;

        if (folder is null)
        {
            skipped = AppLocalization.T(
                "De installatiemap is onbekend of bestaat niet meer.",
                "The install folder is unknown or no longer exists.");
        }
        else
        {
            skipped = CheckInstallFolder(folder, others);
            if (skipped is null)
            {
                // A folder named after the app is ticked. One that isn't
                // ("Epic Games" for "Epic Games Launcher", "Macro Scheduler
                // 15") may be a vendor folder holding more than this app:
                // listed, but the user has to tick it deliberately.
                var named = LeftoverScanner.NameBelongsTo(Path.GetFileName(folder), app);
                Add(new LeftoverItem(LeftoverKind.Folder, folder), preselect: named);
                if (!named)
                    note = AppLocalization.TF(
                        "Let op: de installatiemap ({0}) heeft een andere naam dan het programma en is daarom niet aangevinkt. Kijk eerst wat erin staat — er kan meer in staan dan alleen dit programma.",
                        "Note: the install folder ({0}) is named differently from the program, so it isn't ticked. Check what's in it first — it may hold more than just this program.",
                        folder);
            }
        }

        if (RegistryKeyExists(app.RegistryKeyPath))
            Add(new LeftoverItem(LeftoverKind.RegistryKey, app.RegistryKeyPath), preselect: true);

        // The hidden parts' entries that are still there (a non-MSI one, or
        // one whose uninstaller left it): same program, so ticked too.
        foreach (var member in family?.Related ?? Array.Empty<InstalledApp>())
        {
            if (RegistryKeyExists(member.RegistryKeyPath))
                Add(new LeftoverItem(LeftoverKind.RegistryKey, member.RegistryKeyPath), preselect: true);
        }

        // The Start Menu shortcut, but only when it points into the folder
        // being removed (or at nothing any more) — a shortcut matched by name
        // alone could be another program's.
        var lnk = target.Shortcut?.LnkPath;
        if (!string.IsNullOrWhiteSpace(lnk) && File.Exists(lnk) && lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var shortcutTarget = target.Shortcut!.TargetPath;
            var pointsIntoFolder = folder is not null && skipped is null && IsSameOrInside(shortcutTarget, folder);
            if (pointsIntoFolder || !File.Exists(shortcutTarget))
                Add(new LeftoverItem(LeftoverKind.File, lnk), preselect: true);
        }

        // Scanner results inside the install folder are already covered.
        foreach (var leftover in LeftoverScanner.Scan(app, others))
        {
            if (leftover.Kind == LeftoverKind.Folder && folder is not null && skipped is null && IsSameOrInside(leftover.Path, folder))
                continue;
            Add(leftover, preselect: false);
        }

        // Services, tasks, startup entries, firewall rules, shell extensions,
        // drivers and companion programs. Dead ones (pointing at a file
        // that's gone) are ticked; the rest — and drivers and companion
        // programs always — are left for the user to decide.
        var folders = (family?.Folders ?? Array.Empty<string>()).ToList();
        if (folder is not null && !folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
            folders.Add(folder);
        // Something pointing into the install folder goes along with it when
        // that folder is ticked too.
        var folderTicked = folder is not null && skipped is null && note is null;
        foreach (var found in SystemLeftoverScanner.Scan(app, folders, installed, familyKeys))
        {
            var neverTicked = found.Item.Kind is LeftoverKind.DriverPackage or LeftoverKind.Program;
            Add(found.Item, preselect: !neverTicked && (found.Dead || (folderTicked && found.InFolder)));
        }

        return new Plan(items, preselected, skipped ?? note);

        void Add(LeftoverItem item, bool preselect)
        {
            var existing = items.FirstOrDefault(i => i.Kind == item.Kind
                                                     && string.Equals(i.Path.TrimEnd('\\'), item.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                                                     && string.Equals(i.Name, item.Name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null)
            {
                // Found twice (by name and by an installation trace): ticked if either says so.
                if (preselect)
                    preselected.Add(existing);
                return;
            }
            items.Add(item);
            if (preselect)
                preselected.Add(item);
        }
    }

    /// InstallLocation when set, else the folder of the uninstaller or icon
    /// exe — but never msiexec's or another Windows folder (that's where
    /// an MSI "uninstaller" lives, not the program).
    private static (string? Folder, bool FromInstallLocation) FindInstallFolder(InstalledApp app)
    {
        var candidates = new[]
        {
            (Path: app.InstallLocation?.Trim().Trim('"'), FromInstallLocation: true),
            (Path: Folder(PathHelpers.StripArgs(app.DisplayIcon)), FromInstallLocation: false),
            (Path: Folder(PathHelpers.StripArgs(app.UninstallString)), FromInstallLocation: false),
        };

        foreach (var (candidate, fromInstallLocation) in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
                continue;

            string full;
            try
            {
                full = Path.GetFullPath(candidate).TrimEnd('\\');
            }
            catch
            {
                continue;
            }

            if (IsSameOrInside(full, WindowsFolder))
                continue;
            if (Directory.Exists(full))
                return (full, fromInstallLocation);
        }

        return (null, false);

        static string? Folder(string? exe)
        {
            try
            {
                return string.IsNullOrWhiteSpace(exe) ? null : Path.GetDirectoryName(exe);
            }
            catch
            {
                return null;
            }
        }
    }

    /// Null when the folder is safe to offer, else why not.
    internal static string? CheckInstallFolder(string folder, IReadOnlyCollection<InstalledApp> others)
    {
        // The reason is translated on its own and then put into this sentence.
        string Refuse(string nl, string en) => AppLocalization.TF(
            "De installatiemap ({0}) wordt niet aangeboden: {1}",
            "The install folder ({0}) is not offered: {1}",
            folder, AppLocalization.T(nl, en));

        if (ProtectedPaths.IsProtected(folder))
            return Refuse("dat is een Windows- of systeemmap.", "it's a Windows or system folder.");

        // Shell and data roots: an InstallLocation pointing here (seen with
        // portable apps "installed" into Downloads) would take everything
        // else in it along.
        foreach (var root in SharedRoots.Value)
        {
            if (IsSameOrInside(root, folder))
                return Refuse("die bevat een gedeelde map (zoals Documenten, Downloads of AppData).",
                    "it contains a shared folder (such as Documents, Downloads or AppData).");
        }

        // Library/root folders on any drive (the protected list only knows
        // the system drive's own Program Files).
        if (RootLikeNames.Contains(Path.GetFileName(folder)))
            return Refuse("dat is een verzamelmap voor meerdere programma's.", "it's a folder that holds several programs.");

        if (IsSameOrInside(AppContext.BaseDirectory.TrimEnd('\\'), folder)
            || File.Exists(Path.Combine(folder, "DropUninstaller.exe")))
            return Refuse("Drop Uninstaller zelf staat daarin.", "Drop Uninstaller itself is in it.");

        // Another installed program lives in (or is) this folder: a vendor
        // folder shared by several products, or a wrong InstallLocation.
        foreach (var other in others)
        {
            var otherFolder = other.InstallLocation?.Trim().Trim('"').TrimEnd('\\');
            if (string.IsNullOrWhiteSpace(otherFolder))
                continue;
            if (IsSameOrInside(otherFolder, folder))
                return AppLocalization.TF(
                    "De installatiemap ({0}) wordt niet aangeboden: '{1}' is daar ook geïnstalleerd.",
                    "The install folder ({0}) is not offered: '{1}' is installed there too.",
                    folder, other.DisplayName);
        }

        return null;
    }

    private static readonly HashSet<string> RootLikeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Program Files", "Program Files (x86)", "ProgramData", "Programs", "Games", "GOG Games",
        "SteamLibrary", "steamapps", "common", "Epic Games", "Users", "Windows", "Apps", "Software",
    };

    private static readonly string WindowsFolder =
        Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');

    private static readonly Lazy<string[]> SharedRoots = new(() => new[]
        {
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu,
            Environment.SpecialFolder.CommonDesktopDirectory, Environment.SpecialFolder.CommonDocuments,
        }
        .Select(Environment.GetFolderPath)
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"))
        .Append(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"))
        .Where(p => !string.IsNullOrEmpty(p))
        .Select(p => p.TrimEnd('\\'))
        .ToArray());

    private static bool IsSameOrInside(string path, string folder)
    {
        path = path.Trim().Trim('"').TrimEnd('\\');
        folder = folder.Trim().Trim('"').TrimEnd('\\');
        return path.Equals(folder, StringComparison.OrdinalIgnoreCase)
               || path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }

    private static bool RegistryKeyExists(string path) =>
        !string.IsNullOrWhiteSpace(path)
        && (path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase))
        && DeletionHistory.RegistryKeyExists(path);
}
