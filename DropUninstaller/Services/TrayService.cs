using System.IO;
using WinForms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace DropUninstaller.Services;

/// The system-tray icon of the background service: shows the Recycle Bin
/// state (same three icons as the window), opens the window on a click, and
/// has a small menu (open / empty Recycle Bin / exit).
public sealed class TrayService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _openItem = new();
    private readonly WinForms.ToolStripMenuItem _emptyItem = new();
    private readonly WinForms.ToolStripMenuItem _exitItem = new();
    private readonly Dictionary<BinIconState, Drawing.Icon> _icons = new();

    private Drawing.Color _borderColor = Drawing.Color.FromArgb(0x2C, 0x2C, 0x2C);
    private BinIconState _state = BinIconState.Filled;
    private BinStatus? _status;

    public TrayService(Action open, Action emptyBin, Action exit)
    {
        _openItem.Click += (_, _) => open();
        _emptyItem.Click += (_, _) => emptyBin();
        _exitItem.Click += (_, _) => exit();

        _menu = new WinForms.ContextMenuStrip();
        // Windows 11 outlines popups in the accent colour (blue); repaint that
        // outer border in the theme's border colour whenever the menu opens.
        _menu.HandleCreated += (_, _) => TitleBar.SetBorderColor(_menu.Handle, _borderColor);
        _menu.Opened += (_, _) => TitleBar.SetBorderColor(_menu.Handle, _borderColor);
        _menu.Items.Add(_openItem);
        _menu.Items.Add(_emptyItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _notifyIcon = new WinForms.NotifyIcon
        {
            ContextMenuStrip = _menu,
            Icon = GetIcon(BinIconState.Filled),
            Text = "Drop Uninstaller"
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
                open();
        };

        ApplyTexts();
        _notifyIcon.Visible = true;
    }

    public void ApplyTexts()
    {
        var t = AppLocalization.T;
        _openItem.Text = t("Drop Uninstaller openen", "Open Drop Uninstaller");
        _emptyItem.Text = t("Prullenbak legen…", "Empty Recycle Bin…");
        _exitItem.Text = t("Afsluiten", "Exit");
        UpdateTooltip();
    }

    public void ApplyTheme(bool dark)
    {
        // Same palette as the windows (AppTheme), in both modes, so the
        // tray menu matches the rest of the app.
        var (back, hover, border, text) = AppTheme.TrayColors(dark);
        _borderColor = border;
        _menu.Renderer = new WinForms.ToolStripProfessionalRenderer(new ThemedColors(back, hover, border))
        {
            RoundedEdges = false
        };
        _menu.BackColor = back;
        _menu.ForeColor = text;
        _menu.Font = new Drawing.Font("Segoe UI", 9.5f);
        _menu.Padding = new WinForms.Padding(2);
        foreach (WinForms.ToolStripItem item in _menu.Items)
        {
            item.ForeColor = text;
            item.Padding = new WinForms.Padding(4, 5, 4, 5);
        }
    }

    public void SetStatus(BinIconState state, BinStatus? status)
    {
        _state = state;
        _status = status;
        _notifyIcon.Icon = GetIcon(state);
        UpdateTooltip();
    }

    public void ShowBalloon(string title, string text)
    {
        try
        {
            _notifyIcon.ShowBalloonTip(4000, title, text, WinForms.ToolTipIcon.Info);
        }
        catch
        {
            // Cosmetic only.
        }
    }

    private void UpdateTooltip()
    {
        var t = AppLocalization.T;
        string text;

        if (_status is null)
            text = "Drop Uninstaller";
        else if (_status.Count == 0)
            text = t("Drop Uninstaller — Prullenbak is leeg", "Drop Uninstaller — Recycle Bin is empty");
        else
            text = t($"Drop Uninstaller — Prullenbak: {_status.Count} item(s), {FormatBytes(_status.Bytes)}",
                $"Drop Uninstaller — Recycle Bin: {_status.Count} item(s), {FormatBytes(_status.Bytes)}");

        // NotifyIcon.Text is limited to 127 characters.
        _notifyIcon.Text = text.Length > 127 ? text[..127] : text;
    }

    private static string FormatBytes(long bytes)
    {
        const double kb = 1024, mb = kb * 1024, gb = mb * 1024;
        return bytes >= gb ? $"{bytes / gb:0.#} GB"
             : bytes >= mb ? $"{bytes / mb:0.#} MB"
             : bytes >= kb ? $"{bytes / kb:0.#} KB"
             : $"{bytes} B";
    }

    private Drawing.Icon GetIcon(BinIconState state)
    {
        if (_icons.TryGetValue(state, out var cached))
            return cached;

        var file = state switch
        {
            BinIconState.Empty => "app-empty.ico",
            BinIconState.Overflow => "app-overflow.ico",
            _ => "app.ico"
        };

        var info = System.Windows.Application.GetResourceStream(
            new Uri($"pack://application:,,,/Assets/{file}", UriKind.Absolute));

        using var stream = info.Stream;
        var icon = new Drawing.Icon(stream, WinForms.SystemInformation.SmallIconSize);
        _icons[state] = icon;
        return icon;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();

        foreach (var icon in _icons.Values)
            icon.Dispose();
        _icons.Clear();
    }

    private sealed class ThemedColors : WinForms.ProfessionalColorTable
    {
        private readonly Drawing.Color _back, _hover, _border;

        public ThemedColors(Drawing.Color back, Drawing.Color hover, Drawing.Color border)
        {
            _back = back;
            _hover = hover;
            _border = border;
            UseSystemColors = false;
        }

        public override Drawing.Color ToolStripDropDownBackground => _back;
        public override Drawing.Color ImageMarginGradientBegin => _back;
        public override Drawing.Color ImageMarginGradientMiddle => _back;
        public override Drawing.Color ImageMarginGradientEnd => _back;
        public override Drawing.Color MenuBorder => _border;
        public override Drawing.Color MenuItemBorder => _hover;
        public override Drawing.Color MenuItemSelected => _hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => _hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => _hover;
        public override Drawing.Color MenuItemPressedGradientBegin => _hover;
        public override Drawing.Color MenuItemPressedGradientMiddle => _hover;
        public override Drawing.Color MenuItemPressedGradientEnd => _hover;
        // Every other highlight state of the toolstrip renderer defaults to
        // the Windows accent blue; pin them to the same neutral grey.
        public override Drawing.Color ButtonSelectedHighlight => _hover;
        public override Drawing.Color ButtonSelectedHighlightBorder => _hover;
        public override Drawing.Color ButtonSelectedBorder => _hover;
        public override Drawing.Color ButtonSelectedGradientBegin => _hover;
        public override Drawing.Color ButtonSelectedGradientMiddle => _hover;
        public override Drawing.Color ButtonSelectedGradientEnd => _hover;
        public override Drawing.Color ButtonPressedHighlight => _hover;
        public override Drawing.Color ButtonPressedHighlightBorder => _hover;
        public override Drawing.Color ButtonPressedBorder => _hover;
        public override Drawing.Color ButtonPressedGradientBegin => _hover;
        public override Drawing.Color ButtonPressedGradientMiddle => _hover;
        public override Drawing.Color ButtonPressedGradientEnd => _hover;
        public override Drawing.Color ButtonCheckedHighlight => _hover;
        public override Drawing.Color ButtonCheckedHighlightBorder => _hover;
        public override Drawing.Color ButtonCheckedGradientBegin => _hover;
        public override Drawing.Color ButtonCheckedGradientMiddle => _hover;
        public override Drawing.Color ButtonCheckedGradientEnd => _hover;
        public override Drawing.Color CheckBackground => _hover;
        public override Drawing.Color CheckSelectedBackground => _hover;
        public override Drawing.Color CheckPressedBackground => _hover;
        public override Drawing.Color SeparatorDark => _border;
        public override Drawing.Color SeparatorLight => _border;
    }
}
