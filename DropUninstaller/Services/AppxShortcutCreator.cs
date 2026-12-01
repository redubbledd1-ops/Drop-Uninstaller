using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace DropUninstaller.Services;

/// Creates a working desktop shortcut for a Microsoft Store (AppX/MSIX)
/// app. There's no real install folder to point a normal .lnk at — the app
/// only exists as a virtual item under shell:AppsFolder — so this resolves
/// that item's PIDL via SHParseDisplayName and writes it into the shortcut
/// with IShellLinkW/IPersistFile directly, the same way Explorer itself
/// builds a shortcut when you drag a Store app from the Start menu.
public static class AppxShortcutCreator
{
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(StringBuilder pszName, int cchMaxName);
        void SetDescription(string pszName);
        void GetWorkingDirectory(StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory(string pszDir);
        void GetArguments(StringBuilder pszArgs, int cchMaxPath);
        void SetArguments(string pszArgs);
        void GetHotkey(out short wHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int iShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation(StringBuilder pszIconPath, int cchIconPath, out int iIcon);
        void SetIconLocation(string pszIconPath, int iIcon);
        void SetRelativePath(string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath(string pszFile);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

    public static void CreateDesktopShortcut(string appUserModelId, string displayName)
    {
        var hr = SHParseDisplayName($"shell:AppsFolder\\{appUserModelId}", IntPtr.Zero, out var pidl, 0, out _);
        if (hr != 0 || pidl == IntPtr.Zero)
            throw new InvalidOperationException($"App niet gevonden (HRESULT 0x{hr:X8}).");

        try
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetIDList(pidl);

            var safeName = string.Join(" ", displayName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (string.IsNullOrWhiteSpace(safeName))
                safeName = "App";

            var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var lnkPath = Path.Combine(desktop, safeName + ".lnk");

            ((IPersistFile)link).Save(lnkPath, true);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }
}
