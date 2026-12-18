using System.Diagnostics;
using System.Text.Json;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// Microsoft Store (AppX/MSIX) apps don't register under the classic
/// HKLM/HKCU "...\Uninstall" registry keys that RegistryUninstallScanner
/// reads, so they never showed up at all. This scans them separately via
/// PowerShell's Get-AppxPackage (there's no non-WinRT .NET API for this
/// without pulling in a WinRT/cswinrt projection the project doesn't have
/// set up) and removes them the same way, via Remove-AppxPackage.
public sealed class AppxPackageScanner
{
    private sealed record AppxRaw(
        string? Name, string? PackageFullName, string? PackageFamilyName,
        string? InstallLocation, bool IsFramework, bool IsResourcePackage, bool NonRemovable);

    private sealed record StartAppRaw(string? Name, string? AppID);

    public IReadOnlyList<InstalledApp> ScanAll()
    {
        var packages = RunJson<AppxRaw>(
            "Get-AppxPackage | Select-Object Name,PackageFullName,PackageFamilyName,InstallLocation,IsFramework,IsResourcePackage,NonRemovable | ConvertTo-Json -Compress");

        var startApps = RunJson<StartAppRaw>("Get-StartApps | Select-Object Name,AppID | ConvertTo-Json -Compress")
            .Where(a => !string.IsNullOrEmpty(a.AppID) && a.AppID.Contains('!'))
            .GroupBy(a => a.AppID![..a.AppID.IndexOf('!')])
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var apps = new List<InstalledApp>();
        foreach (var package in packages)
        {
            if (package.IsFramework || package.IsResourcePackage || package.NonRemovable)
                continue;
            if (string.IsNullOrWhiteSpace(package.PackageFullName) || string.IsNullOrWhiteSpace(package.PackageFamilyName))
                continue;

            // Only list packages that actually have a Start Menu entry the
            // user can launch — plenty of AppX packages are background
            // components (Xbox overlays, OneDrive's sync helper, ...) with
            // no user-facing app at all, and those aren't meant to be
            // uninstalled from here.
            if (!startApps.TryGetValue(package.PackageFamilyName, out var startApp) || string.IsNullOrWhiteSpace(startApp.Name))
                continue;

            apps.Add(new InstalledApp
            {
                DisplayName = startApp.Name!,
                Hive = UninstallHive.Hkcu,
                InstallLocation = package.InstallLocation,
                UninstallString = null,
                IsSystemComponent = false,
                RegistryKeyPath = "appx:" + package.PackageFamilyName,
                IsAppx = true,
                AppxPackageFullName = package.PackageFullName,
                AppUserModelId = startApp.AppID
            });
        }

        return apps
            .GroupBy(a => a.RegistryKeyPath)
            .Select(g => g.First())
            .ToList();
    }

    public static void Remove(string packageFullName)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -Command \"Remove-AppxPackage -Package '{packageFullName}'\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true
        };
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start powershell.exe.");
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(error) ? $"Remove-AppxPackage returned exit code {process.ExitCode}." : error.Trim());
    }

    private static List<T> RunJson<T>(string command)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -Command \"{command}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var process = Process.Start(startInfo);
            if (process is null)
                return new List<T>();

            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (string.IsNullOrWhiteSpace(output))
                return new List<T>();

            // ConvertTo-Json returns a single object (not an array) when
            // there's exactly one result — normalize to always parse a list.
            var trimmed = output.TrimStart();
            var json = trimmed.StartsWith('[') ? output : $"[{output}]";

            return JsonSerializer.Deserialize<List<T>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new List<T>();
        }
        catch
        {
            // PowerShell unavailable, access denied, malformed output, ... —
            // treat as "no Store apps found" rather than failing the whole scan.
            return new List<T>();
        }
    }
}
