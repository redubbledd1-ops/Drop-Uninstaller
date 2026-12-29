using Microsoft.Win32;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed class RegistryUninstallScanner
{
    private const string UninstallSubKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string Wow6432SubKey = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";

    public IReadOnlyList<InstalledApp> ScanAll()
    {
        var results = new List<InstalledApp>();
        results.AddRange(Scan(Registry.LocalMachine, UninstallSubKey, UninstallHive.HklmLocalMachine));
        results.AddRange(Scan(Registry.LocalMachine, Wow6432SubKey, UninstallHive.HklmWow6432Node));
        results.AddRange(Scan(Registry.CurrentUser, UninstallSubKey, UninstallHive.Hkcu));
        return results;
    }

    private static IEnumerable<InstalledApp> Scan(RegistryKey root, string subKeyPath, UninstallHive hive)
    {
        using var uninstallKey = root.OpenSubKey(subKeyPath);
        if (uninstallKey is null)
            yield break;

        foreach (var keyName in uninstallKey.GetSubKeyNames())
        {
            using var appKey = uninstallKey.OpenSubKey(keyName);
            if (appKey is null)
                continue;

            var displayName = appKey.GetValue("DisplayName") as string;
            if (string.IsNullOrWhiteSpace(displayName))
                continue;

            yield return new InstalledApp
            {
                DisplayName = displayName,
                Hive = hive,
                InstallLocation = appKey.GetValue("InstallLocation") as string,
                DisplayIcon = appKey.GetValue("DisplayIcon") as string,
                Publisher = appKey.GetValue("Publisher") as string,
                UninstallString = appKey.GetValue("UninstallString") as string,
                QuietUninstallString = appKey.GetValue("QuietUninstallString") as string,
                IsSystemComponent = (appKey.GetValue("SystemComponent") as int?) == 1,
                RegistryKeyPath = appKey.Name,
                IsWindowsInstaller = (appKey.GetValue("WindowsInstaller") as int?) == 1,
                BundleCachePath = appKey.GetValue("BundleCachePath") as string
            };
        }
    }
}
