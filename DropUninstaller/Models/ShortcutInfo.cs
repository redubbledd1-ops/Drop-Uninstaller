namespace DropUninstaller.Models;

public sealed class ShortcutInfo
{
    public required string LnkPath { get; init; }
    public required string TargetPath { get; init; }
    public string? Arguments { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? IconLocation { get; init; }
}
