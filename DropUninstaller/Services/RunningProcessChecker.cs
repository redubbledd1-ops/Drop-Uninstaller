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
    public List<Process> FindRunningProcesses(InstalledApp app)
    {
        var result = new List<Process>();
        var referenceFolder = PathHelpers.GetReferenceFolder(app);
        if (referenceFolder is null)
            return result;

        var ownId = Environment.ProcessId;
        foreach (var process in Process.GetProcesses())
        {
            if (process.Id == ownId)
                continue;

            var processFolder = PathHelpers.GetFolder(GetExecutablePath(process));
            if (processFolder is not null && PathHelpers.IsSameOrAncestorFolder(referenceFolder, processFolder))
                result.Add(process);
            else
                process.Dispose();
        }

        return result;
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
