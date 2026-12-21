using System.IO;
using System.Text;

namespace DropUninstaller.Services;

/// Unexpected errors used to end the app without a word — on someone else's
/// PC there was no way to find out what went wrong. They're now appended to
/// %APPDATA%\DropUninstaller\error.log, with enough context (version, OS)
/// for a bug report. Kept small: once over MaxBytes the oldest half goes.
public static class ErrorLog
{
    public static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "DropUninstaller", "error.log");

    private const long MaxBytes = 512 * 1024;
    private static readonly object Gate = new();

    public static void Write(Exception ex, string source)
    {
        try
        {
            var text = new StringBuilder()
                .AppendLine($"=== {DateTime.Now:yyyy-MM-dd HH:mm:ss} ({source})")
                .AppendLine($"Version {typeof(ErrorLog).Assembly.GetName().Version}, {Environment.OSVersion}, " +
                            $"{System.Runtime.InteropServices.RuntimeInformation.OSArchitecture}, " +
                            $"{System.Globalization.CultureInfo.CurrentUICulture.Name}")
                .AppendLine(ex.ToString())
                .AppendLine()
                .ToString();

            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxBytes)
                {
                    var old = File.ReadAllText(LogPath);
                    File.WriteAllText(LogPath, old[(old.Length / 2)..]);
                }
                File.AppendAllText(LogPath, text);
            }
        }
        catch
        {
            // Logging must never become the next error.
        }
    }
}
