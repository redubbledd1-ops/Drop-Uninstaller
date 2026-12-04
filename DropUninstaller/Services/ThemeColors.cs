using System.Windows;

namespace DropUninstaller.Services;

/// Overrides the SystemColors brush keys that classic WPF control templates
/// (ListView/ComboBox/CheckBox/Button/ContextMenu, ...) pull in via
/// DynamicResource. Applied at both Window.Resources scope (reaches most
/// inline content) and, separately, on each ContextMenu's own Resources
/// (a Popup's submenu chrome doesn't reliably inherit resources through the
/// Popup boundary from its logical-tree ancestors).
public static class ThemeColors
{
    public static void Apply(ResourceDictionary resources, bool dark)
    {
        if (!dark)
        {
            // The Fluent theme engine's own SystemColors are stark white —
            // override with a softer, classic-Aero-like light gray instead
            // of just removing (which would fall back to that stark white).
            var lightWindow = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 240, 240));
            var lightControlLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(250, 250, 250));
            var lightControl = lightControlLight;
            var lightControlDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(160, 160, 160));
            var lightControlDarkDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(105, 105, 105));
            var lightHighlight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(205, 232, 255));
            var lightInactiveHighlight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(217, 217, 217));
            var lightGrayText = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(109, 109, 109));
            var black = System.Windows.Media.Brushes.Black;

            resources[System.Windows.SystemColors.WindowBrushKey] = lightWindow;
            resources[System.Windows.SystemColors.WindowTextBrushKey] = black;
            resources[System.Windows.SystemColors.ControlBrushKey] = lightControl;
            resources[System.Windows.SystemColors.ControlTextBrushKey] = black;
            resources[System.Windows.SystemColors.ControlLightBrushKey] = lightControlLight;
            resources[System.Windows.SystemColors.ControlLightLightBrushKey] = lightControlLight;
            resources[System.Windows.SystemColors.ControlDarkBrushKey] = lightControlDark;
            resources[System.Windows.SystemColors.ControlDarkDarkBrushKey] = lightControlDarkDark;
            resources[System.Windows.SystemColors.HighlightBrushKey] = lightHighlight;
            resources[System.Windows.SystemColors.HighlightTextBrushKey] = black;
            resources[System.Windows.SystemColors.GrayTextBrushKey] = lightGrayText;
            resources[System.Windows.SystemColors.InactiveSelectionHighlightBrushKey] = lightInactiveHighlight;
            resources[System.Windows.SystemColors.InactiveSelectionHighlightTextBrushKey] = black;
            resources[System.Windows.SystemColors.MenuBrushKey] = lightWindow;
            resources[System.Windows.SystemColors.MenuTextBrushKey] = black;
            return;
        }

        var window = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0));
        var control = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(11, 11, 11));
        var controlLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(28, 28, 28));
        var controlDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(44, 44, 44));
        var text = System.Windows.Media.Brushes.White;
        var highlight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(36, 36, 36));
        var gray = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(140, 140, 140));

        resources[System.Windows.SystemColors.WindowBrushKey] = window;
        resources[System.Windows.SystemColors.WindowTextBrushKey] = text;
        resources[System.Windows.SystemColors.ControlBrushKey] = control;
        resources[System.Windows.SystemColors.ControlTextBrushKey] = text;
        resources[System.Windows.SystemColors.ControlLightBrushKey] = controlLight;
        resources[System.Windows.SystemColors.ControlLightLightBrushKey] = controlLight;
        resources[System.Windows.SystemColors.ControlDarkBrushKey] = controlDark;
        resources[System.Windows.SystemColors.ControlDarkDarkBrushKey] = controlDark;
        resources[System.Windows.SystemColors.HighlightBrushKey] = highlight;
        resources[System.Windows.SystemColors.HighlightTextBrushKey] = System.Windows.Media.Brushes.White;
        resources[System.Windows.SystemColors.GrayTextBrushKey] = gray;
        resources[System.Windows.SystemColors.InactiveSelectionHighlightBrushKey] = controlLight;
        resources[System.Windows.SystemColors.InactiveSelectionHighlightTextBrushKey] = text;
        resources[System.Windows.SystemColors.MenuBrushKey] = control;
        resources[System.Windows.SystemColors.MenuTextBrushKey] = text;
    }
}
