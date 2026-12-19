# Drop Uninstaller

A macOS-inspired drag-and-drop uninstaller for Windows, with deep cleanup, Force Remove, and a smart Windows Recycle Bin manager.

[**⬇ Download the latest version**](https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest)

**26 languages supported.**

Drop Uninstaller brings the simplicity of macOS-style app removal to Windows.

On a Mac, uninstalling an application is often as simple as dragging it to the Trash. Drop Uninstaller brings that same convenience to Windows: simply drag an installed program, its shortcut, or an executable onto the Drop Uninstaller window or its desktop shortcut.

But why stop there?

Unlike a basic Windows uninstaller, Drop Uninstaller also helps clean up leftover files and registry entries, supports forced removal, recognizes Winget and Microsoft Store installations, and provides advanced Windows Recycle Bin management.

## Features

### 🗑️ Drag-and-drop uninstallation

Uninstall applications without having to search through Windows Settings or Control Panel.

- Drag and drop an application shortcut (`.lnk`) or executable (`.exe`) onto Drop Uninstaller.
- Automatically identifies installed applications through the Windows Registry.
- Recognizes Winget installations.
- Launches the application's original uninstaller.
- Supports traditional Windows desktop applications and Microsoft Store apps.
- Works directly with the application window or a desktop shortcut to Drop Uninstaller.
- Right-click context menu: **Uninstall with Drop Uninstaller** on `.exe` and `.lnk` files.

### 🧹 Leftover cleanup – Remove what uninstallers leave behind

Uninstalling a program doesn't always remove everything. Applications can leave behind folders, files, and registry entries.

Drop Uninstaller helps identify and clean up these leftovers after uninstalling an application.

- Scan for leftover files and folders.
- Detect remaining registry entries.
- Review detected leftovers before removing them.
- Create a `.reg` backup of registry entries before cleanup.

Keep your Windows installation cleaner by removing remnants that ordinary uninstallers may leave behind.

### ⚡ Force Remove

Sometimes an application's normal uninstaller is missing, broken, crashes, or simply refuses to finish.

Force Remove provides an alternative when the normal uninstall process isn't working.

- Force removal when the original uninstaller is unavailable.
- Handle uninstallers that crash or fail.
- Deal with uninstall processes that get stuck.

### 🔒 Running application management

Some applications cannot be uninstalled while they are still running.

Drop Uninstaller includes process management to help with this.

- Detect and close running application processes.
- End tasks in a similar way to Windows Task Manager.
- Option to force-terminate processes when necessary.

### 📦 Microsoft Store app support

Windows Store applications can sometimes be difficult to manage, especially when creating desktop shortcuts.

Drop Uninstaller makes this easier:

- Recognizes installed Microsoft Store / UWP applications.
- Uninstalls Store apps.
- Creates desktop shortcuts for Microsoft Store applications, making it easier to access apps that don't provide a straightforward way to create one.

### ♻️ Windows Recycle Bin management

Drop Uninstaller provides an extended management interface for the standard Windows Recycle Bin.

It does not replace Windows' Recycle Bin. Instead, it makes managing deleted files easier and provides additional management features.

- View deleted files and folders.
- Restore items when needed.
- Permanently delete selected items.
- Sort and search deleted items.
- Empty the entire Windows Recycle Bin.
- Right-click Drop Uninstaller or its shortcuts to quickly empty the Recycle Bin.

### ⚙️ Automatic Recycle Bin cleanup

Enable the background service to let Drop Uninstaller automatically manage the Windows Recycle Bin, even when the main window is closed.

Configure automatic permanent deletion based on:

- **Age:** Automatically permanently delete items after a configurable number of days.
- **Size:** Keep the Recycle Bin below a configurable maximum size.
- **Oldest items first:** When the size limit is exceeded, older items are automatically removed first.

These automatic cleanup settings apply to the Recycle Bin as a whole.

The background service starts automatically with Windows when enabled, allowing automatic cleanup to continue after restarting your computer.

### 💾 Disk space monitoring and notifications

Monitor available disk space and receive notifications when a drive is getting full.

- Configure your own warning threshold as a percentage of disk usage.
- Set individual warning levels for each hard drive.
- Receive notifications when a drive exceeds its configured percentage-full threshold.
- Visual warning indicator (!) on the Drop Uninstaller icon in the taskbar.

You decide when a drive counts as almost full. For example, you can configure a warning when your C: drive reaches 95% full.

### 📜 Detailed deletion history

Drop Uninstaller can maintain a detailed history of deleted files and folders, including items that have already been permanently removed from the Windows Recycle Bin.

Recorded information includes:

- Original file and folder names.
- Original file paths and locations.
- Deletion dates and times.

History management options:

- Configure how long deletion history is retained.
- Automatically remove older history entries.
- Disable deletion history completely.

This makes it possible to look up the original location and name of a file even after it has been permanently deleted.

> **Note:** Deletion history stores information about deleted items, not copies of the files themselves. It cannot restore files that have been permanently deleted.

### 💾 Settings and history backup

Keep your configuration and history portable with export and import functionality.

- Export application settings.
- Import previously exported settings.
- Export deletion history.
- Import deletion history.

Useful when moving to another computer, reinstalling Windows, or keeping a backup of your configuration.

### 🎨 Interface and customization

- Light and dark themes.
- 26 supported languages.
- Automatic update checks.
- Optional background service.
- Automatic startup with Windows when the background service is enabled.
- Configurable cleanup, history, and notification settings.

## Why Drop Uninstaller?

The original idea was simple: bring the intuitive way of uninstalling applications on macOS to Windows.

On a Mac, you can simply drag an application to the Trash. Why shouldn't uninstalling software on Windows be just as easy?

Drop Uninstaller brings that familiar drag-and-drop experience to Windows, while going further with leftover cleanup, Force Remove, and advanced application management.

Combined with Windows Recycle Bin management, automatic cleanup, disk space monitoring, and detailed deletion history, Drop Uninstaller offers much more than a conventional uninstaller.

One application to uninstall programs, clean up leftovers, manage deleted files, and keep Windows tidy.

## Download

[**⬇ Download the latest version**](https://github.com/redubbledd1-ops/Drop-Uninstaller/releases/latest)
