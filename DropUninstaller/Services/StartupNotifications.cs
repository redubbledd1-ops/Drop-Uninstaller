using System.IO;

namespace DropUninstaller.Services;

/// What Settings > Notifications checks for at every normal start: a drive
/// configured in AppSettings.DriveFullWarnings that is full enough, and (if
/// that warning is on) a Recycle Bin bigger than AppSettings.IconOverflowValue.
/// Each problem found comes back as one ready-to-show, localized line.
public static class StartupNotifications
{
    public static List<string> Collect(AppSettings settings, BinStatus? binStatus)
    {
        var t = AppLocalization.T;
        var problems = new List<string>();

        foreach (var warning in settings.DriveFullWarnings)
        {
            if (!warning.Enabled)
                continue;

            try
            {
                var drive = new DriveInfo(warning.Drive);
                if (!drive.IsReady || drive.TotalSize <= 0)
                    continue;

                var percentFull = 100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize;
                if (percentFull >= warning.PercentFull)
                    problems.Add(t(
                        $"Schijf {warning.Drive}: staat {percentFull:0}% vol (grens: {warning.PercentFull}%).",
                        $"Drive {warning.Drive}: is {percentFull:0}% full (threshold: {warning.PercentFull}%)."));
            }
            catch
            {
                // Drive unavailable (unplugged, no media) — skip it.
            }
        }

        if (settings.IconOverflowBySizeEnabled && binStatus is not null &&
            binStatus.Bytes >= BinIcon.OverflowBytes(settings))
        {
            problems.Add(t(
                $"Prullenbak is groter dan {settings.IconOverflowValue} {settings.IconOverflowUnit}.",
                $"Recycle Bin is bigger than {settings.IconOverflowValue} {settings.IconOverflowUnit}."));
        }

        return problems;
    }
}
