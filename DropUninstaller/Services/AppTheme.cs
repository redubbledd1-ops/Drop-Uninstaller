using System.Windows;
using System.Windows.Media;

namespace DropUninstaller.Services;

/// The colour palette of the whole app. Every brush is stored under a key on
/// Application.Resources and referenced with DynamicResource from
/// Styles/Theme.xaml and the windows, so changing the theme here restyles
/// everything that is open, live. Dark mode uses a true black background.
public static class AppTheme
{
    public static void Apply(bool dark)
    {
        var app = Application.Current;
        if (app is null)
            return;

        var r = app.Resources;

        void Set(string key, string darkHex, string lightHex)
        {
            var brush = new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(dark ? darkHex : lightHex));
            brush.Freeze();
            r[key] = brush;
        }

        //   key               dark        light
        Set("AppBg",           "#000000", "#F0F0F0");
        Set("SurfaceBg",       "#0B0B0B", "#FAFAFA");
        Set("ControlBg",       "#121212", "#FFFFFF");
        Set("ControlHoverBg",  "#1C1C1C", "#EBEBEB");
        Set("ControlPressedBg","#272727", "#DDDDDD");
        Set("SelectedBg",      "#242424", "#DCDCDC");
        Set("SelectionBr",     "#4A4A4A", "#B7D6F5");
        Set("BorderBr",        "#2C2C2C", "#C6C6C6");
        Set("Divider",         "#1C1C1C", "#E3E3E3");
        Set("TextBr",          "#FFFFFF", "#000000");
        Set("HintFg",          "#8A8A8A", "#6D6D6D");
        Set("DisabledFg",      "#5C5C5C", "#A0A0A0");
        Set("ScrollThumb",     "#333333", "#C4C4C4");
        Set("ScrollThumbHover","#555555", "#A0A0A0");

        // Settings window
        Set("CardBg",          "#0B0B0B", "#FAFAFA");
        Set("CardBorder",      "#232323", "#D9D9D9");
        Set("SectionFg",       "#7A7A7A", "#6D6D6D");
        Set("NavFg",           "#9A9A9A", "#555555");
        Set("NavFgSelected",   "#FFFFFF", "#000000");
        Set("NavSelectedBg",   "#1A1A1A", "#DCDCDC");
        Set("NavHoverBg",      "#101010", "#E8E8E8");
        Set("SidebarBorder",   "#1C1C1C", "#D6D6D6");
        Set("SwitchOffTrack",  "#333333", "#BDBDBD");
        Set("SwitchOffThumb",  "#AAAAAA", "#FFFFFF");
        Set("SwitchOnTrack",   "#E8E8E8", "#1A1A1A");
        Set("SwitchOnThumb",   "#000000", "#FFFFFF");

        // Classic controls that still read the system brushes.
        ThemeColors.Apply(r, dark);
    }

    /// Same palette as System.Drawing colours, for the WinForms tray menu.
    public static (System.Drawing.Color Back, System.Drawing.Color Hover, System.Drawing.Color Border, System.Drawing.Color Text) TrayColors(bool dark) =>
        dark
            ? (System.Drawing.ColorTranslator.FromHtml("#0B0B0B"), System.Drawing.ColorTranslator.FromHtml("#1C1C1C"),
               System.Drawing.ColorTranslator.FromHtml("#2C2C2C"), System.Drawing.Color.White)
            : (System.Drawing.ColorTranslator.FromHtml("#FAFAFA"), System.Drawing.ColorTranslator.FromHtml("#EBEBEB"),
               System.Drawing.ColorTranslator.FromHtml("#C6C6C6"), System.Drawing.Color.Black);
}
