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
            resources.Remove(System.Windows.SystemColors.WindowBrushKey);
            resources.Remove(System.Windows.SystemColors.WindowTextBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlTextBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlLightBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlLightLightBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlDarkBrushKey);
            resources.Remove(System.Windows.SystemColors.ControlDarkDarkBrushKey);
            resources.Remove(System.Windows.SystemColors.HighlightBrushKey);
            resources.Remove(System.Windows.SystemColors.HighlightTextBrushKey);
            resources.Remove(System.Windows.SystemColors.GrayTextBrushKey);
            resources.Remove(System.Windows.SystemColors.InactiveSelectionHighlightBrushKey);
            resources.Remove(System.Windows.SystemColors.InactiveSelectionHighlightTextBrushKey);
            resources.Remove(System.Windows.SystemColors.MenuBrushKey);
            resources.Remove(System.Windows.SystemColors.MenuTextBrushKey);
            return;
        }

        var window = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 0));
        var control = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(24, 24, 24));
        var controlLight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(45, 45, 45));
        var controlDark = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(60, 60, 60));
        var text = System.Windows.Media.Brushes.White;
        var highlight = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(70, 70, 70));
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
