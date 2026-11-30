using System.Diagnostics;
using System.IO;

namespace DropUninstaller.Services;

public sealed record LaunchCommand(string FileName, string Arguments);

public sealed class UninstallLauncher
{
    /// Starts the uninstaller for a registry UninstallString/QuietUninstallString value.
    /// Returns the Process so the caller can wait on it if it wants to.
    public Process Launch(string uninstallString)
    {
        var command = ParseCommand(uninstallString);
        var startInfo = new ProcessStartInfo
        {
            FileName = command.FileName,
            Arguments = command.Arguments,
            UseShellExecute = true
        };
        return Process.Start(startInfo)
            ?? throw new InvalidOperationException($"Process.Start gaf null terug voor '{uninstallString}'.");
    }

    public static LaunchCommand ParseCommand(string uninstallString)
    {
        var value = uninstallString.Trim();

        // MsiExec.exe /X{GUID} — no quotes, split right after the exe name.
        if (value.StartsWith("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var afterExe = value[(value.IndexOf(' ') is var i and >= 0 ? i : value.Length)..].Trim();
            return new LaunchCommand("msiexec.exe", afterExe);
        }

        // "C:\path with spaces\uninstall.exe" /S [args]
        if (value.StartsWith('"'))
        {
            var closingQuote = value.IndexOf('"', 1);
            if (closingQuote > 0)
            {
                var exe = value[1..closingQuote];
                var args = value[(closingQuote + 1)..].Trim();
                return new LaunchCommand(exe, args);
            }
        }

        // Unquoted path, possibly with spaces in the directory but not in the exe name
        // itself — probe increasingly long prefixes against the filesystem.
        if (File.Exists(value))
            return new LaunchCommand(value, string.Empty);

        var tokens = value.Split(' ');
        for (var splitAt = tokens.Length; splitAt >= 1; splitAt--)
        {
            var candidate = string.Join(' ', tokens[..splitAt]);
            if (File.Exists(candidate))
                return new LaunchCommand(candidate, string.Join(' ', tokens[splitAt..]));
        }

        // Nothing matched on disk — hand the whole string to the shell and let it fail loudly.
        return new LaunchCommand(value, string.Empty);
    }
}
