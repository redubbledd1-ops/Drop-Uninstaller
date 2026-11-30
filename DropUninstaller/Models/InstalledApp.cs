namespace DropUninstaller.Models;

public enum UninstallHive
{
    HklmLocalMachine,
    HklmWow6432Node,
    Hkcu
}

public sealed class InstalledApp
{
    public required string DisplayName { get; init; }
    public required UninstallHive Hive { get; init; }
    public string? InstallLocation { get; init; }
    public string? DisplayIcon { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public bool IsSystemComponent { get; init; }
    public required string RegistryKeyPath { get; init; }
}
