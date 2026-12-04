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

    private BinIconState _state = BinIconState.Filled;
    private BinStatus? _status;

    public TrayService(Action open, Action emptyBin, Action exit)
    {
        _openItem.Click += (_, _) => open();
        _emptyItem.Click += (_, _) => emptyBin();
        _exitItem.Click += (_, _) => exit();

        _menu = new WinForms.ContextMenuStrip();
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
        if (dark)
        {
            _menu.Renderer = new WinForms.ToolStripProfessionalRenderer(new DarkColors());
            _menu.BackColor = Drawing.Color.FromArgb(24, 24, 24);
            _menu.ForeColor = Drawing.Color.White;
        }
        else
        {
            _menu.RenderMode = WinForms.ToolStripRenderMode.ManagerRenderMode;
            _menu.ResetBackColor();
            _menu.ResetForeColor();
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

    private sealed class DarkColors : WinForms.ProfessionalColorTable
    {
        private static readonly Drawing.Color Back = Drawing.Color.FromArgb(24, 24, 24);
        private static readonly Drawing.Color Hover = Drawing.Color.FromArgb(55, 55, 55);
        private static readonly Drawing.Color Border = Drawing.Color.FromArgb(85, 85, 85);

        public override Drawing.Color ToolStripDropDownBackground => Back;
        public override Drawing.Color ImageMarginGradientBegin => Back;
        public override Drawing.Color ImageMarginGradientMiddle => Back;
        public override Drawing.Color ImageMarginGradientEnd => Back;
        public override Drawing.Color MenuBorder => Border;
        public override Drawing.Color MenuItemBorder => Border;
        public override Drawing.Color MenuItemSelected => Hover;
        public override Drawing.Color MenuItemSelectedGradientBegin => Hover;
        public override Drawing.Color MenuItemSelectedGradientEnd => Hover;
        public override Drawing.Color SeparatorDark => Border;
        public override Drawing.Color SeparatorLight => Border;
    }
}
