using System.IO;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// Finds AppData/ProgramData folders and HKCU/HKLM\Software registry keys an
/// app's own uninstaller left behind (settings, caches, licences).
///
/// Deliberately conservative — missing a real leftover is acceptable,
/// offering the wrong thing for deletion is not:
/// - Only direct children of each root are looked at, plus one level
///   inside a folder/key named after the app's publisher ("Vendor\App").
///   Never a deep recursive walk.
/// - A name matches when, folded to lowercase letters+digits, it equals the
///   app's folded name, or starts with it (the app's own "...Updater",
///   "...Cache" siblings). Never the other way round: a folder whose name
///   is a *shorter* prefix of the app's name belongs to a related product
///   (uninstalling "Steam Link" must not offer "Steam").
/// - Shared vendor/system folders (Microsoft, Google, ...) are never a
///   match target themselves, only a place to look one level inside.
/// - Anything that also matches another still-installed app, or overlaps
///   with a still-installed app's install folder, is dropped: two installed
///   versions of the same program (common: two 7-Zips, two Pythons) share
///   their settings folder, and uninstalling one must not offer it.
public static class LeftoverScanner
{
    private static readonly HashSet<string> NeverOwnMatch = new(StringComparer.Ordinal)
    {
        "microsoft", "google", "adobe", "mozilla", "apple", "intel", "amd", "nvidia", "realtek",
        "commonfiles", "classes", "wow6432node", "packages", "systemapps", "windows", "temp",
        "programdata", "public", "default", "defaultuser0", "allusers", "policies", "clients",
        "registeredapplications", "connecteddevicesplatform", "programs", "crashdumps",
        "dropuninstaller"
    };

    private static readonly Regex LegalSuffix = new(
        @"\b(inc|incorporated|corp|corporation|ltd|limited|llc|gmbh|bv|sa|ag|co|plc|srl|sro|ab|oy|kk|company)\b\.?",
        RegexOptions.IgnoreCase);

    /// Below this, a folded name is too short to mean anything specific.
    private const int MinFoldedLength = 4;

    /// The app name must be at least this long before a longer candidate
    /// that merely *starts with* it is accepted ("Discord" → "DiscordPTB"
    /// would be a different product; an 8+ char name is specific enough).
    private const int MinPrefixMatchLength = 8;

