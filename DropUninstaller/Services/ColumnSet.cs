using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DropUninstaller.Services;

/// Column handling shared by the three list views: right-click a column
/// header to show/hide columns (remembered in AppSettings.HiddenColumns),
/// click a header to sort by it (the owner decides what sorting means; this
/// class only reports the click and draws the ▲/▼ indicator), drag a header
/// to reorder (AppSettings.ColumnOrder) or drag a divider to resize
/// (AppSettings.ColumnWidths).
public sealed class ColumnSet
{
    public sealed class Col
    {
        public required string Id { get; init; }
        public required GridViewColumn Column { get; init; }

        /// Passed to the sort callback when the header is clicked; null
        /// means the header isn't a sort button.
        public string? SortKey { get; init; }

        /// False for columns that must always stay (icon, name).
        public bool Hideable { get; init; } = true;

        public string Text { get; set; } = "";
    }

    private readonly string _listId;
    private readonly GridView _view;
    private readonly AppSettings _settings;
    private readonly Action<string> _sort;
    private List<Col> _cols;
    private bool _applyingVisibility;

    // Dragging a divider fires Width changes on every mouse move — batch
    // those into one save shortly after the drag settles, rather than
    // writing the settings file dozens of times a second.
    private readonly DispatcherTimer _widthSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private string? _sortKey;
    private bool _descending;

    public ColumnSet(string listId, ListView list, AppSettings settings, Action<string> sort, IEnumerable<Col> cols)
    {
        _listId = listId;
        _view = (GridView)list.View;
        _settings = settings;
        _sort = sort;
        _cols = cols.ToList();

        ApplyColumnOrder();
        ApplyColumnWidths();

        list.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(OnHeaderClick));

        _widthSaveTimer.Tick += (_, _) =>
        {
            _widthSaveTimer.Stop();
            _settings.Save();
        };

        var widthProperty = DependencyPropertyDescriptor.FromProperty(GridViewColumn.WidthProperty, typeof(GridViewColumn));
        foreach (var col in _cols)
        {
            var captured = col;
            widthProperty?.AddValueChanged(col.Column, (_, _) => OnWidthChanged(captured));
        }

        ApplyVisibility();
        RebuildMenu();

        ((INotifyCollectionChanged)_view.Columns).CollectionChanged += OnColumnsCollectionChanged;
    }

    /// Reorders _cols to match a saved AppSettings.ColumnOrder entry, if
    /// there is one. Columns not in the saved order (new ones added since)
    /// keep their original relative order, appended at the end.
    private void ApplyColumnOrder()
    {
        if (!_settings.ColumnOrder.TryGetValue(_listId, out var order))
            return;

        var byId = _cols.ToDictionary(c => c.Id);
        var ordered = new List<Col>();
        foreach (var id in order)
            if (byId.Remove(id, out var col))
                ordered.Add(col);
        ordered.AddRange(byId.Values);

        _cols = ordered;
    }

    private void ApplyColumnWidths()
    {
        foreach (var col in _cols)
            if (_settings.ColumnWidths.TryGetValue(KeyOf(col), out var width) && width > 0)
                col.Column.Width = width;
    }

    private void OnWidthChanged(Col col)
    {
        if (double.IsNaN(col.Column.Width))
            return;

        _settings.ColumnWidths[KeyOf(col)] = col.Column.Width;
        _widthSaveTimer.Stop();
        _widthSaveTimer.Start();
    }

    // The header row lets the user drag a column to a new position — that
    // changes _view.Columns directly, bypassing ApplyVisibility.
    private void OnColumnsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_applyingVisibility)
            return;

        var byId = _cols.ToDictionary(c => c.Id);
        var ordered = new List<Col>();
        foreach (var column in _view.Columns)
        {
            var id = _cols.First(c => ReferenceEquals(c.Column, column)).Id;
            if (byId.Remove(id, out var col))
                ordered.Add(col);
        }
        ordered.AddRange(byId.Values); // hidden columns, kept at the end

        _cols = ordered;
        _settings.ColumnOrder[_listId] = _cols.Select(c => c.Id).ToList();
        _settings.Save();
    }

    private string KeyOf(Col col) => $"{_listId}.{col.Id}";

    private bool IsHidden(Col col) => col.Hideable && _settings.HiddenColumns.Contains(KeyOf(col));

    /// Sets a column's header text (language change) and refreshes the
    /// header indicator and the right-click menu.
    public void SetText(string id, string text)
    {
        var col = _cols.FirstOrDefault(c => c.Id == id);
        if (col is null)
            return;

        col.Text = text;
        UpdateHeaders();
    }

    /// Call once after a batch of SetText calls (also rebuilds the menu,
    /// whose item labels are the same texts).
    public void TextsChanged()
    {
        UpdateHeaders();
        RebuildMenu();
    }

    public void SetSort(string? key, bool descending)
    {
        _sortKey = key;
        _descending = descending;
        UpdateHeaders();
    }

    private void UpdateHeaders()
    {
        foreach (var col in _cols)
        {
            var arrow = col.SortKey is not null && col.SortKey == _sortKey
                ? (_descending ? "  ▼" : "  ▲")
                : "";
            col.Column.Header = col.Text + arrow;
        }
    }

    private void ApplyVisibility()
    {
        var wanted = _cols.Where(c => !IsHidden(c)).Select(c => c.Column).ToList();
        if (_view.Columns.SequenceEqual(wanted))
            return;

        _applyingVisibility = true;
        try
        {
            _view.Columns.Clear();
            foreach (var column in wanted)
                _view.Columns.Add(column);
        }
        finally
        {
            _applyingVisibility = false;
        }
    }

    private void OnHeaderClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not GridViewColumnHeader { Column: { } column, Role: not GridViewColumnHeaderRole.Padding })
            return;

        var col = _cols.FirstOrDefault(c => ReferenceEquals(c.Column, column));
        if (col?.SortKey is { } key)
            _sort(key);
    }

    private void RebuildMenu()
    {
        var menu = new ContextMenu();

        foreach (var col in _cols.Where(c => c.Hideable))
        {
            var captured = col;
            var item = new MenuItem
            {
                Header = col.Text,
                IsCheckable = true,
                IsChecked = !IsHidden(col),
                StaysOpenOnClick = true
            };
            item.Click += (_, _) =>
            {
                var key = KeyOf(captured);
                _settings.HiddenColumns.RemoveAll(k => k == key);
                if (!item.IsChecked)
                    _settings.HiddenColumns.Add(key);

                _settings.Save();
                ApplyVisibility();
            };
            menu.Items.Add(item);
        }

        menu.Items.Add(new Separator());

        var showAll = new MenuItem { Header = AppLocalization.T("Alle kolommen tonen", "Show all columns") };
        showAll.Click += (_, _) =>
        {
            var prefix = _listId + ".";
            _settings.HiddenColumns.RemoveAll(k => k.StartsWith(prefix, StringComparison.Ordinal));
            _settings.Save();
            ApplyVisibility();
            RebuildMenu();
        };
        menu.Items.Add(showAll);

        _view.ColumnHeaderContextMenu = menu;
    }
}
