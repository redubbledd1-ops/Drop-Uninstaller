namespace DropUninstaller.Services;

/// Live mirror of AppSettings.ShowFileExtensions, read by AppDisplayNameConverter
/// — same "static mutable state kept in sync with the saved setting" pattern
/// as AppLocalization, so the converter doesn't need a settings reference.
public static class AppDisplayOptions
{
    public static bool ShowFileExtensions { get; private set; }

    public static void Apply(bool showFileExtensions) => ShowFileExtensions = showFileExtensions;
}
