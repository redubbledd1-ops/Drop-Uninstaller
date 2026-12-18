using System.Diagnostics;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// Enriches already-found registry/Appx entries with "this is actually
/// managed by winget" — it does not find apps on its own, since almost
/// everything winget installs still writes a normal Uninstall registry key
/// (RegistryUninstallScanner already finds those); this only answers
/// "which of them" so a later feature (e.g. preferring `winget uninstall`)
/// has something to go on. winget's "Name" column for a registry-backed
/// entry is read from that same Uninstall registry key, so it equals
/// InstalledApp.DisplayName almost exactly — matched by exact name below.
///
/// There is no Chocolatey equivalent here: that was tried three different
/// ways against a real, heavily Chocolatey-using machine (matching its
/// package id against DisplayName, matching the app's own
/// InstallLocation/UninstallString against Chocolatey's lib folder, and a
/// fuzzy match against each package's nuspec &lt;title&gt;) and every one either
/// found nothing or produced wrong matches — most Chocolatey packages just
/// run the vendor's own installer, which registers exactly as it would
/// from a manual install, with no trace of Chocolatey anywhere Chocolatey
/// itself doesn't also keep a record it did so (and for a hand-written
/// chocolateyInstall.ps1, which is most real GUI software, it doesn't).
public static class PackageManagerScanner
{
    private static readonly TimeSpan MinRefreshInterval = TimeSpan.FromMinutes(5);

    private static readonly object CacheLock = new();
    private static HashSet<string>? _wingetNames;
    private static DateTime _cacheTime = DateTime.MinValue;

    /// Stamps PackageManager on every app whose DisplayName matches a name
    /// reported by `winget list`. Safe to call often — the expensive part
    /// only actually runs once per MinRefreshInterval.
    public static void Annotate(IEnumerable<InstalledApp> apps)
    {
        var wingetNames = GetOrRefreshWingetNames();
        if (wingetNames.Count == 0)
            return;

        foreach (var app in apps)
        {
            if (wingetNames.Contains(Normalize(app.DisplayName)))
                app.PackageManager = PackageManagerSource.Winget;
        }
    }

    private static HashSet<string> GetOrRefreshWingetNames()
    {
        lock (CacheLock)
        {
            if (_wingetNames is not null && DateTime.UtcNow - _cacheTime < MinRefreshInterval)
                return _wingetNames;
        }

        var fresh = ListWinget().Select(Normalize).ToHashSet(StringComparer.OrdinalIgnoreCase);

        lock (CacheLock)
        {
            _wingetNames = fresh;
            _cacheTime = DateTime.UtcNow;
            return _wingetNames;
        }
    }

    // A dash/space-only cosmetic difference ("Visual Studio Code" vs.
    // "Visual Studio Code ") shouldn't stop a match, so names are compared
    // case-insensitively with surrounding whitespace trimmed.
    private static string Normalize(string name) => name.Trim();

    private static IEnumerable<string> ListWinget()
    {
        var output = RunCapturingOutput("winget.exe", "list --accept-source-agreements --disable-interactivity");
        if (output is null)
            yield break;

        // winget's output is a plain text table: a header row ("Name  Id
        // Version  ..."), a row of plain dashes spanning the whole table
        // width (not per column — it gives no column boundaries at all),
        // then one data row per package. There's no machine-readable
        // alternative for the full locally-installed list, so the column
        // boundaries are taken from where each header word starts, which
        // lines up with the data rows below because this is a fixed-width
        // table: every column is padded to its widest cell.
        var lines = output.TrimStart('\uFEFF').Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var headerIndex = lines.FindIndex(l => l.StartsWith("Name", StringComparison.Ordinal));
        var dashRowIndex = lines.FindIndex(l => l.Length > 0 && l.All(c => c == '-'));
        if (headerIndex < 0 || dashRowIndex <= headerIndex)
            yield break;

        // The second column's start is all that's needed — only the Name
        // column is read — found as the first run of 2+ spaces after the
        // word "Name" itself.
        var header = lines[headerIndex];
        var gapIndex = header.IndexOf("  ", 4, StringComparison.Ordinal);
        if (gapIndex < 0)
            yield break;

        var nameEnd = gapIndex;
        while (nameEnd < header.Length && header[nameEnd] == ' ')
            nameEnd++;

        for (var i = dashRowIndex + 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var end = Math.Min(nameEnd, line.Length);
            var name = line[..end].Trim();
            if (name.Length > 0)
                yield return name;
        }
    }

    private static string? RunCapturingOutput(string exeName, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(exeName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };

            using var process = Process.Start(psi);
            if (process is null)
                return null;

            var output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(15000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            return process.ExitCode == 0 ? output : null;
        }
        catch
        {
            // winget not reachable headlessly is the common case on a
            // machine without it set up for non-interactive use, not an
            // error.
            return null;
        }
    }
}
