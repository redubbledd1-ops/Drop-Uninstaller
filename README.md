# Drop Uninstaller

MacOS-inspired drag-and-drop uninstaller for Windows, with deep cleanup, Force Remove, and a smart Windows Recycle Bin manager.

[**Download the latest version**](https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest)

Windows may show a SmartScreen warning when you first run it. See [Installation](#installation).

![Drop Uninstaller main window](screenshots/main-window.png)

### Drag-and-drop uninstallation

- Uninstall apps by dropping shortcuts (`.lnk`) or executables (`.exe`) onto the app or its shortcut.
- Automatically identifies installed programs through the Windows Registry.
- Recognizes Winget installations.
- Launches the original uninstaller.
- Supports desktop applications and Microsoft Store apps.
- Right-click context menu: **Uninstall with Drop Uninstaller**.

### Leftover cleanup

Find and remove files, folders, and registry entries left behind after uninstalling.

- Scan for leftover files and folders.
- Detect remaining registry entries.
- Review items before removal.
- Create `.reg` backups before registry cleanup.

### Force Remove

Remove applications when their original uninstaller is missing, broken, crashes, or gets stuck.

### Uninstalling apps that are still running

A program that is still running is closed first, so it can be uninstalled cleanly.

- Closes the app like Task Manager's "End task", including tray apps without a window.
- Option to force-stop an app that doesn't respond.
- Falls back to Task Manager when Windows doesn't allow the app to be closed.

### Microsoft Store support

- Detect and uninstall Microsoft Store (UWP) apps.
- Create desktop shortcuts for Store apps.

### Windows Recycle Bin management

Extended management of the standard Windows Recycle Bin.

- View, search, and sort deleted files and folders.
- Restore items.
- Permanently delete selected items.
- Empty the entire Recycle Bin.
- Right-click the app or its shortcuts to empty the Recycle Bin.

### Automatic cleanup

Optional background service for automatic Recycle Bin management.

- **Age-based:** Permanently delete items after a configurable number of days.
- **Size-based:** Set a maximum Recycle Bin size.
- **Oldest first:** Automatically remove the oldest items when the size limit is exceeded.
- Works in the background, even when the main window is closed.
- Starts automatically with Windows when enabled.

### Disk space monitoring

- Monitor disk usage per drive.
- Set individual warning thresholds as a percentage of disk capacity.
- Receive notifications when a drive exceeds its configured threshold.
- Visual warning indicator (!) on the taskbar icon.

> Requires the background service to perform continuous checks.

### Deletion history

Keep a record of deleted files and folders, including permanently deleted items.

- Original file and folder names.
- Original file paths.
- Deletion dates and times.
- Configurable history retention.
- Automatic removal of old entries.
- Option to disable history.

> History stores deletion information, not file contents. Permanently deleted files cannot be restored through history.

### Interface and customization

- Light and dark themes.
- 26 languages.
- Automatic update checks.
- Optional background service.
- Configurable cleanup, history, and notification settings.

![Settings in the dark theme](screenshots/settings.png)

[**Download the latest version**](https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest)

## Installation

Download one of the two files from the [latest release](https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest):

- `DropUninstaller-Setup-<version>.exe`: the installer (recommended). Adds Start menu and desktop shortcuts, the right-click menu entry, and an entry in Windows' installed apps list.
- `DropUninstaller-Portable-<version>.zip`: no installation. Unzip it anywhere and run `DropUninstaller.exe`.

### "Windows protected your PC"

Windows SmartScreen shows this warning for new apps that are not yet code-signed and have not yet been downloaded by many people. It does not mean a virus was found. Drop Uninstaller is open source and built from this repository by [GitHub Actions](.github/workflows/release.yml); code signing has been applied for (see [Code signing policy](#code-signing-policy)).

To run it anyway:

1. Click **More info**.
2. Click **Run anyway**.

Your browser may also ask whether to keep the download: choose **Keep**.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

> Status: application pending. Until it is approved, releases are not yet signed.

Release binaries are built from this repository's source code by [GitHub Actions](.github/workflows/release.yml) and signed only after manual approval.

Team roles:

- Committers and reviewers: [redubbledd1-ops](https://github.com/redubbledd1-ops)
- Approvers: [redubbledd1-ops](https://github.com/redubbledd1-ops)

Changes proposed by anyone else (pull requests) are reviewed by a committer before they are merged.

## Privacy

Drop Uninstaller does not collect or send any personal data, and has no telemetry or tracking.

The app connects to the internet only to:

- check for a new version on startup, by asking GitHub for the latest release (can be turned off in Settings);
- show this README in the About window, loaded from GitHub.

Settings, deletion history and the error log are stored only on your own PC, in `%APPDATA%\DropUninstaller`.

## License

Drop Uninstaller is free software, licensed under the [GNU General Public License v3.0](LICENSE).
