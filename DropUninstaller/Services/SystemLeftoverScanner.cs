using System.IO;
using Microsoft.Win32;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// Leftovers outside the program's folders and settings that
/// LeftoverScanner doesn't look at: services and drivers, scheduled tasks,
/// startup entries, firewall rules, shell extensions, driver packages and
/// companion programs (a VPN's separately listed TAP adapter).
///
/// Same caution as LeftoverScanner. Something counts when it points into
/// one of the program's own folders (ProgramFamily.Folders — known even
/// after the uninstaller deleted them), or when its name is the program's
/// and what it points at is gone. Anything that also fits a still-installed
/// program is dropped. Only "dead" items — whose file no longer exists —
/// are ticked; the rest is offered for the user to decide.
public static class SystemLeftoverScanner
{
    /// Dead: what it points at no longer exists (safe to tick). InFolder: it
    /// points into the program's own folders (goes along with a removed
    /// install folder).
    public sealed record SystemLeftover(LeftoverItem Item, bool Dead, bool InFolder);

    public static List<SystemLeftover> Scan(
        InstalledApp app, IReadOnlyCollection<string> folders, IReadOnlyCollection<InstalledApp> installed,
        IReadOnlyCollection<string>? familyKeys = null)
    {
        var result = new List<SystemLeftover>();
        var ctx = new Context(app, folders, installed, familyKeys);

        // Each part on its own: one that fails (no access, COM trouble)
        // must not take the rest down with it.
        void Run(Action<Context, List<SystemLeftover>> part)
        {
            try { part(ctx, result); }
            catch (Exception ex) { ErrorLog.Write(ex, "SystemLeftoverScanner"); }
        }

        Run(ScanServices);
        Run(ScanScheduledTasks);
        Run(ScanStartupEntries);
        Run(ScanFirewallRules);
        Run(ScanShellExtensions);
        Run(ScanCompanionPrograms);
        Run(ScanInstallTraces);

        return result
            .DistinctBy(r => (r.Item.Kind, r.Item.Path.ToLowerInvariant(), r.Item.Name?.ToLowerInvariant()))
            .ToList();
    }

    private sealed class Context
    {
        public InstalledApp App { get; }
        public List<string> Folders { get; }
        public List<InstalledApp> Others { get; }
        public bool NameRuleOn { get; }
        public HashSet<string> FamilyKeys { get; }

        public Context(InstalledApp app, IReadOnlyCollection<string> folders, IReadOnlyCollection<InstalledApp> installed,
            IReadOnlyCollection<string>? familyKeys)
        {
            App = app;
            var keys = new HashSet<string>(familyKeys ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase) { app.RegistryKeyPath };
            Others = installed.Where(a => !keys.Contains(a.RegistryKeyPath)).ToList();
            FamilyKeys = keys;

            // Never a folder another installed program lives in (or that
            // holds one): a shared vendor folder.
            Folders = folders
                .Select(f => f.Trim().Trim('"').TrimEnd('\\'))
                .Where(f => Path.IsPathFullyQualified(f) && ForcedRemoval.CheckInstallFolder(f, Others) is null)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // A second installed copy with the same name uses the same
            // services and tasks: name matching is off then.
            var own = LeftoverScanner.Fold(app.DisplayName);
            NameRuleOn = Others.All(o => LeftoverScanner.Fold(o.DisplayName) != own);
        }

        public bool InFolders(string? path) =>
            !string.IsNullOrWhiteSpace(path) && Folders.Any(f => IsSameOrInside(path, f));

        /// Named after this program, and not after any other installed one.
        public bool NamedMine(string? name) =>
            NameRuleOn && !string.IsNullOrWhiteSpace(name)
            && LeftoverScanner.NameBelongsTo(name, App)
            && !Others.Any(o => LeftoverScanner.NameBelongsTo(name, o));

        public bool InOtherProgram(string? path) =>
            !string.IsNullOrWhiteSpace(path)
            && Others.Any(o => !string.IsNullOrWhiteSpace(o.InstallLocation)
                               && Path.IsPathFullyQualified(o.InstallLocation.Trim().Trim('"'))
                               && IsSameOrInside(path, o.InstallLocation.Trim().Trim('"').TrimEnd('\\')));
    }