    public static List<LeftoverItem> Scan(InstalledApp removed, IReadOnlyCollection<InstalledApp> stillInstalled)
    {
        var target = AppNames.For(removed.DisplayName, removed.Publisher);
        if (target.Name.Length < MinFoldedLength)
            return new List<LeftoverItem>();

        // Another installed copy with the same name (a second version, the
        // x86 and x64 build) still uses the same folders — nothing is a
        // leftover then.
        var others = stillInstalled
            .Where(a => !string.Equals(a.RegistryKeyPath, removed.RegistryKeyPath, StringComparison.OrdinalIgnoreCase))
            .Select(a => (Names: AppNames.For(a.DisplayName, a.Publisher), a.InstallLocation))
            .ToList();
        if (others.Any(o => o.Names.Name == target.Name))
            return new List<LeftoverItem>();

        // Part of a product family still installed ("BlueStacks" removed,
        // "BlueStacks X" and "BlueStacks Services" still there): a folder
        // like "BlueStacks_nxt" could belong to any of them, so only exact
        // name matches are trusted then.
        if (others.Any(o => o.Names.Name.StartsWith(target.Name, StringComparison.Ordinal)))
            target = target with { AllowPrefix = false };

        var candidates = ScanFolders(target).Concat(ScanRegistry(target));

        return candidates
            .Where(c => !others.Any(o => OwnedBy(c, o.Names, o.InstallLocation)))
            .DistinctBy(c => c.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// Shortcuts (.lnk) the app's own uninstaller left on the desktop, in
    /// the Start menu or pinned to the taskbar. A shortcut counts when it
    /// points into the removed app's install folder, or when its target is
    /// gone and its name is the app's name. Broken ones come back as
    /// Broken = true (safe to preselect: they can't open anything anymore);
    /// ones whose target still exists inside the old install folder are
    /// offered unticked. Shortcuts without a file target (Store apps, URLs)
    /// are never touched. extraShortcuts: .lnk files the user dropped onto
    /// the app to start this uninstall, wherever they are.
    public static List<(LeftoverItem Item, bool Broken)> ScanShortcuts(
        InstalledApp removed, IReadOnlyCollection<InstalledApp> stillInstalled, IEnumerable<string> extraShortcuts)
    {
        var result = new List<(LeftoverItem, bool)>();
        var target = AppNames.For(removed.DisplayName, removed.Publisher);

        var others = stillInstalled
            .Where(a => !string.Equals(a.RegistryKeyPath, removed.RegistryKeyPath, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var otherNames = others.Select(a => AppNames.For(a.DisplayName, a.Publisher)).ToList();
        var otherFolders = others
            .Select(a => a.InstallLocation)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => TrimPath(l!))
            .ToList();

        // The install folder only counts when it really is this app's own:
        // not a shared root like Program Files, and not overlapping a
        // still-installed app's folder (two versions in one place).
        string? installFolder = null;
        if (!string.IsNullOrWhiteSpace(removed.InstallLocation))
        {
            var folder = TrimPath(removed.InstallLocation);
            if (Path.IsPathFullyQualified(folder) &&
                !ProtectedPaths.IsProtected(folder) &&
                !otherFolders.Any(o => IsSameOrInside(o, folder) || IsSameOrInside(folder, o)))
                installFolder = folder;
        }

        // Name matching is off when another installed copy carries the same
        // name, or the name is too short to mean anything specific.
        var nameRuleOn = target.Name.Length >= MinFoldedLength && otherNames.All(o => o.Name != target.Name);

        // A safety net, not the normal case (a few hundred shortcuts take
        // well under a second): whatever was found when it runs out is
        // still offered, the rest is left alone.
        var budget = System.Diagnostics.Stopwatch.StartNew();

        var resolver = new ShortcutResolver();
        foreach (var lnk in extraShortcuts.Concat(ShortcutCandidates()).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (budget.Elapsed > ShortcutScanBudget)
                break;

            string targetPath;
            try
            {
                if (!File.Exists(lnk))
                    continue;
                targetPath = resolver.ResolveTargetPath(lnk);
            }
            catch
            {
                continue;
            }

            // Network paths and drives that aren't connected right now say
            // nothing about whether the shortcut still works.
            if (string.IsNullOrWhiteSpace(targetPath) || !resolver.IsOnAvailableLocalDrive(targetPath))
                continue;

            var broken = !File.Exists(targetPath) && !Directory.Exists(targetPath);
            var inFolder = installFolder is not null && IsSameOrInside(TrimPath(targetPath), installFolder);

            var lnkName = Path.GetFileNameWithoutExtension(lnk);
            var byName = broken && nameRuleOn &&
                         MatchesTop(lnkName, target) &&
                         !otherNames.Any(o => MatchesTop(lnkName, o));

            if (inFolder || byName)
                result.Add((new LeftoverItem(LeftoverKind.File, lnk), broken));
        }

        return result;
    }

    private static readonly TimeSpan ShortcutScanBudget = TimeSpan.FromSeconds(10);

    private static IEnumerable<string> ShortcutCandidates()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var roots = new (string Folder, bool Recursive)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), true),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true),
            (Environment.GetFolderPath(Environment.SpecialFolder.Startup), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), false),
            (Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar"), false),
            (Path.Combine(appData, "Microsoft", "Internet Explorer", "Quick Launch"), false),
        };

        foreach (var (folder, recursive) in roots)
        {
            if (string.IsNullOrEmpty(folder))
                continue;

            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.lnk",
                    recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly).ToList();
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
                yield return file;
        }
    }

    private static bool OwnedBy(LeftoverItem candidate, AppNames other, string? otherInstallLocation)
    {
        var leafName = candidate.Path[(candidate.Path.LastIndexOf('\\') + 1)..];
        if (MatchesTop(leafName, other) || MatchesInsideVendor(leafName, other))
            return true;

        if (candidate.Kind != LeftoverKind.Folder || string.IsNullOrWhiteSpace(otherInstallLocation))
            return false;

        var a = TrimPath(candidate.Path);
        var b = TrimPath(otherInstallLocation);
        return IsSameOrInside(a, b) || IsSameOrInside(b, a);
    }

    private static string TrimPath(string path) => path.Trim().Trim('"').TrimEnd('\\');

    private static bool IsSameOrInside(string path, string folder) =>
        path.Equals(folder, StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<LeftoverItem> ScanFolders(AppNames target)
    {
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppData", "LocalLow"),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Path.GetTempPath().TrimEnd('\\'),
        };

        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var child in SafeDirectories(root))
            {
                var name = Path.GetFileName(child);
                if (MatchesTop(name, target))
                {
                    yield return new LeftoverItem(LeftoverKind.Folder, child);
                    continue;
                }

                if (!IsVendor(name, target))
                    continue;

                foreach (var grandchild in SafeDirectories(child))
                {
                    if (MatchesInsideVendor(Path.GetFileName(grandchild), target))
                        yield return new LeftoverItem(LeftoverKind.Folder, grandchild);
                }
            }
        }
    }

    private static IEnumerable<LeftoverItem> ScanRegistry(AppNames target)
    {
        var roots = new (RegistryKey Hive, string SubKey, string Display)[]
        {
            (Registry.CurrentUser, "Software", @"HKEY_CURRENT_USER\Software"),
            (Registry.LocalMachine, "SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node"),
        };

        foreach (var (hive, subKey, display) in roots)
        {
            foreach (var name in SafeSubKeyNames(hive, subKey))
            {
                if (MatchesTop(name, target))
                {
                    yield return new LeftoverItem(LeftoverKind.RegistryKey, $@"{display}\{name}");
                    continue;
                }

                if (!IsVendor(name, target))
                    continue;

                foreach (var grandchild in SafeSubKeyNames(hive, $@"{subKey}\{name}"))
                {
                    if (MatchesInsideVendor(grandchild, target))
                        yield return new LeftoverItem(LeftoverKind.RegistryKey, $@"{display}\{name}\{grandchild}");
                }
            }
        }
    }

    /// A direct child of a root (AppData\Roaming\X, HKCU\Software\X).
    /// Whether a folder name is recognisably this app's own (same rules as
    /// for leftovers, so a vendor folder like "Epic Games" for "Epic Games
    /// Launcher" is not).
    internal static bool NameBelongsTo(string folderName, InstalledApp app)
    {
        var names = AppNames.For(app.DisplayName, app.Publisher);
        return names.Name.Length >= MinFoldedLength && (MatchesTop(folderName, names) || MatchesInsideVendor(folderName, names));
    }

    private static bool MatchesTop(string candidateName, AppNames target)
    {
        var candidate = Fold(candidateName);
        if (candidate.Length < MinFoldedLength || NeverOwnMatch.Contains(candidate))
            return false;

        return candidate == target.Name ||
               (target.AllowPrefix &&
                target.Name.Length >= MinPrefixMatchLength &&
                candidate.StartsWith(target.Name, StringComparison.Ordinal));
    }

    /// A child of the publisher's own folder/key. Inside "Microsoft\" the app
    /// "Microsoft Teams" is usually just "Teams", so the name without the
    /// publisher prefix also counts — but only as an exact match, since a
    /// short name is only specific *within* that vendor's folder.
    private static bool MatchesInsideVendor(string candidateName, AppNames target)
    {
        if (MatchesTop(candidateName, target))
            return true;

        var candidate = Fold(candidateName);
        return target.NameWithoutVendor is { Length: >= MinFoldedLength } shortName &&
               candidate == shortName &&
               !NeverOwnMatch.Contains(candidate);
    }

    private static bool IsVendor(string candidateName, AppNames target) =>
        target.Vendor is { Length: >= MinFoldedLength } vendor && Fold(candidateName) == vendor;

    private static IEnumerable<string> SafeDirectories(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string[] SafeSubKeyNames(RegistryKey hive, string subKey)
    {
        try
        {
            using var key = hive.OpenSubKey(subKey);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    internal static string Fold(string name) =>
        Regex.Replace(name, "[^a-zA-Z0-9]", "").ToLowerInvariant();

    private sealed record AppNames(string Name, string? Vendor, string? NameWithoutVendor, bool AllowPrefix = true)
    {
        public static AppNames For(string displayName, string? publisher)
        {
            var name = Fold(StripNoise(displayName));

            string? vendor = null;
            if (!string.IsNullOrWhiteSpace(publisher))
            {
                var v = Fold(LegalSuffix.Replace(publisher, ""));
                if (v.Length > 0)
                    vendor = v;
            }

            string? withoutVendor = null;
            if (vendor is not null && name.StartsWith(vendor, StringComparison.Ordinal) && name.Length > vendor.Length)
                withoutVendor = name[vendor.Length..];

            return new AppNames(name, vendor, withoutVendor);
        }

        // "7-Zip 22.01 (x64)", "ClipKit version 1.0.0", "Downloader versie
        // 2.4.0", "Python 3.12.6 (64-bit)": the version number and bitness
        // tag aren't part of the folder name the app writes its data to.
        private static string StripNoise(string displayName)
        {
            var s = Regex.Replace(displayName, @"\([^)]*\)", " ");
            s = Regex.Replace(s, @"\b(version|versie|v)\s*\d+(\.\d+)*\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\b\d+(\.\d+)+\b", " ");
            s = Regex.Replace(s, @"\b(x64|x86|amd64|arm64|64-bit|32-bit|64bit|32bit)\b", " ", RegexOptions.IgnoreCase);
            return s;
        }
    }
}
