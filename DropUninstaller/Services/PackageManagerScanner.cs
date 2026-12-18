using System.Diagnostics;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

/// Enriches already-found registry/Appx entries with "this is actually
/// managed by winget/Chocolatey" — it does not find apps on its own, since
/// almost everything winget or Chocolatey installs still writes a normal
/// Uninstall registry key (RegistryUninstallScanner already finds those);
/// this only answers "which of them" so a later feature (e.g. preferring
/// `winget uninstall`/`choco uninstall`) has something to go on.
///
/// Shelling out to winget.exe/choco.exe takes a second or more each, so this
/// is cached and refreshed on its own schedule (see MinRefreshInterval),
/// independent of the registry rescan's much tighter interval.
public static class PackageManagerScanner
{
    private static readonly TimeSpan MinRefreshInterval = TimeSpan.FromMinutes(5);

    private static readonly object CacheLock = new();
    private static Dictionary<string, PackageManagerSource>? _cache;
    private static DateTime _cacheTime = DateTime.MinValue;

    /// Stamps PackageManager on every app whose DisplayName matches a name
    /// reported by `winget list` / `choco list`. Safe to call often — the
    /// expensive part only actually runs once per MinRefreshInterval.
    public static void Annotate(IEnumerable<InstalledApp> apps)
    {
        var byName = GetOrRefreshCache();
        if (byName.Count == 0)
            return;

        foreach (var app in apps)
        {
            if (byName.TryGetValue(Normalize(app.DisplayName), out var source))
                app.PackageManager = source;
        }
    }

    private static Dictionary<string, PackageManagerSource> GetOrRefreshCache()
    {
        lock (CacheLock)
        {
            if (_cache is not null && DateTime.UtcNow - _cacheTime < MinRefreshInterval)
                return _cache;
        }

        // Run the two CLIs outside the lock — neither depends on the other,
        // and there's no need to block a concurrent caller on both finishing.
        var fresh = new Dictionary<string, PackageManagerSource>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in ListWinget())
            fresh[Normalize(name)] = PackageManagerSource.Winget;
        foreach (var name in ListChocolatey())
            fresh.TryAdd(Normalize(name), PackageManagerSource.Chocolatey);

        lock (CacheLock)
        {
            _cache = fresh;
            _cacheTime = DateTime.UtcNow;
            return _cache;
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

    private static IEnumerable<string> ListChocolatey()
    {
        // `-r` is Chocolatey's own "limit output" switch: one
        // "name|version" line per package, nothing else — no table to
        // parse, unlike winget.
        var output = RunCapturingOutput("choco.exe", "list --local-only -r");
        if (output is null)
            yield break;

        foreach (var line in output.Split('\n'))
        {
            var trimmed = line.TrimEnd('\r');
            var separator = trimmed.IndexOf('|');
            var name = separator >= 0 ? trimmed[..separator] : trimmed;
            if (!string.IsNullOrWhiteSpace(name))
                yield return name.Trim();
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
            // Neither CLI installed is the common case, not an error — most
            // machines have neither winget's full feature set reachable
            // headlessly nor Chocolatey installed at all.
            return null;
        }
    }
}