    // ---- what a watched installation added ----

    /// Everything the installer added, as recorded by "Track an
    /// installation", that is still there. Ticked, since it was seen being
    /// created — unless it also looks like another installed program's.
    private static void ScanInstallTraces(Context ctx, List<SystemLeftover> result)
    {
        foreach (var trace in InstallMonitor.TracesFor(ctx.App, ctx.FamilyKeys))
        {
            foreach (var traced in trace.Items)
            {
                var item = traced.ToItem();
                if (!LeftoverRemover.Exists(item))
                    continue;

                // Never a folder another installed program lives in.
                if (item.Kind is LeftoverKind.Folder or LeftoverKind.File
                    && ForcedRemoval.CheckInstallFolder(item.Path.TrimEnd('\\'), ctx.Others) is not null)
                    continue;

                var leaf = item.Kind switch
                {
                    LeftoverKind.RegistryValue => item.Name,
                    LeftoverKind.FirewallRule => item.Name,
                    LeftoverKind.Service => item.Path,
                    _ => item.Path.TrimEnd('\\')[(item.Path.TrimEnd('\\').LastIndexOf('\\') + 1)..]
                };
                var elsewhere = (item.Kind is LeftoverKind.Folder or LeftoverKind.File && ctx.InOtherProgram(item.Path))
                                || (!string.IsNullOrWhiteSpace(leaf)
                                    && !LeftoverScanner.NameBelongsTo(leaf, ctx.App)
                                    && ctx.Others.Any(o => LeftoverScanner.NameBelongsTo(leaf, o)));
                result.Add(new(item, !elsewhere, false));
            }
        }
    }

    // ---- services and drivers ----

    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    private static void ScanServices(Context ctx, List<SystemLeftover> result)
    {
        using var services = Registry.LocalMachine.OpenSubKey(ServicesKey);
        if (services is null)
            return;

        foreach (var name in services.GetSubKeyNames())
        {
            using var key = services.OpenSubKey(name);
            if (key?.GetValue("Type") is not int type)
                continue;

            var exe = ServiceExecutable(key.GetValue("ImagePath", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
            if (exe is null || ctx.InOtherProgram(exe))
                continue;

            // Driver display names look like "@oem72.inf,%DeviceDescription%;HotspotShield TAP-Windows Adapter V9".
            var rawDisplay = key.GetValue("DisplayName") as string ?? "";
            var display = rawDisplay.Contains(';') ? rawDisplay[(rawDisplay.LastIndexOf(';') + 1)..] : rawDisplay;
            if (display.StartsWith('@'))
                display = name;

            var exists = File.Exists(exe);
            var inFolder = ctx.InFolders(exe);

            // By name only when what it runs is gone, or it's a driver whose
            // display name is the program's (a .sys lives in System32\drivers,
            // never in the program folder). A Windows file that still exists
            // is never touched by name.
            var isDriver = (type & 0x3) != 0;
            var byName = (ctx.NamedMine(name) || ctx.NamedMine(display))
                         && (!exists || (isDriver && !IsWindowsOwnFile(exe)));
            if (!inFolder && !byName)
                continue;

            result.Add(new(new LeftoverItem(LeftoverKind.Service, name, display), !exists, inFolder));

            // The driver package behind it, if it's still in the driver store.
            var inf = rawDisplay.StartsWith("@oem", StringComparison.OrdinalIgnoreCase) && rawDisplay.Contains(".inf", StringComparison.OrdinalIgnoreCase)
                ? rawDisplay[1..(rawDisplay.IndexOf(".inf", StringComparison.OrdinalIgnoreCase) + 4)]
                : null;
            if (inf is not null && File.Exists(Path.Combine(WindowsFolder, "INF", inf)))
                result.Add(new(new LeftoverItem(LeftoverKind.DriverPackage, inf, display), false, false));
        }
    }

    private static readonly string WindowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    /// "\SystemRoot\System32\drivers\x.sys", "system32\drivers\x.sys",
    /// "%ProgramFiles%\X\svc.exe" -k netsvcs, "C:\X\svc.exe" -> a full path.
    internal static string? ServiceExecutable(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath))
            return null;

        var path = PathHelpers.StripArgs(Environment.ExpandEnvironmentVariables(imagePath.Trim()));
        if (string.IsNullOrWhiteSpace(path))
            return null;

        // Unquoted with arguments: cut after the executable.
        var exeEnd = path.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase);
        if (exeEnd > 0)
            path = path[..(exeEnd + 4)];

