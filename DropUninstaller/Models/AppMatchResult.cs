namespace DropUninstaller.Models;

public enum MatchStatus
{
    /// TargetPath (or its folder) lands inside InstallLocation — straightforward.
    Matched,

    /// No shortcut found at all for this registry entry.
    NoShortcut,

    /// Shortcut exists but its TargetPath falls under a different folder than
    /// InstallLocation/DisplayIcon point to (self-updating stub, launcher proxy, moved install, ...).
    Mismatch
}

public sealed class AppMatchResult
{
    public required InstalledApp App { get; init; }
    public ShortcutInfo? Shortcut { get; init; }
    public required MatchStatus Status { get; init; }
    public string? Reason { get; init; }
}
