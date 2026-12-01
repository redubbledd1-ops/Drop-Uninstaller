using Microsoft.Win32;

namespace DropUninstaller.Services;

/// Adds/removes an "Uninstall with Drop Uninstaller" verb on the right-click
/// menu of .exe files and application shortcuts, via
/// HKEY_CURRENT_USER\Software\Classes (merged into the effective HKCR view
/// for this user) so no admin elevation is needed, either from Settings or
/// from the installer's post-install step.
public static class ContextMenuIntegration
{
    private const string VerbName = "DropUninstall";

    // lnkfile is the ProgID for every .lnk shortcut, not just ones that
    // point at a program (a shortcut to a folder or document is lnkfile
    // too) - AppliesTo restricts it to shortcuts whose TARGET is a .exe.
    // Explorer resolves a shortcut to its target before evaluating
    // AppliesTo, so this is enough; exefile needs no such filter, since
    // every file with that ProgID already is an .exe.
    private static readonly (string FileType, string? AppliesTo)[] FileTypes =
    {
        ("exefile", null),
        ("lnkfile", "System.FileExtension:=\".exe\"")
    };

    public static void SetEnabled(bool enabled)
    {
        if (enabled)
            Register();
        else
            Unregister();
    }

    private static void Register()
    {
        var exePath = Environment.ProcessPath ?? Environment.GetCommandLineArgs()[0];
        var command = $"\"{exePath}\" \"%1\"";
        var label = AppLocalization.T("Verwijder app", "Delete app");

        foreach (var (fileType, appliesTo) in FileTypes)
        {
            using var verbKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{fileType}\shell\{VerbName}");
            verbKey.SetValue("MUIVerb", label);
            verbKey.SetValue("Icon", $"\"{exePath}\"");
            // Hints to Explorer to place it near the bottom of the menu,
            // closer to the Delete/Rename cluster than the top.
            verbKey.SetValue("Position", "Bottom");
            if (appliesTo is not null)
                verbKey.SetValue("AppliesTo", appliesTo);
            else
                verbKey.DeleteValue("AppliesTo", throwOnMissingValue: false);

            using var commandKey = verbKey.CreateSubKey("command");
            commandKey.SetValue(string.Empty, command);
        }
    }

    private static void Unregister()
    {
        foreach (var (fileType, _) in FileTypes)
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{fileType}\shell\{VerbName}", throwOnMissingSubKey: false);
    }
}