        if (path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(WindowsFolder, path[@"\SystemRoot\".Length..]);
        else if (path.StartsWith(@"\??\", StringComparison.Ordinal))
            path = path[4..];
        else if (path.StartsWith(@"system32\", StringComparison.OrdinalIgnoreCase))
            path = Path.Combine(WindowsFolder, path);

        return Path.IsPathFullyQualified(path) ? path : null;
    }

    /// A file Windows itself ships: in the Windows folder and not from a
    /// third-party driver package (those are oemNN.inf / named after a vendor,
    /// which the name rule already checked).
    private static bool IsWindowsOwnFile(string path) =>
        IsSameOrInside(path, WindowsFolder) && !path.Contains(@"\drivers\", StringComparison.OrdinalIgnoreCase);

    // ---- scheduled tasks ----

    private static void ScanScheduledTasks(Context ctx, List<SystemLeftover> result)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
            return;

        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        var pending = new Stack<dynamic>();
        pending.Push(service.GetFolder("\\"));
        var budget = System.Diagnostics.Stopwatch.StartNew();

        while (pending.Count > 0 && budget.Elapsed < TimeSpan.FromSeconds(10))
        {
            var folder = pending.Pop();
            // Windows' own tasks: never.
            if (((string)folder.Path).StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                foreach (var sub in folder.GetFolders(0))
                    pending.Push(sub);
            }
            catch { }

            dynamic tasks;
            try { tasks = folder.GetTasks(1); } // 1 = include hidden
            catch { continue; }

            foreach (var task in tasks)
            {
                try
                {
                    string taskPath = task.Path;
                    string taskName = task.Name;
                    var exes = new List<string>();
                    foreach (var action in task.Definition.Actions)
                    {
                        if ((int)action.Type != 0) // 0 = exec
                            continue;
                        var exe = PathHelpers.StripArgs(Environment.ExpandEnvironmentVariables((string)action.Path ?? ""));
                        if (!string.IsNullOrWhiteSpace(exe))
                            exes.Add(exe);
                    }

                    if (exes.Count == 0 || exes.Any(ctx.InOtherProgram))
                        continue;

                    var allGone = exes.All(e => Path.IsPathFullyQualified(e) && !File.Exists(e));
                    var inFolder = exes.Any(ctx.InFolders);
                    var byName = allGone && (ctx.NamedMine(taskName) || ctx.NamedMine(Path.GetFileNameWithoutExtension(exes[0])));
                    if (inFolder || byName)
                        result.Add(new(new LeftoverItem(LeftoverKind.ScheduledTask, taskPath), allGone, inFolder));
                }
                catch
                {
                    // One unreadable task: skip it.
                }
            }
        }
    }

    // ---- startup entries ----

    private static readonly (RegistryKey Hive, string SubKey, string Display)[] RunKeys =
    {
        (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run"),
        (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"),
        (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
        (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce"),
    };

    /// Where Settings > Apps > Startup keeps its on/off state, by the same value name.
    private static readonly (RegistryKey Hive, string SubKey, string Display)[] StartupApprovedKeys =
    {
        (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"),
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run"),
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32"),
    };

    private static void ScanStartupEntries(Context ctx, List<SystemLeftover> result)
    {
        var found = new List<(string Name, bool Dead, bool InFolder)>();
        foreach (var (hive, subKey, display) in RunKeys)
        {
            using var key = hive.OpenSubKey(subKey);
            if (key is null)
                continue;

            foreach (var valueName in key.GetValueNames())
            {
                if (string.IsNullOrEmpty(valueName))
                    continue;
                var exe = PathHelpers.StripArgs(Environment.ExpandEnvironmentVariables(key.GetValue(valueName) as string ?? ""));
                if (string.IsNullOrWhiteSpace(exe) || ctx.InOtherProgram(exe))
                    continue;

                var dead = Path.IsPathFullyQualified(exe) && !File.Exists(exe);
                if (!ctx.InFolders(exe) && !(dead && ctx.NamedMine(valueName)))
                    continue;

                var inFolder = ctx.InFolders(exe);
                result.Add(new(new LeftoverItem(LeftoverKind.RegistryValue, display, valueName), dead, inFolder));
                found.Add((valueName, dead, inFolder));
            }
        }

        foreach (var (hive, subKey, display) in StartupApprovedKeys)
        {
            using var key = hive.OpenSubKey(subKey);
            if (key is null)
                continue;
            foreach (var valueName in key.GetValueNames())
            {
                var match = found.FirstOrDefault(f => string.Equals(f.Name, valueName, StringComparison.OrdinalIgnoreCase));
                if (match.Name is not null)
                    result.Add(new(new LeftoverItem(LeftoverKind.RegistryValue, display, valueName), match.Dead, match.InFolder));
            }
        }
    }

    // ---- firewall rules ----

    internal const string FirewallRulesKey = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\FirewallRules";

    private static void ScanFirewallRules(Context ctx, List<SystemLeftover> result)
    {
        if (ctx.Folders.Count == 0)
            return;

        using var key = Registry.LocalMachine.OpenSubKey(FirewallRulesKey);
        if (key is null)
            return;

        foreach (var id in key.GetValueNames())
        {
            if (key.GetValue(id) is not string rule)
                continue;

            var app = RuleField(rule, "App");
            if (app is null)
                continue;
            app = Environment.ExpandEnvironmentVariables(app);
            if (!ctx.InFolders(app))
                continue;

            var name = RuleField(rule, "Name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@'))
                name = app;
            var dir = RuleField(rule, "Dir");
            if (!string.IsNullOrWhiteSpace(dir))
                name += $" ({dir})";

            result.Add(new(new LeftoverItem(LeftoverKind.FirewallRule, id, name), !File.Exists(app), true));
        }
    }

    /// "v2.30|Action=Allow|Active=TRUE|Dir=In|App=C:\x.exe|Name=X|" -> field.
    private static string? RuleField(string rule, string field)
    {
        foreach (var part in rule.Split('|'))
        {
            if (part.StartsWith(field + "=", StringComparison.OrdinalIgnoreCase))
                return part[(field.Length + 1)..];
        }
        return null;
    }

    // ---- shell extensions ----

    private static readonly (RegistryKey Hive, string Classes, string Display)[] ClassRoots =
    {
        (Registry.CurrentUser, @"Software\Classes", @"HKEY_CURRENT_USER\Software\Classes"),
        (Registry.LocalMachine, @"SOFTWARE\Classes", @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes"),
        (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Classes", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Classes"),
    };

    private static readonly string[] ShellExParents = { "*", "Directory", @"Directory\Background", "Folder", "AllFilesystemObjects", "Drive" };
    private static readonly string[] ShellExKinds = { "ContextMenuHandlers", "PropertySheetHandlers", "DragDropHandlers", "CopyHookHandlers" };

    /// COM classes (context-menu handlers, icon overlays, ...) whose DLL or
    /// EXE is in the program's folder, and the handler entries that load them.
    private static void ScanShellExtensions(Context ctx, List<SystemLeftover> result)
    {
        if (ctx.Folders.Count == 0)
            return;

        var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase); // clsid -> dead
        var clsidKeys = new List<(string Clsid, string Path)>();
        foreach (var (hive, classes, display) in ClassRoots)
        {
            using var clsidRoot = hive.OpenSubKey(classes + @"\CLSID");
            if (clsidRoot is null)
                continue;

            foreach (var clsid in clsidRoot.GetSubKeyNames())
            {
                string? server = null;
                foreach (var serverKind in new[] { "InprocServer32", "LocalServer32" })
                {
                    using var serverKey = clsidRoot.OpenSubKey($@"{clsid}\{serverKind}");
                    server = PathHelpers.StripArgs(Environment.ExpandEnvironmentVariables(serverKey?.GetValue(null) as string ?? ""));
                    if (!string.IsNullOrWhiteSpace(server))
                        break;
                }

                if (!ctx.InFolders(server))
                    continue;

                // Only listed once a shell handler is seen to load it (below):
                // a program like Java registers thousands of plain COM classes.
                found[clsid] = !File.Exists(server);
                clsidKeys.Add((clsid, $@"{display}\CLSID\{clsid}"));
            }
        }

        if (found.Count == 0)
            return;

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (hive, classes, display) in ClassRoots)
        {
            foreach (var parent in ShellExParents)
            foreach (var kind in ShellExKinds)
                AddHandlers(hive, $@"{classes}\{parent}\shellex\{kind}", $@"{display}\{parent}\shellex\{kind}");
        }

        AddHandlers(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ShellIconOverlayIdentifiers");

        foreach (var (clsid, path) in clsidKeys)
        {
            if (used.Contains(clsid))
                result.Add(new(new LeftoverItem(LeftoverKind.RegistryKey, path), found[clsid], true));
        }

        void AddHandlers(RegistryKey hive, string subKey, string display)
        {
            using var key = hive.OpenSubKey(subKey);
            if (key is null)
                return;
            foreach (var handler in key.GetSubKeyNames())
            {
                using var handlerKey = key.OpenSubKey(handler);
                var clsid = (handlerKey?.GetValue(null) as string)?.Trim();
                var match = clsid is not null && found.ContainsKey(clsid) ? clsid : found.ContainsKey(handler) ? handler : null;
                if (match is null)
                    continue;
                used.Add(match);
                result.Add(new(new LeftoverItem(LeftoverKind.RegistryKey, $@"{display}\{handler}"), found[match], true));
            }
        }
    }

    // ---- companion programs ----

    /// Separately listed programs installed along with this one: same
    /// publisher and a name that is this one's plus a word ("HotspotShield
    /// TAP-Windows" for "Hotspot Shield"). Not a sequel ("Black Ops II" for
    /// "Black Ops", "BlueStacks X"), and not for short names ("Python" →
    /// the Python Launcher every version shares). Never ticked: removing
    /// one runs its own uninstaller.
    private static void ScanCompanionPrograms(Context ctx, List<SystemLeftover> result)
    {
        var name = LeftoverScanner.Fold(StripVersion(ctx.App.DisplayName));
        var publisher = LeftoverScanner.Fold(ctx.App.Publisher ?? "");
        if (name.Length < 8 || publisher.Length < 3)
            return;

        foreach (var other in ctx.Others)
        {
            if (other.IsSystemComponent || other.IsAppx || UninstallLauncher.Candidates(other).Count == 0)
                continue;
            if (LeftoverScanner.Fold(other.Publisher ?? "") != publisher)
                continue;

            var remainder = AfterFoldedPrefix(StripVersion(other.DisplayName), name);
            if (remainder is null || remainder.Length == 0 || char.IsLetterOrDigit(remainder[0]))
                continue; // not a prefix, or no word boundary after it
            var firstWord = System.Text.RegularExpressions.Regex.Match(remainder, @"[A-Za-z0-9]+").Value;
            if (firstWord.Length == 0 || System.Text.RegularExpressions.Regex.IsMatch(firstWord, @"^([IVXivx]+|\d+|x64|x86|amd64|arm64)$"))
                continue;

            result.Add(new(new LeftoverItem(LeftoverKind.Program, other.RegistryKeyPath, other.DisplayName), false, false));
        }
    }

    /// The rest of `text` after its letters and digits spelled out
    /// `foldedPrefix`; null when they don't.
    private static string? AfterFoldedPrefix(string text, string foldedPrefix)
    {
        var matched = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(text[i]))
                continue;
            if (char.ToLowerInvariant(text[i]) != foldedPrefix[matched])
                return null;
            if (++matched == foldedPrefix.Length)
                return text[(i + 1)..];
        }
        return null;
    }

    private static string StripVersion(string displayName) =>
        System.Text.RegularExpressions.Regex.Replace(displayName, @"\b\d+(\.\d+)+\b|\([^)]*\)", " ");

    private static bool IsSameOrInside(string path, string folder)
    {
        path = path.Trim().Trim('"').TrimEnd('\\');
        folder = folder.Trim().Trim('"').TrimEnd('\\');
        return path.Equals(folder, StringComparison.OrdinalIgnoreCase)
               || path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
