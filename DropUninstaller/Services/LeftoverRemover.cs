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
        if (IsElevated())
            return false;

        if (item.Kind == LeftoverKind.RegistryKey)
            return item.Path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase);

        return AdminFolders.Value.Any(folder => item.Path.StartsWith(folder, StringComparison.OrdinalIgnoreCase));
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
                if (item.Kind is LeftoverKind.Folder or LeftoverKind.File)
                {
                    FileRecycler.RecycleToBin(item.Path);
                }
                else
                {
                    BackupRegistryKey(item.Path);
                    DeleteRegistryKey(item.Path);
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
            if (item.Kind is LeftoverKind.Folder or LeftoverKind.File)
            {
                toRemove.Add(item);
                continue;
            }

            try
            {
                BackupRegistryKey(item.Path);
                toRemove.Add(item);
            }
            catch
            {
                // No backup, no delete — it's reported as still present below.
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
            var literal = "'" + item.Path.Replace("'", "''") + "'";
            if (item.Kind == LeftoverKind.Folder)
                script.AppendLine($"[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteDirectory({literal}, 'OnlyErrorDialogs', 'SendToRecycleBin')");
            else if (item.Kind == LeftoverKind.File)
                script.AppendLine($"[Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile({literal}, 'OnlyErrorDialogs', 'SendToRecycleBin')");
            else
                script.AppendLine($"Remove-Item -LiteralPath ('Registry::' + {literal}) -Recurse -Force");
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

        var (hive, subKey) = SplitRegistryPath(item.Path);
        try
        {
            using var key = hive.OpenSubKey(subKey);
            return key is not null;
        }
        catch
        {
            return true;
        }
    }

    private static void BackupRegistryKey(string fullPath)
    {
        Directory.CreateDirectory(BackupFolder);
        var leaf = fullPath[(fullPath.LastIndexOf('\\') + 1)..];
        var safeLeaf = string.Concat(leaf.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var file = Path.Combine(BackupFolder, $"{DateTime.Now:yyyyMMdd-HHmmss}_{safeLeaf}.reg");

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
