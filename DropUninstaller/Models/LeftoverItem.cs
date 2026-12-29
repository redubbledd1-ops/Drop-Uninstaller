namespace DropUninstaller.Models;

/// What an uninstall left behind — or, for a forced removal, the app's
/// install folder and uninstall entry themselves.
public enum LeftoverKind
{
    Folder,
    RegistryKey,
    File,

    /// One value in a registry key (a Run entry). Path is the key, Name the value.
    RegistryValue,

    /// A Windows service or driver. Path is the service name, Name its display name.
    Service,

    /// A Task Scheduler task. Path is its full task path ("\Vendor\Updater").
    ScheduledTask,

    /// A Windows Firewall rule. Path is its rule id, Name its display name.
    FirewallRule,

    /// A third-party driver package in the driver store. Path is its
    /// published name ("oem72.inf"), Name a description.
    DriverPackage,

    /// Another installed program that seems to come with this one (same
    /// vendor, name starting with this one's). Path is its uninstall
    /// registry key, Name its display name; "removing" it runs its own
    /// uninstaller.
    Program
}

/// Path is a full filesystem path, a registry path starting with
/// HKEY_CURRENT_USER\ / HKEY_LOCAL_MACHINE\, or the identifier described
/// per kind above.
public sealed record LeftoverItem(LeftoverKind Kind, string Path, string? Name = null)
{
    /// What the leftover window shows for it.
    public string Display => Kind switch
    {
        LeftoverKind.RegistryValue => $@"{Path}\{Name}",
        LeftoverKind.Service or LeftoverKind.DriverPackage when !string.IsNullOrWhiteSpace(Name) => $"{Name} ({Path})",
        LeftoverKind.FirewallRule or LeftoverKind.Program when !string.IsNullOrWhiteSpace(Name) => Name!,
        _ => Path
    };
}
