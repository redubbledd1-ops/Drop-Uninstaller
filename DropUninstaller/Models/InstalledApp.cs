namespace DropUninstaller.Models;

public enum UninstallHive
{
    HklmLocalMachine,
    HklmWow6432Node,
    Hkcu
}

/// Which package manager (if any) reports owning this install, on top of the
/// registry entry it already has — informational only for now, not yet
/// surfaced anywhere, and not something an app can only be found through.
/// No Chocolatey value: see PackageManagerScanner for why that turned out
/// not to be reliably detectable.
public enum PackageManagerSource
{
    None,
    Winget
}

public sealed class InstalledApp
{
    public required string DisplayName { get; init; }
    public required UninstallHive Hive { get; init; }
    public string? InstallLocation { get; init; }
    public string? DisplayIcon { get; init; }
    public string? Publisher { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public bool IsSystemComponent { get; init; }
    public required string RegistryKeyPath { get; init; }

    /// "WindowsInstaller"=1: an MSI product whose key name is its product
    /// code, so `msiexec /x {code}` removes it (see ProductCode).
    public bool IsWindowsInstaller { get; init; }

    /// Set for a WiX/Burn bundle ("BundleCachePath"): the cached bundle
    /// exe that takes `/uninstall`. A bundle's own entry is often the only
    /// visible one — the MSI products it installed are hidden
    /// (SystemComponent=1) and hold the real install folder.
    public string? BundleCachePath { get; init; }

    public bool IsBundle => !string.IsNullOrWhiteSpace(BundleCachePath);

    /// The MSI product code ({GUID}) when this is a Windows Installer entry
    /// keyed by it, else null.
    public string? ProductCode
    {
        get
        {
            if (!IsWindowsInstaller)
                return null;
            var leaf = RegistryKeyPath[(RegistryKeyPath.LastIndexOf('\\') + 1)..];
            return Guid.TryParse(leaf, out _) && leaf.StartsWith('{') ? leaf : null;
        }
    }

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

    /// Set after the initial scan, by matching DisplayName against
    /// `winget list` (see PackageManagerScanner) — never set by the
    /// scanners above, since neither registry nor Appx has this
    /// information itself.
    public PackageManagerSource PackageManager { get; set; } = PackageManagerSource.None;
}
