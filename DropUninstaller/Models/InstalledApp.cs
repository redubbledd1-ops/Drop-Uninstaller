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

    /// True for a Microsoft Store (AppX/MSIX) package — these have no
    /// UninstallString and are removed via Remove-AppxPackage instead.
    public bool IsAppx { get; init; }

    /// Only set when IsAppx is true — the full package identity
    /// (Name_Version_Architecture__PublisherId) Remove-AppxPackage needs.
    public string? AppxPackageFullName { get; init; }

    /// Only set when IsAppx is true — "PackageFamilyName!AppId", the id
    /// Windows uses for shell:AppsFolder\&lt;this&gt; (used to create a
    /// desktop shortcut, since there's no real install folder to link to).
    public string? AppUserModelId { get; init; }
}
