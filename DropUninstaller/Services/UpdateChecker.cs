using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace DropUninstaller.Services;

/// Checks GitHub's "latest release" API against the running build's own
/// version (DropUninstaller.csproj's <Version>, kept in lockstep with
/// installer/DropUninstaller.iss on every release). Only ever called on a
/// normal app launch (see MainWindow's constructor) — never on the quick
/// drop-onto-icon uninstall/delete path, so it can't get in the way of
/// that.
public static class UpdateChecker
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/redubbledd1-ops/Drop-Uninstaller/releases/latest";

    public sealed record UpdateInfo(string Version, string DownloadUrl);

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static async Task<UpdateInfo?> CheckForUpdateAsync()
    {
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DropUninstaller");

            using var response = await client.GetAsync(LatestReleaseApiUrl);
            if (!response.IsSuccessStatusCode)
                return null;

            using var stream = await response.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);

            var tagName = doc.RootElement.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(tagName))
                return null;

            var latestVersion = tagName.TrimStart('v', 'V');
            if (!Version.TryParse(latestVersion, out var latestParsed) || !Version.TryParse(CurrentVersion, out var currentParsed))
                return null;
            if (latestParsed <= currentParsed)
                return null;

            var htmlUrl = doc.RootElement.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() : null;
            return new UpdateInfo(latestVersion, htmlUrl ?? "https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest");
        }
        catch
        {
            // No internet, GitHub unreachable, rate-limited, ... — silently
            // skip the check rather than bothering the user about it.
            return null;
        }
    }
}
