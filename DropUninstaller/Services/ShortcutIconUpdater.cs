using System.IO;
using System.Runtime.InteropServices;
using System.Windows;

namespace DropUninstaller.Services;

/// Keeps the icon of Drop Uninstaller's own desktop / Start menu shortcuts in
/// step with the Recycle Bin icon (see BinIcon). Windows reads a shortcut's
/// icon from the .lnk file, so while the app runs we rewrite the icon
/// location of every shortcut that points at this exe. With the setting off
/// (or the bin "filled") the shortcut goes back to the exe's own icon.
public static class ShortcutIconUpdater
{
    // Call from an STA thread (it uses the WScript.Shell COM object).
    // Returns true when at least one shortcut was changed.
    public static bool Apply(BinIconState state)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                return false;

            Log($"Applying {state} for {exe}");

            var wantedIcon = state switch
            {
                BinIconState.Empty => ExtractIcon("app-empty.ico", "bin-empty.ico"),
                BinIconState.Overflow => ExtractIcon("app-overflow.ico", "bin-overflow.ico"),
                _ => exe
            };
            if (wantedIcon is null)
                return false;

            var wantedLocation = wantedIcon + ",0";

            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
                return false;

            dynamic shell = Activator.CreateInstance(shellType)!;
            var changed = false;

            foreach (var lnk in FindShortcuts())
            {
                try
                {
                    dynamic shortcut = shell.CreateShortcut(lnk);

                    string target = shortcut.TargetPath ?? "";
                    if (!string.Equals(Path.GetFullPath(target), Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))
                        continue;

                    string current = shortcut.IconLocation ?? "";
                    if (string.Equals(current, wantedLocation, StringComparison.OrdinalIgnoreCase))
                        continue;

                    shortcut.IconLocation = wantedLocation;
                    shortcut.Save();
                    changed = true;
                    Log($"Updated {lnk} -> {wantedLocation}");
                }
                catch (Exception ex)
                {
                    // One shortcut we can't read or write (e.g. the all-users
                    // desktop without admin rights) shouldn't stop the rest.
                    Log($"Could not update {lnk}: {ex.Message}");
                }
            }

            if (changed)
            {
                // Make Explorer drop its cached icons so the new one shows.
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);
            }

            return changed;
        }
        catch (Exception ex)
        {
            Log($"Failed: {ex}");
            return false;
        }
    }

    private static IEnumerable<string> FindShortcuts()
    {
        // Desktops: top level only (a recursive walk would crawl through
        // every project folder lying on the desktop). Start menu: recursive,
        // because shortcuts usually sit in a subfolder there.
        var places = new (string Folder, bool Recurse)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), false),
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), true),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), true)
        };

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (folder, recurse) in places)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder) || !seen.Add(folder))
                continue;

            List<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = recurse,
                    IgnoreInaccessible = true
                }).ToList();
            }
            catch (Exception ex)
            {
                Log($"Could not list {folder}: {ex.Message}");
                continue;
            }

            Log($"{folder}: {files.Count} shortcut(s)");

            foreach (var file in files)
                yield return file;
        }
    }

    // A shortcut needs a real .ico file on disk, but ours live inside the
    // exe — copy them out once to %APPDATA%\DropUninstaller\icons.
    private static string? ExtractIcon(string resourceName, string fileName)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DropUninstaller", "icons");
            Directory.CreateDirectory(dir);

            var path = Path.Combine(dir, fileName);

            var info = Application.GetResourceStream(new Uri($"pack://application:,,,/Assets/{resourceName}", UriKind.Absolute));
            if (info is null)
                return null;

            using var source = info.Stream;
            if (File.Exists(path) && new FileInfo(path).Length == source.Length)
                return path;

            using var target = File.Create(path);
            source.CopyTo(target);
            return path;
        }
        catch
        {
            return null;
        }
    }

    // Small log next to settings.json so it's easy to see what happened
    // (%APPDATA%\DropUninstaller\icon-log.txt). Kept short: starts over at 100 KB.
    internal static void Log(string message)
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DropUninstaller", "icon-log.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (File.Exists(path) && new FileInfo(path).Length > 100_000)
                File.Delete(path);

            File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never break anything.
        }
    }

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_FLUSH = 0x1000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
