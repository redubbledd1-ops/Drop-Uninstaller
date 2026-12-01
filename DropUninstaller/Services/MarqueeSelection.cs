using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace DropUninstaller.Services;

/// Explorer-style empty-space behaviour for a multi-select ListBox/ListView:
/// drag a rectangle from empty space to select the items it touches, click
/// empty space to clear the selection. Everything that starts ON an item
/// (click, Ctrl+click, Shift+click, right-click) is left entirely to the
/// control's own SelectionMode="Extended" handling.
///
/// The mouse is captured on the host panel around the list, never on the
/// list itself: a ListBox that holds mouse capture runs its own
/// drag-to-select and auto-scroll logic, which fights the rectangle.
public sealed class MarqueeSelection
{
    private readonly Panel _host;
    private readonly ListBox _list;
    private readonly Rectangle _rectangle;

    private Point? _start;
    private bool _dragging;
    private HashSet<object> _keepSelected = new();

    private MarqueeSelection(Panel host, ListBox list)
    {
        _host = host;
        _list = list;

        _rectangle = new Rectangle
        {
            Visibility = Visibility.Collapsed,
            Fill = new SolidColorBrush(Color.FromArgb(0x33, 0xAA, 0xAA, 0xAA)),
            Stroke = new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA)),
            StrokeThickness = 1
        };

        var overlay = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
        overlay.Children.Add(_rectangle);
        host.Children.Add(overlay);

        host.PreviewMouseLeftButtonDown += OnLeftButtonDown;
        host.PreviewMouseMove += OnMouseMove;
        host.PreviewMouseLeftButtonUp += OnLeftButtonUp;
        host.PreviewMouseRightButtonDown += OnRightButtonDown;
        host.PreviewMouseWheel += OnMouseWheel;
        host.LostMouseCapture += (_, _) => Reset();
    }

    /// <param name="host">Panel that directly contains <paramref name="list"/>;
    /// the selection rectangle is drawn in an overlay added to it.</param>
    public static void Attach(Panel host, ListBox list) => _ = new MarqueeSelection(host, list);

    private static bool AddsToSelection =>
        (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0;

    private void OnLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Reset();

        if (!IsEmptySpace(e.OriginalSource))
            return;

        _start = e.GetPosition(_host);
        _list.Focus();
        _host.CaptureMouse();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_start is not { } start)
            return;

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            Reset();
            return;
        }

        var position = e.GetPosition(_host);
        var current = new Point(
            Math.Clamp(position.X, 0, _host.ActualWidth),
            Math.Clamp(position.Y, 0, _host.ActualHeight));

        if (!_dragging)
        {
            if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;

            _dragging = true;
            _keepSelected = AddsToSelection ? _list.SelectedItems.Cast<object>().ToHashSet() : new();
            if (_keepSelected.Count == 0)
                _list.UnselectAll();
            _rectangle.Visibility = Visibility.Visible;
        }

        var area = new Rect(start, current);
        Canvas.SetLeft(_rectangle, area.X);
        Canvas.SetTop(_rectangle, area.Y);
        _rectangle.Width = area.Width;
        _rectangle.Height = area.Height;

        SelectItemsIn(area);
        e.Handled = true;
    }

    private void OnLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_start is null)
            return;

        var wasDragging = _dragging;
        Reset();

        if (wasDragging)
            e.Handled = true;
        else if (!AddsToSelection)
            _list.UnselectAll();
    }

    private void OnRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsEmptySpace(e.OriginalSource) && !AddsToSelection)
            _list.UnselectAll();
    }

    /// Item positions are measured against the rectangle's fixed start
    /// point, so the list must not scroll underneath it mid-drag.
    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_dragging)
            e.Handled = true;
    }

    private void SelectItemsIn(Rect area)
    {
        foreach (var item in _list.Items)
        {
            // Only on-screen items have a container; anything scrolled out
            // of view can't be inside the rectangle and keeps its state.
            if (_list.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem container)
                continue;

            var bounds = container.TransformToAncestor(_host).TransformBounds(new Rect(container.RenderSize));
            var selected = area.IntersectsWith(bounds) || _keepSelected.Contains(item);
            if (container.IsSelected != selected)
                container.IsSelected = selected;
        }
    }

    private void Reset()
    {
        if (_start is null)
            return;

        _start = null;
        _dragging = false;
        _keepSelected = new();
        _rectangle.Visibility = Visibility.Collapsed;

        if (_host.IsMouseCaptured)
            _host.ReleaseMouseCapture();
    }

    /// True when the press landed inside the list but not on an item,
    /// scroll bar or column header.
    private bool IsEmptySpace(object source)
    {
        for (var current = source as DependencyObject; current is not null; current = ParentOf(current))
        {
            if (ReferenceEquals(current, _list))
                return true;
            if (current is ListBoxItem or ScrollBar or GridViewColumnHeader)
                return false;
        }

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
}
