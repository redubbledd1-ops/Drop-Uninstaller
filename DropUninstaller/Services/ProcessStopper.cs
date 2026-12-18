using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DropUninstaller.Services;

/// Stops an app's processes the way Task Manager's "End task" does: first
/// ask politely, then — only if that didn't work and the user agreed —
/// terminate.
public static class ProcessStopper
{
    /// Sends WM_CLOSE to every top-level window of each process, hidden ones
    /// included. Process.CloseMainWindow only reaches a *visible* main
    /// window, so a tray app (no visible window, e.g. Epic Pen) never got
    /// the request at all and was reported as "won't close". Waits up to
    /// `timeout` for all of them to exit; returns the ones still running.
    public static async Task<List<Process>> CloseGracefullyAsync(IReadOnlyList<Process> processes, TimeSpan timeout)
    {
        var ids = processes.Select(p => p.Id).ToHashSet();
        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var pid);
            if (ids.Contains((int)pid))
                PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);

        return await WaitForExitAsync(processes, timeout);
    }

    /// Waits without asking again — used after CloseGracefullyAsync when the
    /// app is likely showing its own "save changes?" prompt, which a second
    /// WM_CLOSE would only duplicate.
    public static async Task<List<Process>> WaitForExitAsync(IReadOnlyList<Process> processes, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && processes.Any(IsRunning))
            await Task.Delay(250);

        return processes.Where(IsRunning).ToList();
    }

    /// Terminates each process and its child processes. Unsaved work in
    /// them is lost — only called after the user said so. Returns the ones
    /// Windows refused to stop (running as administrator, a protected
    /// service, ...).
    public static async Task<List<Process>> ForceStopAsync(IReadOnlyList<Process> processes)
    {
        var refused = new List<Process>();
        foreach (var process in processes)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Win32Exception)
            {
                refused.Add(process);
            }
            catch (InvalidOperationException)
            {
                // Already exited between the check and the kill — fine.
            }
        }

        // Kill() only requests termination; give Windows a moment.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline && processes.Except(refused).Any(IsRunning))
            await Task.Delay(200);

        refused.AddRange(processes.Except(refused).Where(IsRunning));
        return refused;
    }

    /// Last resort for processes this app can't stop itself: Task Manager,
    /// which can (it asks for administrator rights when needed).
    public static void OpenTaskManager()
    {
        Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
    }

    public static bool IsRunning(Process process)
    {
        try
        {
            process.Refresh();
            return !process.HasExited;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            // Can't query it (elevated): fall back to "is that PID still there".
            try
            {
                using var again = Process.GetProcessById(process.Id);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }

    private const uint WmClose = 0x0010;

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
}
