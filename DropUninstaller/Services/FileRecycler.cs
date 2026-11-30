using System.Runtime.InteropServices;

namespace DropUninstaller.Services;

/// Moves an arbitrary file or folder to the Recycle Bin (undoable), instead
/// of permanently deleting it, for files dropped onto the app that don't
/// look like an installed program.
public static class FileRecycler
{
    private const int FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public int wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCT fileOp);

    public static void RecycleToBin(string path)
    {
        // pFrom must be double-null-terminated.
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + '\0' + '\0',
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
        };

        var result = SHFileOperationW(ref op);
        if (result != 0 || op.fAnyOperationsAborted)
            throw new InvalidOperationException($"SHFileOperationW gaf foutcode {result} terug.");
    }
}
