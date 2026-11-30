using System.Runtime.InteropServices;
using System.IO;
using DropUninstaller.Models;

namespace DropUninstaller.Services;

public sealed class ShortcutResolver
{
    // Shell32 IShellLinkW — avoids a WScript.Shell COM dependency.
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath(System.Text.StringBuilder pszFile, int cchMaxPath, IntPtr pfd, uint fFlags);
        void GetIDList(out IntPtr ppidl);
        void SetIDList(IntPtr pidl);
        void GetDescription(System.Text.StringBuilder pszName, int cchMaxName);
        void SetDescription(string pszName);
        void GetWorkingDirectory(System.Text.StringBuilder pszDir, int cchMaxPath);
        void SetWorkingDirectory(string pszDir);
        void GetArguments(System.Text.StringBuilder pszArgs, int cchMaxPath);
        void SetArguments(string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation(System.Text.StringBuilder pszIconPath, int cchIconPath, out int piIcon);
        void SetIconLocation(string pszIconPath, int iIcon);
        void SetRelativePath(string pszPathRel, uint dwReserved);
        void Resolve(IntPtr hwnd, uint fFlags);
        void SetPath(string pszFile);
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink;

    public IReadOnlyList<ShortcutInfo> ScanStartMenu()
    {
        var dirs = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
        };

        var results = new List<ShortcutInfo>();
        foreach (var dir in dirs.Distinct().Where(Directory.Exists))
        {
            foreach (var lnkPath in Directory.EnumerateFiles(dir, "*.lnk", SearchOption.AllDirectories))
            {
                try
                {
                    results.Add(Resolve(lnkPath));
                }
                catch (COMException)
                {
                    // Corrupt or inaccessible shortcut — skip rather than abort the scan.
                }
            }
        }
        return results;
    }

    public ShortcutInfo Resolve(string lnkPath)
    {
        var link = (IShellLinkW)new ShellLink();
        ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(lnkPath, 0);

        var target = new System.Text.StringBuilder(260);
        link.GetPath(target, target.Capacity, IntPtr.Zero, 0);

        var args = new System.Text.StringBuilder(1024);
        link.GetArguments(args, args.Capacity);

        var workingDir = new System.Text.StringBuilder(260);
        link.GetWorkingDirectory(workingDir, workingDir.Capacity);

        var icon = new System.Text.StringBuilder(260);
        link.GetIconLocation(icon, icon.Capacity, out _);

        return new ShortcutInfo
        {
            LnkPath = lnkPath,
            TargetPath = target.ToString(),
            Arguments = args.ToString(),
            WorkingDirectory = workingDir.ToString(),
            IconLocation = icon.ToString()
        };
    }
}
