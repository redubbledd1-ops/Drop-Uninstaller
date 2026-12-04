using System.Windows;
using DropUninstaller.Services;

namespace DropUninstaller;

public partial class App : Application
{
    // No StartupUri any more: the main window is created here so that a
    // launch can (a) hand over to an already running background instance and
    // (b) start without showing a window at all (--background, at login).
    protected override void OnStartup(StartupEventArgs e)
    {
        var background = e.Args.Any(a => a.Equals(BackgroundHost.BackgroundArg, StringComparison.OrdinalIgnoreCase));
        var hasOtherArgs = e.Args.Any(a => !a.Equals(BackgroundHost.BackgroundArg, StringComparison.OrdinalIgnoreCase));

        // Started at login, but the service has since been switched off.
        if (background && !AppSettings.Load().BackgroundService)
        {
            BackgroundHost.SetAutostart(false);
            Shutdown();
            return;
        }

        // A plain launch while the background instance is running just
        // brings its window forward; at login there is nothing to do.
        // Launches with an argument (drop onto the icon, context menu,
        // jump-list tasks) always run as their own short-lived instance.
        if (!hasOtherArgs && BackgroundHost.IsRunningElsewhere())
        {
            if (!background)
                BackgroundHost.RequestShowExisting();

            Shutdown();
            return;
        }

        base.OnStartup(e);

        // Brushes have to exist before the first window is created.
        AppTheme.Apply(AppSettings.Load().Theme == "dark");

        var window = new MainWindow();
        MainWindow = window;

        if (window.StartedInBackground)
            window.StartHidden();
        else
            window.Show();
    }

    // Application.ThemeMode (.NET 9's built-in Fluent dark theme) was tried
    // here and reverted: with it on, GridView-based ListViews (both the Apps
    // list and the Recycle Bin's Details view) stopped rendering their
    // columns entirely and fell back to showing each row's raw ToString().
    // It's marked evaluation-only (WPF0001) for a reason — not safe to rely
    // on yet. Dark mode goes back to hand-applied colors (see MainWindow/
    // SettingsWindow ApplyTheme + ThemeColors).
}
