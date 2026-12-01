using System.Windows;

namespace DropUninstaller;

public partial class App : Application
{
    // Application.ThemeMode (.NET 9's built-in Fluent dark theme) was tried
    // here and reverted: with it on, GridView-based ListViews (both the Apps
    // list and the Recycle Bin's Details view) stopped rendering their
    // columns entirely and fell back to showing each row's raw ToString().
    // It's marked evaluation-only (WPF0001) for a reason — not safe to rely
    // on yet. Dark mode goes back to hand-applied colors (see MainWindow/
    // SettingsWindow ApplyTheme + ThemeColors).
}
