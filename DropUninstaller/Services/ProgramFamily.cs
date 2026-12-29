using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// A Windows service whose executable lives in one of a program's folders.
public sealed record ProgramService(string Name, string DisplayName, bool Running);

/// What of a program is still really there: its processes, its services
/// and the Windows Installer products it consists of. Used to tell "the
/// uninstall entry is gone" apart from "the program is gone" — removing only
/// the entry of a program that's still installed just hides it from
/// Windows.
public sealed class ProgramLiveState : IDisposable
{
    public required List<Process> Processes { get; init; }
    public required List<ProgramService> Services { get; init; }
    public required List<InstalledApp> RegisteredMsiProducts { get; init; }

    public bool HasRunning => Processes.Count > 0 || Services.Any(s => s.Running);
    public bool IsAlive => HasRunning || RegisteredMsiProducts.Count > 0;

    public void Dispose()
    {
        foreach (var process in Processes)
            process.Dispose();
    }
}

/// One program as Windows really has it installed: the entry the user sees
/// plus the hidden parts that belong to it. A WiX/Burn bundle (Hotspot
/// Shield, many VPNs and drivers) shows one entry in Settings > Apps, while
/// the MSI products it installed — which hold the real install folder — are
/// hidden (SystemComponent=1) under the same name.
public sealed class ProgramFamily
{
    public required InstalledApp Main { get; init; }

    /// Hidden entries that belong to Main (same name).
    public required IReadOnlyList<InstalledApp> Related { get; init; }

    /// The program's own folders: Main's install folder and those of the
    /// related entries — never an installer cache or a shared root.
    public required IReadOnlyList<string> Folders { get; init; }

    public IEnumerable<InstalledApp> All => Related.Prepend(Main);

    public static ProgramFamily Build(InstalledApp app, IReadOnlyCollection<InstalledApp> installed)
    {
        var related = installed
            .Where(other => !other.IsAppx
                            && other.IsSystemComponent
                            && !string.Equals(other.RegistryKeyPath, app.RegistryKeyPath, StringComparison.OrdinalIgnoreCase)
                            && BelongsTo(other, app))
            .ToList();

        var folders = new List<string>();
        foreach (var member in related.Prepend(app))
        {
            var folder = OriginalFolder(member);
            // "MsiExec.exe /X{GUID}" has no folder at all: only full paths.
            if (folder is null || !Path.IsPathFullyQualified(folder) || IsInstallerCache(folder)
                || !RunningProcessChecker.IsAppOwnFolder(folder))
                continue;
            if (!folders.Contains(folder, StringComparer.OrdinalIgnoreCase))
                folders.Add(folder);
        }

        return new ProgramFamily { Main = app, Related = related, Folders = folders };
    }

