using System.Runtime.InteropServices;

namespace DropUninstaller.Services;

/// Opens the native Windows "Properties" dialog for a file or folder — the
/// same dialog Explorer's own right-click "Properties" shows, including for
/// an item still sitting inside $Recycle.Bin.
public static class ShellProperties
{
    private const uint ShopFilePath = 0x2;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SHObjectProperties(IntPtr hwnd, uint shopObjectType, string pszObject, string? pszPage);

    public static bool Show(IntPtr ownerHandle, string path) =>
        SHObjectProperties(ownerHandle, ShopFilePath, path, null);
}
