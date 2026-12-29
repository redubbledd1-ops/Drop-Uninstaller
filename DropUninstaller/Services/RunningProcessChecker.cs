using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed class RunningProcessChecker
{
    /// Every running process whose executable lives under the app's
    /// InstallLocation/DisplayIcon/UninstallString folder — all of them, not
    /// just the first: a tray app, its updater and its helper processes all
    /// have to be gone before the uninstaller can replace/delete their files.
    ///
    /// extraFolders: more folders of the same program (see ProgramFamily) —
    /// for a bundle the visible entry only points at an installer cache,
    /// while the program runs from its hidden MSI part's folder.
    public List<Process> FindRunningProcesses(InstalledApp app, IEnumerable<string>? extraFolders = null)
    {
        var result = new List<Process>();
        var roots = new List<string>();
        var exact = new List<string>();

        var referenceFolder = PathHelpers.GetReferenceFolder(app);
        if (referenceFolder is not null && IsAppOwnFolder(referenceFolder))
        {
            roots.Add(referenceFolder);

            // The folder right above also counts when it's still the app's own:
            // an icon or uninstaller often sits in a subfolder ("...\Dell
            // Display Manager 2\Icon") while the program runs one level up.
            var parent = System.IO.Path.GetDirectoryName(referenceFolder);
            if (parent is not null && IsAppOwnFolder(parent))
                exact.Add(parent);
        }

        foreach (var folder in extraFolders ?? Array.Empty<string>())
        {
            var normalized = PathHelpers.NormalizeFolder(folder);
            if (normalized is not null && IsAppOwnFolder(normalized) && !roots.Contains(normalized))
                roots.Add(normalized);
        }

        if (roots.Count == 0)
            return result;

        var ownId = Environment.ProcessId;
        foreach (var process in Process.GetProcesses())
        {
            if (process.Id == ownId)
                continue;

            // Only processes inside the app's folders (or its own parent,
            // above). A process further up (explorer.exe in C:\Windows for
            // an MSI app's C:\Windows\Installer\{GUID} icon) is not the app.
            var processFolder = PathHelpers.GetFolder(GetExecutablePath(process));
            if (processFolder is not null &&
                (roots.Any(root => processFolder == root || processFolder.StartsWith(root + "\\", StringComparison.Ordinal)) ||
                 exact.Contains(processFolder)))
                result.Add(process);
            else
                process.Dispose();
        }

        return result;
    }

    private static readonly HashSet<string> ContainerFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Program Files", "Program Files (x86)", "Programs", "Common Files", "ProgramData",
        "AppData", "Local", "Roaming", "LocalLow", "Users", "Games", "Apps", "Software", "Tools",
    };

    /// Whether the folder the app was traced to is really its own, and not
    /// one shared by many programs: the reference folder falls back to the
    /// uninstaller's or icon's folder when there is no InstallLocation,
    /// which for MSI-installed and system components is C:\Windows\System32
    /// (svchost, explorer, ... would all count as "the app"), and some
    /// installers record a bare "D:\Program Files (x86)\" as their location.
    internal static bool IsAppOwnFolder(string folder)
    {
        if (ProtectedPaths.IsProtected(folder))
            return false;

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        if (!string.IsNullOrEmpty(windows) &&
            (folder.Equals(windows, StringComparison.OrdinalIgnoreCase) ||
             folder.StartsWith(windows + "\\", StringComparison.OrdinalIgnoreCase)))
            return false;

        var leaf = System.IO.Path.GetFileName(folder.TrimEnd('\\'));
        return !string.IsNullOrEmpty(leaf) && !ContainerFolderNames.Contains(leaf);
    }

    // Process.MainModule needs PROCESS_VM_READ, which a normal-user app
    // doesn't get on a process running as administrator — so those were
    // silently missed before. QueryFullProcessImageName only needs
    // PROCESS_QUERY_LIMITED_INFORMATION, which works for them too.
    private static string? GetExecutablePath(Process process)
    {
        IntPtr handle;
        try
        {
            handle = OpenProcess(ProcessQueryLimitedInformation, false, process.Id);
        }
        catch
        {
            return null;
        }

        if (handle == IntPtr.Zero)
            return null;

        try
        {
            var buffer = new StringBuilder(1024);
            var size = buffer.Capacity;
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private const uint ProcessQueryLimitedInformation = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder exeName, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
