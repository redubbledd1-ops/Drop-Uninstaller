using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// One line of a cleanup log: an item from the leftover window and what
/// happened to it.
public sealed class CleanupLogItem
{
    public LeftoverKind Kind { get; set; }
    public string Path { get; set; } = "";
    public string? Name { get; set; }

    /// "removed", "failed" or "skipped".
    public string Outcome { get; set; } = "";

    /// The .reg / .xml backup made before it was removed, if any.
    public string? Backup { get; set; }

    public LeftoverItem ToItem() => new(Kind, Path, Name);
}

/// Everything one cleanup (leftover window, normal or forced) removed,
/// saved as JSON in %APPDATA%\DropUninstaller\cleanup-logs — so it can be
/// looked at and undone in one go later.
public sealed class CleanupLog
{
    public string AppName { get; set; } = "";
    public DateTime TimeUtc { get; set; }
    public bool Forced { get; set; }
    public bool Undone { get; set; }
    public List<CleanupLogItem> Items { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore]
    public string? FilePath { get; set; }

    public bool CanUndo => !Undone && Items.Any(i => i.Outcome == "removed" && CleanupLogs.IsUndoable(i));
}

public static class CleanupLogs
{
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "cleanup-logs");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Save(CleanupLog log)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            if (log.FilePath is null)
            {
                var safe = string.Concat(log.AppName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
                log.FilePath = Path.Combine(Folder, $"{log.TimeUtc.ToLocalTime():yyyyMMdd-HHmmss}_{safe}.json");
            }
            File.WriteAllText(log.FilePath, JsonSerializer.Serialize(log, Json));
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex, "CleanupLogs.Save");
        }
    }

    /// The most recent log for this program that can still be undone.
    public static CleanupLog? LatestUndoable(string appName)
    {
        try
        {
            if (!Directory.Exists(Folder))
                return null;
            return Directory.EnumerateFiles(Folder, "*.json")
                .Select(Load)
                .Where(l => l is not null && l.CanUndo && string.Equals(l.AppName, appName, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(l => l!.TimeUtc)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static CleanupLog? Load(string file)
    {
        try
        {
            var log = JsonSerializer.Deserialize<CleanupLog>(File.ReadAllText(file));
            if (log is not null)
                log.FilePath = file;
            return log;
        }
        catch
        {
            return null;
        }
    }

    /// Folders and files come back from the Recycle Bin; registry keys,
    /// values, services and firewall rules from their .reg backup; tasks from
    /// their XML. A removed driver package or a program whose own
    /// uninstaller ran can't be put back.
    public static bool IsUndoable(CleanupLogItem item) => item.Kind switch
    {
        LeftoverKind.Folder or LeftoverKind.File => true,
        LeftoverKind.DriverPackage or LeftoverKind.Program => false,
        _ => item.Backup is not null && File.Exists(item.Backup)
    };

    /// Puts back what the log removed. Returns a line per item that
    /// couldn't be; throws OperationCanceledException when the UAC prompt
    /// is declined.
    public static List<string> Undo(CleanupLog log)
    {
        var problems = new List<string>();
        var removed = log.Items.Where(i => i.Outcome == "removed").ToList();

        foreach (var item in removed.Where(i => !IsUndoable(i)))
            problems.Add($"{item.ToItem().Display}: {AppLocalization.T("kan niet ongedaan gemaakt worden", "can't be undone")}");

        // Folders and files: back out of the Recycle Bin, by the original
        // path Windows recorded for each.
        var paths = removed.Where(i => i.Kind is LeftoverKind.Folder or LeftoverKind.File).ToList();
        if (paths.Count > 0)
        {
            var bin = RecycleBinContents.List();
            var toRestore = new List<string>();
            foreach (var item in paths)
            {
                var match = bin
                    .Where(b => string.Equals(RecycleBinMetadata.TryReadOriginalPath(b.Path)?.TrimEnd('\\'), item.Path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    .Select(b => b.Path)
                    .LastOrDefault();
                if (match is null)
                    problems.Add($"{item.Path}: {AppLocalization.T("niet meer in de Prullenbak", "no longer in the Recycle Bin")}");
                else
                    toRestore.Add(match);
            }

            foreach (var failed in RecycleBinActions.Restore(toRestore))
                problems.Add($"{failed}: {AppLocalization.T("kon niet worden teruggezet", "could not be restored")}");
        }

        // Backups: HKCU ones need no elevation; everything else goes into
        // one elevated script.
        var script = new StringBuilder();
        script.AppendLine("$ErrorActionPreference = 'Continue'");
        var elevatedNeeded = false;
        foreach (var item in removed.Where(i => i.Kind is not (LeftoverKind.Folder or LeftoverKind.File) && IsUndoable(i)))
        {
            var backup = "'" + item.Backup!.Replace("'", "''") + "'";
            if (item.Kind == LeftoverKind.ScheduledTask)
            {
                script.AppendLine($"& schtasks.exe /create /tn '{item.Path.Replace("'", "''")}' /xml {backup} /f | Out-Null");
                elevatedNeeded = true;
            }
            else if (item.Path.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase)
                     && item.Kind is LeftoverKind.RegistryKey or LeftoverKind.RegistryValue)
            {
                if (!RegImport(item.Backup!))
                    problems.Add($"{item.ToItem().Display}: {AppLocalization.T("kon niet worden teruggezet", "could not be restored")}");
            }
            else
            {
                script.AppendLine($"& reg.exe import {backup} 2>&1 | Out-Null");
                elevatedNeeded = true;
            }
        }

        if (elevatedNeeded)
            RunElevated(script.ToString());

        log.Undone = true;
        Save(log);
        return problems;
    }

    private static bool RegImport(string file)
    {
        var info = new ProcessStartInfo("reg.exe") { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("import");
        info.ArgumentList.Add(file);
        using var process = Process.Start(info);
        if (process is null)
            return false;
        process.WaitForExit(30000);
        return process.HasExited && process.ExitCode == 0;
    }

    /// Creates a Windows restore point (elevated). Returns null when one was
    /// made, else why not — Windows makes at most one per 24 hours by
    /// default, and System Restore may be off for the drive.
    public static string? CreateRestorePoint(string description)
    {
        var result = Path.Combine(Path.GetTempPath(), $"DropUninstaller-rp-{Guid.NewGuid():N}.txt");
        var literal = "'" + description.Replace("'", "''") + "'";
        var resultLiteral = "'" + result.Replace("'", "''") + "'";
        var script = $$"""
            $before = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue).Count
            try {
                Checkpoint-Computer -Description {{literal}} -RestorePointType APPLICATION_UNINSTALL -ErrorAction Stop -WarningAction SilentlyContinue
            } catch {
                $_.Exception.Message | Out-File -LiteralPath {{resultLiteral}} -Encoding utf8
                exit
            }
            $after = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue).Count
            $(if ($after -gt $before) { 'ok' } else { 'skipped' }) | Out-File -LiteralPath {{resultLiteral}} -Encoding utf8
            """;

        try
        {
            RunElevated(script);
            var text = File.Exists(result) ? File.ReadAllText(result).Trim() : "";
            return text switch
            {
                "ok" => null,
                "skipped" => AppLocalization.T(
                    "Windows heeft er geen gemaakt: er is in de afgelopen 24 uur al een herstelpunt gemaakt.",
                    "Windows didn't make one: a restore point was already made in the last 24 hours."),
                "" => AppLocalization.T("onbekende fout", "unknown error"),
                _ => text
            };
        }
        finally
        {
            try { File.Delete(result); } catch { }
        }
    }

    private static void RunElevated(string script)
    {
        var scriptPath = Path.Combine(Path.GetTempPath(), $"DropUninstaller-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        try
        {
            using var process = Process.Start(new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\""
            });
            process?.WaitForExit(300000);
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
}
