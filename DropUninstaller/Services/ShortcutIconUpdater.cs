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
                }
                catch
                {
                    // One shortcut we can't read or write (e.g. the all-users
                    // desktop without admin rights) shouldn't stop the rest.
                }
            }

            if (changed)
            {
                // Make Explorer drop its cached icons so the new one shows.
                SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST | SHCNF_FLUSH, IntPtr.Zero, IntPtr.Zero);
            }

            return changed;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> FindShortcuts()
    {
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        };

        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(folder, "*.lnk", SearchOption.AllDirectories).ToList();
            }
            catch
            {
                continue;
            }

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

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;
    private const uint SHCNF_FLUSH = 0x1000;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
