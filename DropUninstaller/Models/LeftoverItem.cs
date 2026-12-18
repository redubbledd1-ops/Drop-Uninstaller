namespace DropUninstaller.Models;

/// A folder, single file (e.g. a Start Menu shortcut) or registry key an
/// uninstall left behind — or, for a forced removal, the app's install
/// folder and uninstall entry themselves.
public enum LeftoverKind { Folder, RegistryKey, File }

/// Path is a full filesystem path, or a registry path starting with
/// HKEY_CURRENT_USER\ / HKEY_LOCAL_MACHINE\.
public sealed record LeftoverItem(LeftoverKind Kind, string Path);
