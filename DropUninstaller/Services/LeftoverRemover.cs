using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Text;
using Microsoft.Win32;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed record LeftoverFailure(LeftoverItem Item, string Reason, bool NeedsAdmin);

/// Removes the leftovers the user ticked in LeftoverWindow. Folders go to the
/// Recycle Bin (undoable). Registry keys can't go anywhere like that, so
/// each one is first exported to a .reg file in
/// %APPDATA%\DropUninstaller\registry-backups — double-clicking that file
/// puts the key back.
public static class LeftoverRemover
{
    public static readonly string BackupFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "registry-backups");

    /// HKLM keys and anything under Program Files or ProgramData (which also
    /// holds the all-users Start Menu) need administrator rights, which this
    /// app (running as a normal user) doesn't have. They're sent to
    /// RemoveElevated as one batch instead of being tried here first: a
    /// failed Recycle Bin move pops up Windows' own "you need permission"
    /// dialog per folder, which is exactly what this avoids.
    public static bool NeedsAdmin(LeftoverItem item)
    {
        // Another program's uninstaller asks for rights itself if it needs them.
        if (item.Kind == LeftoverKind.Program)
            return false;

        if (IsElevated())
            return false;

        return item.Kind switch
        {
            LeftoverKind.RegistryKey or LeftoverKind.RegistryValue =>
                item.Path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase),
            LeftoverKind.Service or LeftoverKind.ScheduledTask or LeftoverKind.FirewallRule or LeftoverKind.DriverPackage => true,
            _ => AdminFolders.Value.Any(folder => item.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
        };
    }

    private static readonly Lazy<string[]> AdminFolders = new(() => new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432"),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        }
        .Where(p => !string.IsNullOrEmpty(p))
        .Select(p => p!.TrimEnd('\\') + "\\")
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray());

    /// Removes items that don't need administrator rights.
    public static List<LeftoverFailure> Remove(IEnumerable<LeftoverItem> items)
    {
        var failures = new List<LeftoverFailure>();
        foreach (var item in items)
        {
            try
            {
                switch (item.Kind)
                {
                    case LeftoverKind.Folder or LeftoverKind.File:
                        FileRecycler.RecycleToBin(item.Path);
                        break;
                    case LeftoverKind.RegistryKey:
                        BackupOf[item] = BackupRegistryKey(item.Path);
                        DeleteRegistryKey(item.Path);
                        break;
                    case LeftoverKind.RegistryValue:
                        BackupOf[item] = BackupRegistryValue(item.Path, item.Name!);
                        DeleteRegistryValue(item.Path, item.Name!);
                        break;
                    case LeftoverKind.Program:
                        StartProgramUninstaller(item);
                        break;
                    default:
                        // Services, tasks, firewall rules, drivers: only
                        // through RemoveElevated (NeedsAdmin says so unless
                        // this app already runs elevated).
                        var failed = RemoveElevated(new[] { item });
                        if (failed.Count > 0)
                            throw new IOException(AppLocalization.T("nog aanwezig", "still present"));
                        break;
                }
            }
            catch (Exception ex)
            {
                failures.Add(new LeftoverFailure(item, ex.Message, NeedsAdmin: ex is UnauthorizedAccessException or SecurityException));
            }
        }

        return failures;
    }

    /// Runs one elevated PowerShell (a single UAC prompt) for the items
    /// NeedsAdmin() picked out. Registry keys are backed up first, from
    /// here — reading HKLM needs no elevation — and a key whose backup
    /// fails is left alone. Returns the items that still exist afterwards;
    /// throws OperationCanceledException when the user declines the UAC
    /// prompt.
    public static List<LeftoverItem> RemoveElevated(IReadOnlyList<LeftoverItem> items)
    {
        var toRemove = new List<LeftoverItem>();
        foreach (var item in items)
        {
            try
            {
                // No backup, no delete — a failed one is reported as still
                // present below. Files and folders go to the Recycle Bin, and a
                // driver package can't be backed up (it's never ticked by itself).
                switch (item.Kind)
                {
                    case LeftoverKind.RegistryKey:
                        BackupOf[item] = BackupRegistryKey(item.Path);
                        break;
                    case LeftoverKind.RegistryValue:
                        BackupOf[item] = BackupRegistryValue(item.Path, item.Name!);
                        break;
                    case LeftoverKind.Service:
                        BackupOf[item] = BackupRegistryKey($@"HKEY_LOCAL_MACHINE\{ServicesKey}\{item.Path}");
                        break;
                    case LeftoverKind.FirewallRule:
                        BackupOf[item] = BackupRegistryValue($@"HKEY_LOCAL_MACHINE\{SystemLeftoverScanner.FirewallRulesKey}", item.Path);
                        break;
                    case LeftoverKind.ScheduledTask:
                        BackupOf[item] = BackupScheduledTask(item.Path);
                        break;
                    case LeftoverKind.Program:
                        continue; // not an elevated step: see Remove
                }
                toRemove.Add(item);
            }
            catch
            {
            }
        }

        if (toRemove.Count == 0)
            return items.Where(Exists).ToList();

        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Continue'");
        script.AppendLine("Add-Type -AssemblyName Microsoft.VisualBasic");
        foreach (var item in toRemove)
        {
            // Single-quoted PowerShell literal: only ' itself needs escaping
            // (by doubling), so a folder/key name can't break out of it.
            static string Literal(string value) => "'" + value.Replace("'", "''") + "'";
            var literal = Literal(item.Path);
            switch (item.Kind)
            {
                case LeftoverKind.Folder:
                    script.AppendLine($"[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory({literal}, 'OnlyErrorDialogs', 'SendToRecycleBin')");
                    break;
                case LeftoverKind.File:
                    script.AppendLine($"[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile({literal}, 'OnlyErrorDialogs', 'SendToRecycleBin')");
                    break;
                case LeftoverKind.RegistryKey:
                    script.AppendLine($"Remove-Item -LiteralPath ('Registry::' + {literal}) -Recurse -Force");
                    break;
                case LeftoverKind.RegistryValue:
                    script.AppendLine($"Remove-ItemProperty -LiteralPath ('Registry::' + {literal}) -Name {Literal(item.Name!)} -Force");
                    break;
                case LeftoverKind.Service:
                    script.AppendLine($"& sc.exe stop {literal} | Out-Null");
                    script.AppendLine($"& sc.exe delete {literal} | Out-Null");
                    break;
                case LeftoverKind.ScheduledTask:
                    script.AppendLine($"& schtasks.exe /delete /tn {literal} /f | Out-Null");
                    break;
                case LeftoverKind.FirewallRule:
                    script.AppendLine($"Remove-NetFirewallRule -Name {literal} -ErrorAction SilentlyContinue");
                    script.AppendLine($"Remove-ItemProperty -LiteralPath {Literal(@"Registry::HKEY_LOCAL_MACHINE\" + SystemLeftoverScanner.FirewallRulesKey)} -Name {literal} -ErrorAction SilentlyContinue");
                    break;
                case LeftoverKind.DriverPackage:
                    script.AppendLine($"& pnputil.exe /delete-driver {literal} /uninstall /force | Out-Null");
                    break;
            }
        }

        var scriptPath = Path.Combine(Path.GetTempPath(), $"DropUninstaller-leftovers-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(scriptPath, script.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            var startInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\""
            };

            using var process = Process.Start(startInfo);
            process?.WaitForExit();
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("UAC prompt declined.", ex);
        }
        finally
        {
            try { File.Delete(scriptPath); } catch { }
        }

        return items.Where(Exists).ToList();
    }

    public static bool IsElevated()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity)
            .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public static bool Exists(LeftoverItem item)
    {
        if (item.Kind == LeftoverKind.Folder)
            return Directory.Exists(item.Path);
        if (item.Kind == LeftoverKind.File)
            return File.Exists(item.Path);
        if (item.Kind == LeftoverKind.Program)
            return false; // its uninstaller was started; it reports on itself
        if (item.Kind == LeftoverKind.DriverPackage)
            return File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "INF", item.Path));
        if (item.Kind == LeftoverKind.ScheduledTask)
            return ScheduledTaskExists(item.Path);

        var (keyPath, valueName) = item.Kind switch
        {
            LeftoverKind.Service => ($@"HKEY_LOCAL_MACHINE\{ServicesKey}\{item.Path}", null),
            LeftoverKind.FirewallRule => ($@"HKEY_LOCAL_MACHINE\{SystemLeftoverScanner.FirewallRulesKey}", item.Path),
            LeftoverKind.RegistryValue => (item.Path, item.Name),
            _ => (item.Path, (string?)null)
        };

        var (hive, subKey) = SplitRegistryPath(keyPath);
        try
        {
            using var key = hive.OpenSubKey(subKey);
            if (key is null)
                return false;
            return valueName is null || key.GetValue(valueName) is not null;
        }
        catch
        {
            return true;
        }
    }

    private const string ServicesKey = @"SYSTEM\CurrentControlSet\Services";

    /// Starts the companion program's own uninstaller (see
    /// SystemLeftoverScanner), trying the next way when one can't start.
    private static void StartProgramUninstaller(LeftoverItem item)
    {
        var app = new RegistryUninstallScanner().ScanAll()
            .FirstOrDefault(a => string.Equals(a.RegistryKeyPath, item.Path, StringComparison.OrdinalIgnoreCase))
            ?? throw new IOException(AppLocalization.T("niet meer geïnstalleerd", "no longer installed"));

        Exception? first = null;
        foreach (var command in UninstallLauncher.Candidates(app))
        {
            try
            {
                using var _ = new UninstallLauncher().Launch(command);
                return;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new OperationCanceledException("UAC prompt declined.", ex);
            }
            catch (Exception ex)
            {
                first ??= ex;
            }
        }

        throw first ?? new IOException("No uninstaller.");
    }

    /// The backup file made for each removed item, for the cleanup log
    /// (CleanupLogs) — so "undo" knows exactly which files to put back.
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<LeftoverItem, string> BackupOf = new();

    /// A new file name in BackupFolder. Two backups in the same second with
    /// the same leaf (the "Run" value and its "StartupApproved\Run" twin)
    /// get a number instead of overwriting each other.
    private static string BackupFile(string leaf, string extension)
    {
        Directory.CreateDirectory(BackupFolder);
        var safeLeaf = string.Concat(leaf.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var stem = Path.Combine(BackupFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}_{safeLeaf}");
        var file = stem + extension;
        for (var n = 2; File.Exists(file); n++)
            file = $"{stem} ({n}){extension}";
        return file;
    }

    /// Writes a .reg file with just this one value (exporting the whole
    /// key would, on import, also bring back values removed since).
    private static string BackupRegistryValue(string keyPath, string valueName)
    {
        var (hive, subKey) = SplitRegistryPath(keyPath);
        using var key = hive.OpenSubKey(subKey)
            ?? throw new IOException($"'{keyPath}' not found.");
        var kind = key.GetValueKind(valueName);
        var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
            ?? throw new IOException($"'{valueName}' not found.");

        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        static string Hex(IEnumerable<byte> bytes) => string.Join(",", bytes.Select(b => b.ToString("x2")));

        var data = kind switch
        {
            RegistryValueKind.String => Quote((string)value),
            RegistryValueKind.DWord => $"dword:{unchecked((uint)(int)value):x8}",
            RegistryValueKind.ExpandString => "hex(2):" + Hex(Encoding.Unicode.GetBytes((string)value + "\0")),
            RegistryValueKind.Binary => "hex:" + Hex((byte[])value),
            RegistryValueKind.QWord => "hex(b):" + Hex(BitConverter.GetBytes((long)value)),
            RegistryValueKind.MultiString => "hex(7):" + Hex(Encoding.Unicode.GetBytes(string.Join("\0", (string[])value) + "\0\0")),
            _ => throw new IOException($"Can't back up a {kind} value.")
        };

        var text = $"Windows Registry Editor Version 5.00\r\n\r\n[{keyPath}]\r\n{Quote(valueName)}={data}\r\n";
        var file = BackupFile($"{keyPath[(keyPath.LastIndexOf('\\') + 1)..]}_{valueName}", ".reg");
        File.WriteAllText(file, text, Encoding.Unicode);
        return file;
    }

    private static void DeleteRegistryValue(string keyPath, string valueName)
    {
        var (hive, subKey) = SplitRegistryPath(keyPath);
        using var key = hive.OpenSubKey(subKey, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    /// Saves the task's XML; `schtasks /create /tn <name> /xml <file>` puts it back.
    private static string BackupScheduledTask(string taskPath)
    {
        var xml = WithTask(taskPath, task => (string)task.Xml)
                  ?? throw new IOException($"Task '{taskPath}' could not be read.");
        var file = BackupFile(taskPath.Trim('\\').Replace('\\', '_'), ".xml");
        File.WriteAllText(file, xml, Encoding.Unicode);
        return file;
    }

    private static bool ScheduledTaskExists(string taskPath)
    {
        try
        {
            return WithTask(taskPath, _ => "yes") is not null;
        }
        catch
        {
            return true;
        }
    }

    private static string? WithTask(string taskPath, Func<dynamic, string> read)
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new IOException("Task Scheduler unavailable.");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        try
        {
            var slash = taskPath.LastIndexOf('\\');
            var folder = service.GetFolder(slash <= 0 ? "\\" : taskPath[..slash]);
            return read(folder.GetTask(taskPath[(slash + 1)..]));
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            return null; // not found
        }
    }

    private static string BackupRegistryKey(string fullPath)
    {
        var file = BackupFile(fullPath[(fullPath.LastIndexOf('\\') + 1)..], ".reg");

        var startInfo = new ProcessStartInfo("reg.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add("export");
        startInfo.ArgumentList.Add(fullPath);
        startInfo.ArgumentList.Add(file);
        startInfo.ArgumentList.Add("/y");

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("reg.exe could not be started.");
        process.WaitForExit(30000);

        // Never delete a key we couldn't back up first.
        if (!process.HasExited || process.ExitCode != 0 || !File.Exists(file))
            throw new IOException($"Backup of '{fullPath}' failed (reg export), so it was not deleted.");
        return file;
    }

    private static void DeleteRegistryKey(string fullPath)
    {
        var (hive, subKey) = SplitRegistryPath(fullPath);
        hive.DeleteSubKeyTree(subKey, throwOnMissingSubKey: false);
    }

    private static (RegistryKey Hive, string SubKey) SplitRegistryPath(string fullPath)
    {
        var separator = fullPath.IndexOf('\\');
        var hive = fullPath[..separator].ToUpperInvariant() switch
        {
            "HKEY_CURRENT_USER" => Registry.CurrentUser,
            "HKEY_LOCAL_MACHINE" => Registry.LocalMachine,
            _ => throw new ArgumentException($"Unsupported registry hive in '{fullPath}'.")
        };
        return (hive, fullPath[(separator + 1)..]);
    }
}
