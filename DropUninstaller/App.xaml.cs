using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplyThemeMode(AppSettings.Load().Theme);
    }

    /// Switches the whole app over to .NET's built-in Fluent dark/light
    /// control templates, so TabItem headers, ComboBox/MenuItem popups and
    /// ListView selection all render correctly dark instead of needing every
    /// single one hand-patched via SystemColors overrides.
#pragma warning disable WPF0001 // ThemeMode is evaluation-only in this .NET 9 SDK, but it's the only thing that makes TabItem/ContextMenu/ListView chrome actually dark.
    public static void ApplyThemeMode(string theme) =>
        Current.ThemeMode = theme == "dark" ? ThemeMode.Dark : ThemeMode.None;
#pragma warning restore WPF0001
}
