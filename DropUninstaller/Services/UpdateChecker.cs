using System.Diagnostics;
using System.IO;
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
    private const string ReleasesPageUrl = "https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest";

    /// InstallerUrl/InstallerFileName are null when the release has no
    /// attached .exe asset — the only case where accepting the update
    /// falls back to just opening ReleaseUrl in a browser.
    public sealed record UpdateInfo(string Version, string ReleaseUrl, string? InstallerUrl, string? InstallerFileName);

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

            string? installerUrl = null;
            string? installerFileName = null;
            if (doc.RootElement.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsProp.EnumerateArray())
                {
                    var name = asset.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
                    if (name is null || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    installerUrl = asset.TryGetProperty("browser_download_url", out var urlProp2) ? urlProp2.GetString() : null;
                    installerFileName = name;
                    break;
                }
            }

            return new UpdateInfo(latestVersion, htmlUrl ?? ReleasesPageUrl, installerUrl, installerFileName);
        }
        catch
        {
            // No internet, GitHub unreachable, rate-limited, ... — silently
            // skip the check rather than bothering the user about it.
            return null;
        }
    }

    /// Downloads the release's installer to %TEMP% and launches it. The
    /// installer itself (CloseApplications=yes in DropUninstaller.iss)
    /// closes the running app and relaunches it once the update is done —
    /// the caller just needs to shut this instance down right after.
    public static async Task DownloadAndRunInstallerAsync(UpdateInfo update)
    {
        if (string.IsNullOrWhiteSpace(update.InstallerUrl))
            throw new InvalidOperationException(AppLocalization.T("Geen installer gevonden bij deze release.",
                "No installer found in this release."));

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DropUninstaller");

        var fileName = string.IsNullOrWhiteSpace(update.InstallerFileName) ? "DropUninstaller-Setup.exe" : update.InstallerFileName;
        var installerPath = Path.Combine(Path.GetTempPath(), fileName);

        using (var response = await client.GetAsync(update.InstallerUrl))
        {
            response.EnsureSuccessStatusCode();
            await using var fileStream = File.Create(installerPath);
            await response.Content.CopyToAsync(fileStream);
        }

        Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
    }
}
