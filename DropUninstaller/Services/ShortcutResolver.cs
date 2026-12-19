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

    /// Just the target path, read straight from the .lnk file's LinkInfo
    /// block ([MS-SHLLINK] 2.3) instead of through IShellLink, which costs
    /// 15-45 ms per shortcut — too slow to sweep every desktop and Start
    /// menu shortcut after an uninstall. Falls back to Resolve() for the
    /// shortcuts this can't read (no LinkInfo, e.g. MSI-advertised ones, or
    /// a non-ASCII path stored only in the ANSI code page). Also falls back
    /// when the stored path doesn't exist: LinkInfo keeps the path as it
    /// was when the shortcut was made (another user's profile, a moved
    /// folder), which the shell corrects through the link's relative path —
    /// a shortcut must never look broken only because of that.
    public string ResolveTargetPath(string lnkPath)
    {
        try
        {
            if (TryReadLinkInfoPath(File.ReadAllBytes(lnkPath)) is { } fast &&
                (!IsOnAvailableLocalDrive(fast) || File.Exists(fast) || Directory.Exists(fast)))
                return fast;
        }
        catch (IOException)
        {
            throw;
        }
        catch
        {
            // malformed — let the shell try
        }

        return Resolve(lnkPath).TargetPath;
    }

    private readonly Dictionary<string, bool> _driveAvailable = new(StringComparer.OrdinalIgnoreCase);

    /// False for network (UNC) paths and drive letters that aren't there
    /// right now (an unplugged USB disk): nothing can be concluded about
    /// such a target, and probing it — or asking the shell to — can hang
    /// for many seconds. Cached per resolver instance.
    public bool IsOnAvailableLocalDrive(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || !Path.IsPathFullyQualified(path))
            return false;

        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
            return false;

        if (!_driveAvailable.TryGetValue(root, out var ok))
        {
            try
            {
                var drive = new DriveInfo(root);
                ok = drive.IsReady && drive.DriveType is DriveType.Fixed or DriveType.Removable;
            }
            catch
            {
                ok = false;
            }
            _driveAvailable[root] = ok;
        }
        return ok;
    }

    private static string? TryReadLinkInfoPath(byte[] b)
    {
        const int HeaderSize = 0x4C;
        if (b.Length < HeaderSize || BitConverter.ToInt32(b, 0) != HeaderSize)
            return null;

        var flags = BitConverter.ToUInt32(b, 0x14);
        const uint HasLinkTargetIdList = 0x1, HasLinkInfo = 0x2;
        if ((flags & HasLinkInfo) == 0)
            return null;

        var pos = HeaderSize;
        if ((flags & HasLinkTargetIdList) != 0)
            pos += 2 + BitConverter.ToUInt16(b, pos);

        if (pos + 0x1C > b.Length)
            return null;

        var infoSize = BitConverter.ToInt32(b, pos);
        var infoHeaderSize = BitConverter.ToInt32(b, pos + 4);
        var infoFlags = BitConverter.ToUInt32(b, pos + 8);
        if (pos + infoSize > b.Length || (infoFlags & 0x1) == 0) // VolumeIDAndLocalBasePath
            return null;

        string? basePath, suffix;
        if (infoHeaderSize >= 0x24)
        {
            basePath = ReadUnicode(b, pos + BitConverter.ToInt32(b, pos + 0x1C), pos + infoSize);
            suffix = ReadUnicode(b, pos + BitConverter.ToInt32(b, pos + 0x20), pos + infoSize);
        }
        else
        {
            basePath = ReadAscii(b, pos + BitConverter.ToInt32(b, pos + 0x10), pos + infoSize);
            suffix = ReadAscii(b, pos + BitConverter.ToInt32(b, pos + 0x18), pos + infoSize);
        }

        if (string.IsNullOrEmpty(basePath) || suffix is null)
            return null;

        return basePath + suffix;
    }

    private static string? ReadUnicode(byte[] b, int start, int end)
    {
        if (start <= 0 || start >= end)
            return null;
        var i = start;
        while (i + 1 < end && (b[i] != 0 || b[i + 1] != 0))
            i += 2;
        return System.Text.Encoding.Unicode.GetString(b, start, i - start);
    }

    /// The ANSI fields are in the creating machine's code page; only plain
    /// ASCII can be decoded without knowing which one.
    private static string? ReadAscii(byte[] b, int start, int end)
    {
        if (start <= 0 || start >= end)
            return null;
        var i = start;
        while (i < end && b[i] != 0)
        {
            if (b[i] >= 0x80)
                return null;
            i++;
        }
        return System.Text.Encoding.ASCII.GetString(b, start, i - start);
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
