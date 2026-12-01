using System.Diagnostics;
using System.Linq;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT fileOp);

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_NOERRORUI = 0x0400;

    /// Permanently deletes specific files already sitting in the Recycle
    /// Bin, matched by their $Recycle.Bin path. Unlike the verb-matching
    /// approach (RecycleBinActions, used for Restore — there's no API
    /// equivalent for that), this goes through the same reliable Win32 Shell
    /// API as Empty() above instead of hunting for a locale-specific
    /// "delete" verb on each item, which turned out not to actually remove
    /// anything in practice.
    public void DeletePermanently(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0)
            return;

        // SHFileOperation wants the path list as one string, each entry
        // null-terminated, with an extra trailing null marking the end.
        var pFrom = string.Join('\0', list) + "\0\0";

        var fileOp = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = pFrom,
            // No FOF_ALLOWUNDO — that's what makes this a permanent delete
            // instead of moving the already-recycled file back into the bin.
            fFlags = (ushort)(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI)
        };

        var result = SHFileOperationW(ref fileOp);
        if (result != 0)
            throw new InvalidOperationException($"SHFileOperationW gaf foutcode {result} terug.");
    }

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
