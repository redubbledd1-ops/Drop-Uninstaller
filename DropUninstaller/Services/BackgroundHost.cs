using System.IO;
using System.Threading;
using Microsoft.Win32;

namespace DropUninstaller.Services;

/// The plumbing behind the optional background service (Settings > Background
/// service): one instance keeps running in the system tray (see TrayService)
/// and does the periodic work — auto delete, the Recycle Bin icon. This class
/// takes care of
///  - "who is the background instance": a named mutex that only that instance
///    holds, so a second plain launch can find it and just bring its window
///    forward instead of opening another copy;
///  - starting that instance with Windows (HKCU Run key, "--background", so
///    no window pops up at login).
/// With the setting off none of this does anything and the app behaves as
/// before (every launch is its own instance).
public static class BackgroundHost
{
    public const string BackgroundArg = "--background";

    private const string ActiveMutexName = @"Local\DropUninstaller.BackgroundActive";
    private const string ShowEventName = @"Local\DropUninstaller.ShowWindow";
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "DropUninstaller";

    private static Mutex? _activeMutex;
    private static EventWaitHandle? _showEvent;
    private static ManualResetEvent? _stopEvent;
    private static Thread? _listener;

    /// True when ANOTHER process is currently the background instance.
    public static bool IsRunningElsewhere()
    {
        if (_activeMutex is not null)
            return false;

        try
        {
            if (Mutex.TryOpenExisting(ActiveMutexName, out var existing))
            {
                existing.Dispose();
                return true;
            }
        }
        catch
        {
            // Treat "can't tell" as "not running".
        }

        return false;
    }

    /// Asks the background instance to show its window.
    public static void RequestShowExisting()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowEventName, out var handle))
            {
                using (handle)
                    handle.Set();
            }
        }
        catch
        {
            // Nothing sensible to do — the launch just does nothing.
        }
    }

    /// Takes the background-instance role. Returns false when another
    /// process already has it. onShowRequested is called on a worker thread
    /// whenever another launch asks for the window — marshal to the UI thread.
    public static bool TryBecomeOwner(Action onShowRequested)
    {
        if (_activeMutex is not null)
            return true;

        try
        {
            var mutex = new Mutex(false, ActiveMutexName, out var createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return false;
            }

            _activeMutex = mutex;
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            _stopEvent = new ManualResetEvent(false);

            var show = _showEvent;
            var stop = _stopEvent;
            _listener = new Thread(() =>
            {
                var handles = new WaitHandle[] { show, stop };
                while (WaitHandle.WaitAny(handles) == 0)
                {
                    try { onShowRequested(); } catch { }
                }
            })
            {
                IsBackground = true,
                Name = "DropUninstaller background listener"
            };
            _listener.Start();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// Gives the background-instance role up again (setting turned off, or
    /// the app is closing).
    public static void Release()
    {
        try
        {
            _stopEvent?.Set();
            _listener?.Join(500);
        }
        catch
        {
        }

        _showEvent?.Dispose();
        _stopEvent?.Dispose();
        _activeMutex?.Dispose();
        _showEvent = null;
        _stopEvent = null;
        _activeMutex = null;
        _listener = null;
    }

    /// Adds/removes the "start with Windows" entry (current user, no admin
    /// rights needed). Rewritten on every launch with the service on, so it
    /// follows the exe if the install location ever changes.
    public static void SetAutostart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath);

            if (enabled)
            {
                var exe = Environment.ProcessPath;

                // A build run straight from the project folder
                // (dotnet run / bin\Release) must not become the login
                // program — only the installed copy registers itself.
                if (string.IsNullOrEmpty(exe) || IsDevBuild(exe))
                    return;

                key.SetValue(RunValueName, $"\"{exe}\" {BackgroundArg}");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Best effort — the service still works, it just won't start at login.
        }
    }

    internal static bool IsDevBuild(string exePath)
    {
        var p = exePath.Replace('/', '\\');
        return p.Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase)
            || p.Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase);
    }
}
