using Microsoft.Win32;

namespace DropUninstaller.Services;

/// Adds/removes an "Uninstall with Drop Uninstaller" verb on the right-click
/// menu of .exe files and .lnk shortcuts, via HKEY_CURRENT_USER\Software\Classes
/// (merged into the effective HKCR view for this user) so no admin elevation
/// is needed, either from Settings or from the installer's post-install step.
public static class ContextMenuIntegration
{
    private const string VerbName = "DropUninstall";
    private static readonly string[] FileTypes = { "exefile", "lnkfile" };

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
        var label = AppLocalization.T("Uninstallen met Drop Uninstaller", "Uninstall with Drop Uninstaller");

        foreach (var fileType in FileTypes)
        {
            using var verbKey = Registry.CurrentUser.CreateSubKey($@"Software\Classes\{fileType}\shell\{VerbName}");
            verbKey.SetValue("MUIVerb", label);
            verbKey.SetValue("Icon", $"\"{exePath}\"");
            // Hints to Explorer to place it near the bottom of the menu,
            // closer to the Delete/Rename cluster than the top.
            verbKey.SetValue("Position", "Bottom");

            using var commandKey = verbKey.CreateSubKey("command");
            commandKey.SetValue(string.Empty, command);
        }
    }

    private static void Unregister()
    {
        foreach (var fileType in FileTypes)
            Registry.CurrentUser.DeleteSubKeyTree($@"Software\Classes\{fileType}\shell\{VerbName}", throwOnMissingSubKey: false);
    }
}
