using System.IO;
using Microsoft.VisualBasic.FileIO;

namespace DropUninstaller.Services;

/// Moves an arbitrary file or folder to the Recycle Bin (undoable), instead
/// of permanently deleting it, for files dropped onto the app that don't
/// look like an installed program.
public static class FileRecycler
{
    public static void RecycleToBin(string path)
    {
        if (Directory.Exists(path))
            FileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        else
            FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
