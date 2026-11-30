using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DropUninstaller.Services;

public sealed class RecycleBinService
{
    [Flags]
    private enum RecycleFlags : uint
    {
        SHERB_NOCONFIRMATION = 0x00000001,
        SHERB_NOPROGRESSUI = 0x00000002,
        SHERB_NOSOUND = 0x00000004
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    public void Open() => Process.Start(new ProcessStartInfo
    {
        FileName = "explorer.exe",
        Arguments = "shell:RecycleBinFolder",
        UseShellExecute = true
    });

    /// Empties the Recycle Bin for all drives. The caller is responsible for
    /// confirming with the user first — this permanently deletes the contents.
    public void Empty()
    {
        // We already showed our own confirm dialog, so suppress Explorer's.
        const uint flags = (uint)(RecycleFlags.SHERB_NOCONFIRMATION | RecycleFlags.SHERB_NOSOUND);
        var hr = SHEmptyRecycleBinW(IntPtr.Zero, null, flags);

        // 0 = success, -2147418113 (0x8000FFFF) = bin was already empty on some
        // Windows versions — not a real error, everything else is.
        if (hr != 0 && hr != unchecked((int)0x8000FFFF))
            throw new InvalidOperationException($"SHEmptyRecycleBinW gaf HRESULT 0x{hr:X8} terug.");
    }
}
