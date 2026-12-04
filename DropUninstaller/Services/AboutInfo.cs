using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace DropUninstaller.Services;

/// The intro text on Settings > About comes from the first paragraph of the
/// repository README on GitHub, so it never has to be edited in two places.
/// The last good copy is cached in %APPDATA% so About also works offline.
public static class AboutInfo
{
    private const string ReadmeApiUrl = "https://api.github.com/repos/redubbledd1-ops/Drop-Uninstaller/readme";

    public const string Fallback =
        "Drop Uninstaller is a Windows app that uninstalls a program by simply dragging it onto the window (or its icon). " +
        "Drop a shortcut or .exe of an installed program onto it, and the app finds the matching registry installation " +
        "and launches its uninstaller for you.";

    private static string CachePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DropUninstaller", "about-intro.txt");

    public static string LoadCachedOrFallback()
    {
        try
        {
            if (File.Exists(CachePath))
            {
                var text = File.ReadAllText(CachePath).Trim();
                if (text.Length > 0)
                    return text;
            }
        }
        catch
        {
            // Fall through to the built-in text.
        }

        return Fallback;
    }

    /// Null when GitHub can't be reached or the README has no intro paragraph.
    public static async Task<string?> FetchAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DropUninstaller");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github.raw");

            using var response = await client.GetAsync(ReadmeApiUrl);
            if (!response.IsSuccessStatusCode)
                return null;

            var intro = ExtractIntro(await response.Content.ReadAsStringAsync());
            if (intro is null)
                return null;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
                File.WriteAllText(CachePath, intro);
            }
            catch
            {
                // Caching is optional.
            }

            return intro;
        }
        catch
        {
            return null;
        }
    }

    /// First plain paragraph after the "# Title" line — skipping the download
    /// link/badge lines, lists, quotes, tables and sub-headings.
    internal static string? ExtractIntro(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var seenTitle = false;
        var paragraph = new List<string>();

        foreach (var raw in lines)
        {
            var line = raw.Trim();

            if (!seenTitle)
            {
                if (line.StartsWith("# "))
                    seenTitle = true;
                continue;
            }

            if (line.Length == 0)
            {
                if (paragraph.Count > 0)
                    break;
                continue;
            }

            // A heading ends the intro; other non-prose lines are skipped.
            if (line.StartsWith('#'))
            {
                if (paragraph.Count > 0)
                    break;
                continue;
            }

            if (paragraph.Count == 0 &&
                (line.StartsWith('[') || line.StartsWith("![") || line.StartsWith('<') ||
                 line.StartsWith('-') || line.StartsWith('*') || line.StartsWith('>') || line.StartsWith('|')))
                continue;

            paragraph.Add(line);
        }

        if (paragraph.Count == 0)
            return null;

        var text = string.Join(" ", paragraph);
        text = Regex.Replace(text, @"\[([^\]]+)\]\([^)]*\)", "$1");
        text = text.Replace("**", "").Replace("__", "").Replace("`", "");
        return text.Trim();
    }
}
