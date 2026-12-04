using System.Windows.Threading;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DropUninstaller.Services;

/// A Windows notification shown outside the app window itself (Settings >
/// Notifications' "Windows-melding"). Reuses the background service's tray
/// icon when there is one; otherwise shows one through a short-lived icon of
/// its own, so it still works with the background service off.
public static class WindowsToast
{
    public static void Show(string title, string message, TrayService? tray)
    {
        if (tray is not null)
        {
            tray.ShowBalloon(title, message);
            return;
        }

        try
        {
            var icon = new WinForms.NotifyIcon
            {
                Icon = Drawing.SystemIcons.Application,
                Text = "Drop Uninstaller",
                Visible = true
            };
            icon.ShowBalloonTip(8000, title, message, WinForms.ToolTipIcon.Warning);

            // No tray service to keep this icon alive — drop it again once
            // the balloon has had time to show.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(9) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                icon.Visible = false;
                icon.Dispose();
            };
            timer.Start();
        }
        catch
        {
            // Cosmetic only.
        }
    }
}
