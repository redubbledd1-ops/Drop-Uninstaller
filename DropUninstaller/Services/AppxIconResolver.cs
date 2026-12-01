using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DropUninstaller.Services;

/// UWP/MSIX apps ship their icon as a PNG asset declared in AppxManifest.xml
/// (Square44x44Logo/Square150x150Logo), not as an icon resource embedded in
/// an .exe the way Win32 apps do — AppIconResolver's "find an .exe and pull
/// its icon" approach can't see this at all, which is why most Store apps
/// showed no icon in the Applications list.
public static class AppxIconResolver
{
    public static string? ResolveLogoPath(string installLocation)
    {
        try
        {
            var manifestPath = Path.Combine(installLocation, "AppxManifest.xml");
            if (!File.Exists(manifestPath))
                return null;

            var doc = XDocument.Load(manifestPath);
            var visualElements = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            var logo = visualElements?.Attributes().FirstOrDefault(a => a.Name.LocalName == "Square44x44Logo")?.Value
                ?? visualElements?.Attributes().FirstOrDefault(a => a.Name.LocalName == "Square150x150Logo")?.Value;
            if (string.IsNullOrWhiteSpace(logo))
                return null;

            var basePath = Path.Combine(installLocation, logo.Replace('/', '\\'));
            if (File.Exists(basePath))
                return basePath;

            var dir = Path.GetDirectoryName(basePath);
            if (dir is null || !Directory.Exists(dir))
                return null;

            var baseName = Path.GetFileNameWithoutExtension(basePath);
            var ext = Path.GetExtension(basePath);

            // The manifest names a bare file ("Square44x44Logo.png") but the
            // actual shipped assets carry a scale/targetsize/theme suffix
            // instead ("Square44x44Logo.scale-200.png") — pick the
            // highest-resolution variant that's actually on disk.
            return Directory.EnumerateFiles(dir, baseName + "*" + ext)
                .OrderByDescending(ExtractSizeHint)
                .FirstOrDefault();
        }
        catch
        {
            // Corrupt/unreadable manifest, ACL-restricted package folder, ... —
            // the caller falls back to its other icon sources.
            return null;
        }
    }

    private static int ExtractSizeHint(string fileName)
    {
        var match = Regex.Match(fileName, @"scale-(\d+)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var scale))
            return scale;

        match = Regex.Match(fileName, @"targetsize-(\d+)");
        if (match.Success && int.TryParse(match.Groups[1].Value, out var size))
            return size;

        return 100;
    }
}
