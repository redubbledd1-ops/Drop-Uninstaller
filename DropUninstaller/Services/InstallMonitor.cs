using System.IO;
using System.Text.Json;
using DropUninstaller.Models;
using Microsoft.Win32;

namespace DropUninstaller.Services;

/// What one watched installation added, saved per program.
public sealed class InstallTrace
{
    public List<string> Apps { get; set; } = new();
    public List<string> RegistryKeys { get; set; } = new();
    public DateTime TimeUtc { get; set; }
    public List<TraceItem> Items { get; set; } = new();

    public sealed class TraceItem
    {
        public LeftoverKind Kind { get; set; }
        public string Path { get; set; } = "";
        public string? Name { get; set; }
        public LeftoverItem ToItem() => new(Kind, Path, Name);
    }
}

/// "Track an installation": a snapshot of the places installers write to,
/// taken before and after, and the difference saved for the program that
/// appeared. Uninstalling it later then knows exactly what its installer
/// added, instead of guessing by name and folder.
///
/// Each place is looked at only one or two levels deep, and only the
/// shallowest new item is kept (a new "Program Files\Vendor" covers
/// everything in it). Something else that happened to write during the
/// installation can end up in it too, which is why the result is shown,
/// and why at uninstall time anything that belongs to another installed
/// program is left unticked.
public static class InstallMonitor
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "install-traces");

    private static string PendingFile => Path.Combine(Folder, "pending-snapshot.json");

    public static bool IsTracking => File.Exists(PendingFile);

    // ---- snapshot ----

    /// Every entry: a LeftoverItem's kind, path and name, keyed by
    /// "kind|path|name" in lower case.
    private sealed class Snapshot
    {
        public DateTime TimeUtc { get; set; }
        public Dictionary<string, InstallTrace.TraceItem> Items { get; set; } = new();
        public List<string> UninstallKeys { get; set; } = new();
    }

    public static void Start()
    {
        var snapshot = Take();
        Directory.CreateDirectory(Folder);
        File.WriteAllText(PendingFile, JsonSerializer.Serialize(snapshot));
    }

    public static void Cancel()
    {
        try { File.Delete(PendingFile); } catch { }
    }

    /// Compares with the snapshot from Start. Returns the new programs and
    /// what was added; saves it when at least one program appeared.
    public static InstallTrace Finish()
    {
        var before = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(PendingFile))
                     ?? throw new InvalidDataException("Snapshot unreadable.");
        var after = Take();

        var added = after.Items.Where(kv => !before.Items.ContainsKey(kv.Key)).Select(kv => kv.Value).ToList();

        // Only the shallowest: drop a folder or key whose parent is new too.
        var newContainers = added
            .Where(i => i.Kind is LeftoverKind.Folder or LeftoverKind.RegistryKey)
            .Select(i => i.Path.TrimEnd('\\') + "\\")
            .ToList();
        added = added
            .Where(i => i.Kind is not (LeftoverKind.Folder or LeftoverKind.File or LeftoverKind.RegistryKey)
                        || !newContainers.Any(c => i.Path.StartsWith(c, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var beforeKeys = new HashSet<string>(before.UninstallKeys, StringComparer.OrdinalIgnoreCase);
        var newApps = new RegistryUninstallScanner().ScanAll()
            .Where(a => !beforeKeys.Contains(a.RegistryKeyPath))
            .ToList();

        // The program's own entries in the programs list aren't leftovers:
        // its uninstaller removes them (a forced removal handles them itself).
        var appKeys = newApps.Select(a => a.RegistryKeyPath).ToList();
        added = added
            .Where(i => i.Kind != LeftoverKind.RegistryKey
                        || !appKeys.Any(k => string.Equals(i.Path, k, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var trace = new InstallTrace
        {
            Apps = newApps.Where(a => !a.IsSystemComponent).Select(a => a.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            RegistryKeys = appKeys,
            TimeUtc = DateTime.UtcNow,
            Items = added
        };
        if (trace.Apps.Count == 0)
            trace.Apps = newApps.Select(a => a.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (trace.Apps.Count > 0)
            Save(trace);
        Cancel();
        return trace;
    }

    private static Snapshot Take()
    {
        var snapshot = new Snapshot { TimeUtc = DateTime.UtcNow };
        void Add(LeftoverKind kind, string path, string? name = null)
        {
            var key = $"{kind}|{path}|{name}".ToLowerInvariant();
            snapshot.Items.TryAdd(key, new InstallTrace.TraceItem { Kind = kind, Path = path, Name = name });
        }

        void Part(Action part)
        {
            try { part(); }
            catch (Exception ex) { ErrorLog.Write(ex, "InstallMonitor"); }
        }

        Part(() => Folders(Add));
        Part(() => RegistryKeys(Add));
        Part(() => Services(Add));
        Part(() => StartupEntries(Add));
        Part(() => FirewallRules(Add));
        Part(() => ScheduledTasks(Add));
        Part(() => snapshot.UninstallKeys = new RegistryUninstallScanner().ScanAll().Select(a => a.RegistryKeyPath).ToList());
        return snapshot;
    }

    private static string Special(Environment.SpecialFolder f) => Environment.GetFolderPath(f);

    /// Folders installers write to: two levels deep, except the ones
    /// Windows itself keeps busy.
    private static void Folders(Action<LeftoverKind, string, string?> add)
    {
        var roots = new[]
        {
            Special(Environment.SpecialFolder.ProgramFiles),
            Special(Environment.SpecialFolder.ProgramFilesX86),
            Special(Environment.SpecialFolder.CommonProgramFiles),
            Special(Environment.SpecialFolder.CommonProgramFilesX86),
            Special(Environment.SpecialFolder.CommonApplicationData),
            Special(Environment.SpecialFolder.ApplicationData),
            Special(Environment.SpecialFolder.LocalApplicationData),
            Special(Environment.SpecialFolder.Programs),
            Special(Environment.SpecialFolder.CommonPrograms),
        };
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Temp", "Packages", "WindowsApps", "CrashDumps", "D3DSCache", "Windows Defender",
            "Windows Defender Advanced Threat Protection", "ModifiableWindowsApps", "Comms", "ConnectedDevicesPlatform",
            "DropUninstaller", "Drop Uninstaller"
        };

        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var dir in SafeDirs(root))
            {
                if (skip.Contains(Path.GetFileName(dir)))
                    continue;
                add(LeftoverKind.Folder, dir, null);
                foreach (var sub in SafeDirs(dir))
                    add(LeftoverKind.Folder, sub, null);
                foreach (var lnk in SafeFiles(dir, "*.lnk"))
                    add(LeftoverKind.File, lnk, null);
            }
            foreach (var lnk in SafeFiles(root, "*.lnk"))
                add(LeftoverKind.File, lnk, null);
        }

        foreach (var desktop in new[] { Special(Environment.SpecialFolder.DesktopDirectory), Special(Environment.SpecialFolder.CommonDesktopDirectory) })
            if (!string.IsNullOrEmpty(desktop) && Directory.Exists(desktop))
                foreach (var lnk in SafeFiles(desktop, "*.lnk"))
                    add(LeftoverKind.File, lnk, null);
    }

    private static IEnumerable<string> SafeDirs(string path)
    {
        try { return Directory.GetDirectories(path); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeFiles(string path, string pattern)
    {
        try { return Directory.GetFiles(path, pattern); }
        catch { return Array.Empty<string>(); }
    }

    /// Software keys, two levels deep (Vendor and Vendor\Product).
    private static void RegistryKeys(Action<LeftoverKind, string, string?> add)
    {
        var roots = new[]
        {
            (Registry.CurrentUser, "Software", @"HKEY_CURRENT_USER\Software"),
            (Registry.LocalMachine, "SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node"),
        };
        var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft", "Classes", "Policies", "WOW6432Node", "Wow6432Node", "RegisteredApplications", "Windows",
            "DropUninstaller"
        };

        foreach (var (hive, subKey, display) in roots)
        {
            using var root = hive.OpenSubKey(subKey);
            if (root is null)
                continue;
            foreach (var name in root.GetSubKeyNames())
            {
                if (skip.Contains(name))
                    continue;
                add(LeftoverKind.RegistryKey, $@"{display}\{name}", null);
                try
                {
                    using var child = root.OpenSubKey(name);
                    foreach (var grandchild in child?.GetSubKeyNames() ?? Array.Empty<string>())
                        add(LeftoverKind.RegistryKey, $@"{display}\{name}\{grandchild}", null);
                }
                catch { }
            }
        }
    }

    private static void Services(Action<LeftoverKind, string, string?> add)
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null)
            return;
        foreach (var name in services.GetSubKeyNames())
        {
            using var key = services.OpenSubKey(name);
            if (key?.GetValue("Type") is not int)
                continue;
            var display = key.GetValue("DisplayName") as string ?? name;
            if (display.Contains(';'))
                display = display[(display.LastIndexOf(';') + 1)..];
            if (display.StartsWith('@'))
                display = name;
            add(LeftoverKind.Service, name, display);
        }
    }

    private static void StartupEntries(Action<LeftoverKind, string, string?> add)
    {
        var keys = new[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run"),
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\RunOnce"),
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"),
        };
        foreach (var (hive, subKey, display) in keys)
        {
            using var key = hive.OpenSubKey(subKey);
            foreach (var value in key?.GetValueNames() ?? Array.Empty<string>())
                if (!string.IsNullOrEmpty(value))
                    add(LeftoverKind.RegistryValue, display, value);
        }
    }

    private static void FirewallRules(Action<LeftoverKind, string, string?> add)
    {
        using var key = Registry.LocalMachine.OpenSubKey(SystemLeftoverScanner.FirewallRulesKey);
        if (key is null)
            return;
        foreach (var id in key.GetValueNames())
        {
            if (key.GetValue(id) is not string rule)
                continue;
            string? Field(string f) => rule.Split('|').FirstOrDefault(p => p.StartsWith(f + "=", StringComparison.OrdinalIgnoreCase))?[(f.Length + 1)..];
            var name = Field("Name");
            if (string.IsNullOrWhiteSpace(name) || name.StartsWith('@'))
                name = Field("App") ?? id;
            var dir = Field("Dir");
            if (!string.IsNullOrWhiteSpace(dir))
                name += $" ({dir})";
            add(LeftoverKind.FirewallRule, id, name);
        }
    }

    private static void ScheduledTasks(Action<LeftoverKind, string, string?> add)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service");
        if (type is null)
            return;
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        var pending = new Stack<dynamic>();
        pending.Push(service.GetFolder("\\"));
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (pending.Count > 0 && DateTime.UtcNow < deadline)
        {
            var folder = pending.Pop();
            string folderPath = folder.Path;
            if (folderPath.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                foreach (var sub in folder.GetFolders(0))
                    pending.Push(sub);
            }
            catch { }
            try
            {
                foreach (var task in folder.GetTasks(1))
                    add(LeftoverKind.ScheduledTask, (string)task.Path, null);
            }
            catch { }
        }
    }

    // ---- saved traces ----

    private static void Save(InstallTrace trace)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var safe = string.Concat(trace.Apps[0].Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            var file = Path.Combine(Folder, $"{DateTime.Now:yyyyMMdd-HHmmss}_{safe}.json");
            File.WriteAllText(file, JsonSerializer.Serialize(trace, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "InstallMonitor.Save");
        }
    }

    /// Every saved trace of this program (by its registry key, or by name).
    public static List<InstallTrace> TracesFor(InstalledApp app, IEnumerable<string>? familyKeys = null)
    {
        var keys = new HashSet<string>(familyKeys ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase) { app.RegistryKeyPath };
        var name = LeftoverScanner.Fold(app.DisplayName);
        var result = new List<InstallTrace>();
        try
        {
            if (!Directory.Exists(Folder))
                return result;
            foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
            {
                if (string.Equals(file, PendingFile, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    var trace = JsonSerializer.Deserialize<InstallTrace>(File.ReadAllText(file));
                    if (trace is not null && (trace.RegistryKeys.Any(keys.Contains)
                                              || trace.Apps.Any(a => LeftoverScanner.Fold(a) == name)))
                        result.Add(trace);
                }
                catch { }
            }
        }
        catch { }
        return result;
    }
}
