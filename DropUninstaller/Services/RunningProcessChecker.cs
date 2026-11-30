using System.Diagnostics;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed class RunningProcessChecker
{
    /// Looks for a running process whose main module lives under the app's
    /// InstallLocation/DisplayIcon/UninstallString folder. Best-effort: processes
    /// we're not allowed to inspect (access denied, already exited) are skipped.
    public Process? FindRunningProcess(InstalledApp app)
    {
        var referenceFolder = PathHelpers.GetReferenceFolder(app);
        if (referenceFolder is null)
            return null;

        foreach (var process in Process.GetProcesses())
        {
            string? modulePath;
            try
            {
                modulePath = process.MainModule?.FileName;
            }
            catch
            {
                continue;
            }

            var processFolder = PathHelpers.GetFolder(modulePath);
            if (processFolder is not null && PathHelpers.IsSameOrAncestorFolder(referenceFolder, processFolder))
                return process;
        }

        return null;
    }
}
