using System.IO;

namespace DropUninstaller.Services;

/// Picks a Segoe MDL2 Assets glyph by file extension, so deleted items show
/// a type-appropriate icon (folder/zip/image/app) instead of one generic
/// document icon for everything.
public static class FileTypeIcon
{
    public static string GetGlyph(string name, string path)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();

        if (ext.Length == 0)
            return string.IsNullOrEmpty(path) || Directory.Exists(path) ? "" : "";

        return ext switch
        {
            // Archives
            ".zip" or ".rar" or ".7z" or ".cab" or ".tar" or ".gz" or ".tgz" or ".bz2" or ".xz" => "",

            // Images
            ".jpg" or ".jpeg" or ".png" or ".gif" or ".bmp" or ".webp" or ".ico" or ".tiff" or ".tif"
                or ".svg" or ".heic" or ".avif" or ".raw" => "",

            // Programs/installers
            ".exe" or ".msi" or ".lnk" or ".bat" or ".cmd" or ".com" or ".scr" or ".appx" or ".msix" or ".jar" => "",

            // Audio
            ".mp3" or ".wav" or ".flac" or ".aac" or ".wma" or ".m4a" or ".ogg" or ".opus" or ".mid" or ".midi" => "",

            // Video
            ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" or ".m4v" or ".mpg" or ".mpeg" => "",

            // Web markup/style — the actual browser-facing files, kept
            // visually distinct from general-purpose code/scripts below.
            ".html" or ".htm" or ".css" or ".scss" or ".sass" or ".less" or ".xaml" => "",

            // Code/scripts/config
            ".cs" or ".js" or ".jsx" or ".ts" or ".tsx" or ".py" or ".java" or ".cpp" or ".c" or ".h" or ".hpp"
                or ".json" or ".xml" or ".yml" or ".yaml" or ".ps1" or ".psm1" or ".sh" or ".php" or ".rb"
                or ".go" or ".rs" or ".sql" or ".swift" or ".kt" or ".lua" or ".pl" or ".vb" or ".toml"
                or ".ini" or ".cfg" or ".conf" => "",

            // Plain text/documents (.txt, office files, ...) and anything
            // else unrecognized both get this lined-page look — there's no
            // reliably distinct MDL2 glyph for "unknown file type" anyway,
            // and a generic document is a reasonable default either way.
            _ => ""
        };
    }
}