    /// PathHelpers.GetReferenceFolder, but with the casing kept (it's shown
    /// to the user and used as a leftover path).
    private static string? OriginalFolder(InstalledApp app)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(app.InstallLocation))
                return app.InstallLocation.Trim().Trim('"').TrimEnd('\\', '/');

            var exe = PathHelpers.StripArgs(app.DisplayIcon) ?? PathHelpers.StripArgs(app.UninstallString);
            var folder = string.IsNullOrWhiteSpace(exe) ? null : Path.GetDirectoryName(exe);
            return string.IsNullOrWhiteSpace(folder) ? null : folder.TrimEnd('\\', '/');
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static ProgramFamily Build(InstalledApp app) =>
        Build(app, new RegistryUninstallScanner().ScanAll().ToList());

    /// Same name only. A looser match ("starts with") pulled shared
    /// components in: "Microsoft Edge" would claim the WebView2 Runtime
    /// that other programs depend on.
    private static bool BelongsTo(InstalledApp candidate, InstalledApp app)
    {
        var a = LeftoverScanner.Fold(candidate.DisplayName);
        return a.Length > 0 && a == LeftoverScanner.Fold(app.DisplayName);
    }

    /// ProgramData\Package Cache\{guid}, C:\Windows\Installer, ... — where an
    /// installer keeps its own copy, not where the program runs from.
    private static bool IsInstallerCache(string folder) =>
        folder.Contains(@"\package cache\", StringComparison.OrdinalIgnoreCase)
        || folder.EndsWith(@"\package cache", StringComparison.OrdinalIgnoreCase)
        || folder.Contains(@"\installshield installation information", StringComparison.OrdinalIgnoreCase);

    /// Checks what of the program is still there right now.
    public ProgramLiveState CheckLive()
    {
        var processes = new RunningProcessChecker().FindRunningProcesses(Main, Folders);
        return new ProgramLiveState
        {
            Processes = processes,
            Services = FindServices(Folders),
            RegisteredMsiProducts = All.Where(a => a.ProductCode is { } code && MsiProductIsInstalled(code)).ToList()
        };
    }

    // ---- services ----

    private const int ServiceTypeWin32OwnProcess = 0x10;
    private const int ServiceTypeWin32ShareProcess = 0x20;

    internal static List<ProgramService> FindServices(IReadOnlyCollection<string> folders)
    {
        var result = new List<ProgramService>();
        if (folders.Count == 0)
            return result;

        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null)
            return result;

        foreach (var name in services.GetSubKeyNames())
        {
            try
            {
                using var key = services.OpenSubKey(name);
                if (key?.GetValue("Type") is not int type
                    || (type & (ServiceTypeWin32OwnProcess | ServiceTypeWin32ShareProcess)) == 0)
                    continue;

                var exe = PathHelpers.StripArgs(Environment.ExpandEnvironmentVariables(key.GetValue("ImagePath") as string ?? ""));
                var folder = PathHelpers.GetFolder(exe);
                if (folder is null || !folders.Any(f =>
                        folder.Equals(f, StringComparison.OrdinalIgnoreCase)
                        || folder.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)))
                    continue;

                var display = key.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(display) || display.StartsWith('@'))
                    display = name;
                result.Add(new ProgramService(name, display, IsServiceRunning(name)));
            }
            catch
            {
                // Unreadable service key: not ours to judge.
            }
        }

        return result;
    }

    private static bool IsServiceRunning(string name)
    {
        var manager = OpenSCManager(null, null, ScManagerConnect);
        if (manager == IntPtr.Zero)
            return false;
        try
        {
            var service = OpenService(manager, name, ServiceQueryStatus);
            if (service == IntPtr.Zero)
                return false;
            try
            {
                return QueryServiceStatus(service, out var status) && status.CurrentState != ServiceStopped;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    // ---- Windows Installer ----

    private const int InstallStateDefault = 5;

    public static bool MsiProductIsInstalled(string productCode)
    {
        try
        {
            return MsiQueryProductState(productCode) == InstallStateDefault;
        }
        catch
        {
            return false;
        }
    }

    // ---- stopping ----

    /// One elevated PowerShell (a single UAC prompt) that stops the given
    /// services and terminates the processes this app wasn't allowed to
    /// stop itself. Throws OperationCanceledException when the UAC prompt
    /// is declined.
    public static void StopElevated(IEnumerable<ProgramService> services, IEnumerable<int> processIds)
    {
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Continue'");
        foreach (var id in processIds)
            script.AppendLine($"Stop-Process -Id {id} -Force");
        foreach (var service in services)
        {
            var literal = "'" + service.Name.Replace("'", "''") + "'";
            script.AppendLine($"Stop-Service -Name {literal} -Force");
        }

        var scriptPath = Path.Combine(Path.GetTempPath(), $"DropUninstaller-stop-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(scriptPath, script.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\""
            });
            process?.WaitForExit(60000);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("UAC prompt declined.", ex);
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { }
        }
    }

    private const uint ScManagerConnect = 0x0001;
    private const uint ServiceQueryStatus = 0x0004;
    private const int ServiceStopped = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int ServiceType;
        public int CurrentState;
        public int ControlsAccepted;
        public int Win32ExitCode;
        public int ServiceSpecificExitCode;
        public int CheckPoint;
        public int WaitHint;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint access);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr manager, string serviceName, uint access);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("msi.dll", CharSet = CharSet.Unicode)]
    private static extern int MsiQueryProductState(string product);
}
