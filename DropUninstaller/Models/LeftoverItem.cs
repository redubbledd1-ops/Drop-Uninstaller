namespace DropUninstaller.Models;

public enum LeftoverKind { Folder, RegistryKey }

/// One leftover candidate LeftoverScanner found — a folder or registry key
/// whose name resembles the app that was just uninstalled. Shown to the
/// user for an explicit, per-item choice; nothing here is ever deleted on
/// its own.
public sealed record LeftoverItem(LeftoverKind Kind, string Path);
