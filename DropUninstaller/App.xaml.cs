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
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLog.Write(args.Exception, "background task");
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                ErrorLog.Write(ex, "fatal");
        };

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

    private bool _showingError;

    /// An unexpected error in a click handler (all of them async void) used
    /// to close the app on the spot, silently. Now it's logged and shown,
    /// and the app keeps running.
    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        ErrorLog.Write(e.Exception, "UI");
        e.Handled = true;

        if (_showingError)
            return;

        _showingError = true;
        try
        {
            var owner = MainWindow is { IsVisible: true } w ? w : null;
            var text = AppLocalization.TF(
                "Er ging iets mis: {0}\n\nDe details staan in {1}. Blijft dit gebeuren, stuur dat bestand dan mee met een melding op GitHub.",
                "Something went wrong: {0}\n\nThe details were saved to {1}. If this keeps happening, please attach that file to a bug report on GitHub.",
                e.Exception.Message, ErrorLog.LogPath);
            if (owner is not null)
                MessageBox.Show(owner, text, "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
            else
                MessageBox.Show(text, "Drop Uninstaller", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch
        {
            // nothing more to do
        }
        finally
        {
            _showingError = false;
        }
    }

    // Application.ThemeMode (.NET 9's built-in Fluent dark theme) was tried
    // here and reverted: with it on, GridView-based ListViews (both the Apps
    // list and the Recycle Bin's Details view) stopped rendering their
    // columns entirely and fell back to showing each row's raw ToString().
    // It's marked evaluation-only (WPF0001) for a reason — not safe to rely
    // on yet. Dark mode goes back to hand-applied colors (see MainWindow/
    // SettingsWindow ApplyTheme + ThemeColors).
}
