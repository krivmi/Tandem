using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tandem.Models;
using Windows.Foundation;
using VirtualKey = Windows.System.VirtualKey;
using WinRT;

namespace Tandem.Views;

/// <summary>
/// Rubber-band selection (press on empty space and drag a rectangle over rows) and "click empty
/// space to deselect". WinUI's ListView has neither. Rows are a fixed height, so the selected
/// range is computed from positions; rows that are scrolled out of view (and so don't exist
/// as controls) are selected too, and the list auto-scrolls near its top and bottom edges.
/// </summary>
public sealed partial class FileListView
{
    private const double DragThreshold = 4;
    private const double AutoScrollZone = 24;

    private bool _marqueeActive;
    private bool _marqueeShown;
    private Point _marqueeStart;          // where the press happened (list coordinates)
    private double _marqueeStartContentY; // same point, in "content" coordinates (stable while scrolling)
    private Point _marqueeLast;
    private List<FileItem> _marqueeBase = [];
    private DispatcherQueueTimer? _autoScroll;
    private ScrollViewer? _scroller;

    private void InitializeMarquee()
    {
        List.AddHandler(PointerPressedEvent, new PointerEventHandler(OnMarqueePressed), handledEventsToo: true);
        List.AddHandler(PointerMovedEvent, new PointerEventHandler(OnMarqueeMoved), handledEventsToo: true);
        List.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnMarqueeReleased), handledEventsToo: true);
        List.PointerCaptureLost += (_, _) => EndMarquee();
    }

    private void OnMarqueePressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(List);
        if (!point.Properties.IsLeftButtonPressed || !IsEmptySpace(e.OriginalSource as DependencyObject, point.Position)) return;

        var ctrl = IsDown(VirtualKey.Control);
        if (!ctrl) List.SelectedItems.Clear(); // click on empty space deselects, like Explorer

        _marqueeBase = ctrl ? SelectedItems.ToList() : [];
        _marqueeStart = point.Position;
        _marqueeLast = point.Position;
        _marqueeStartContentY = point.Position.Y - PanelOffsetY();
        _marqueeSignature = null;
        _marqueeShown = false;
        _marqueeActive = List.CapturePointer(e.Pointer);
        List.Focus(FocusState.Pointer);
        e.Handled = true;
    }

    private void OnMarqueeMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_marqueeActive) return;
        _marqueeLast = e.GetCurrentPoint(List).Position;

        if (!_marqueeShown && Math.Abs(_marqueeLast.X - _marqueeStart.X) < DragThreshold && Math.Abs(_marqueeLast.Y - _marqueeStart.Y) < DragThreshold)
            return;

        _marqueeShown = true;
        UpdateMarquee();
        UpdateAutoScroll();
        e.Handled = true;
    }

    private void OnMarqueeReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_marqueeActive) return;
        List.ReleasePointerCapture(e.Pointer);
        EndMarquee();
        e.Handled = true;
    }

    private void EndMarquee()
    {
        _marqueeActive = false;
        _marqueeShown = false;
        Marquee.Visibility = Visibility.Collapsed;
        _autoScroll?.Stop();
    }

    /// <summary>Redraws the rectangle and selects the rows it covers.</summary>
    private void UpdateMarquee()
    {
        var offset = PanelOffsetY();
        var startY = _marqueeStartContentY + offset; // where the start point is now (it scrolls with the rows)
        var width = List.ActualWidth;
        var height = List.ActualHeight;

        double left = Math.Clamp(Math.Min(_marqueeStart.X, _marqueeLast.X), 0, width);
        double right = Math.Clamp(Math.Max(_marqueeStart.X, _marqueeLast.X), 0, width);
        double top = Math.Clamp(Math.Min(startY, _marqueeLast.Y), 0, height);
        double bottom = Math.Clamp(Math.Max(startY, _marqueeLast.Y), 0, height);

        Canvas.SetLeft(Marquee, left);
        Canvas.SetTop(Marquee, top);
        Marquee.Width = Math.Max(1, right - left);
        Marquee.Height = Math.Max(1, bottom - top);
        Marquee.Visibility = Visibility.Visible;

        // Items covered, in content coordinates (unclamped, so off-screen items count too).
        var panelX = PanelOffset().X;
        SelectCovered(new Rect(
            new Point(Math.Min(_marqueeStart.X, _marqueeLast.X) - panelX, Math.Min(_marqueeStartContentY, _marqueeLast.Y - offset)),
            new Point(Math.Max(_marqueeStart.X, _marqueeLast.X) - panelX, Math.Max(_marqueeStartContentY, _marqueeLast.Y - offset))));
    }

    private string? _marqueeSignature;

    /// <summary>Selects the items whose cells intersect a rectangle (content coordinates), plus the Ctrl base selection.</summary>
    private void SelectCovered(Rect area)
    {
        var count = _bound?.Count ?? 0;
        var g = Geometry();
        var ranges = new List<(int First, int Last)>();
        if (count > 0 && area.Bottom >= g.Y0)
        {
            var row0 = Math.Max(0, (int)Math.Floor((area.Top - g.Y0) / g.H));
            var row1 = (int)Math.Floor((area.Bottom - g.Y0) / g.H);
            var col0 = g.Cols == 1 ? 0 : Math.Max(0, (int)Math.Floor((area.Left - g.X0) / g.W));
            var col1 = g.Cols == 1 ? 0 : Math.Min(g.Cols - 1, (int)Math.Floor((area.Right - g.X0) / g.W));
            for (var row = row0; row <= row1 && col0 <= col1; row++)
            {
                var first = row * g.Cols + col0;
                var last = Math.Min(row * g.Cols + col1, count - 1);
                if (first > last || first >= count) break;
                ranges.Add((first, last));
            }
        }

        var signature = string.Join(";", ranges);
        if (signature == _marqueeSignature) return;
        _marqueeSignature = signature;

        List.SelectedItems.Clear();
        foreach (var item in _marqueeBase) List.SelectedItems.Add(item);
        foreach (var (first, last) in ranges)
            List.SelectRange(new ItemIndexRange(first, (uint)(last - first + 1)));
    }

    // ---------------------------------------------------------------- auto-scroll

    private void UpdateAutoScroll()
    {
        var outside = _marqueeLast.Y < AutoScrollZone || _marqueeLast.Y > List.ActualHeight - AutoScrollZone;
        if (!outside)
        {
            _autoScroll?.Stop();
            return;
        }
        if (_autoScroll is null)
        {
            _autoScroll = DispatcherQueue.CreateTimer();
            _autoScroll.Interval = TimeSpan.FromMilliseconds(30);
            _autoScroll.Tick += (_, _) => AutoScrollTick();
        }
        if (!_autoScroll.IsRunning) _autoScroll.Start();
    }

    private void AutoScrollTick()
    {
        if (!_marqueeActive || FindScroller() is not { } scroller)
        {
            _autoScroll?.Stop();
            return;
        }

        // Faster the further past the edge the pointer is.
        double step = 0;
        if (_marqueeLast.Y < AutoScrollZone) step = -Math.Min(60, AutoScrollZone - _marqueeLast.Y + 4);
        else if (_marqueeLast.Y > List.ActualHeight - AutoScrollZone) step = Math.Min(60, _marqueeLast.Y - (List.ActualHeight - AutoScrollZone) + 4);
        if (step == 0) return;

        scroller.ChangeView(null, Math.Clamp(scroller.VerticalOffset + step, 0, scroller.ScrollableHeight), null, disableAnimation: true);
        UpdateMarquee();
    }

    // ---------------------------------------------------------------- geometry

    /// <summary>The item at a point in list coordinates (row in Details, tile in the icon views), or null.</summary>
    private FileItem? ItemAt(Point position)
    {
        if (_bound is not { Count: > 0 } items) return null;
        var g = Geometry();
        var offset = PanelOffset();
        var row = (int)Math.Floor((position.Y - offset.Y - g.Y0) / g.H);
        var col = g.Cols == 1 ? 0 : (int)Math.Floor((position.X - offset.X - g.X0) / g.W);
        if (row < 0 || col < 0 || col >= g.Cols) return null;
        var index = row * g.Cols + col;
        return index < items.Count ? items[index] : null;
    }

    /// <summary>
    /// Where the items panel's top-left is, in list coordinates (it moves up as the list scrolls).
    /// "Content" coordinates = list coordinates minus this; they stay fixed for an item while scrolling.
    /// </summary>
    private Point PanelOffset() =>
        List.ItemsPanelRoot is { } panel ? panel.TransformToVisual(List).TransformPoint(new Point(0, 0)) : new Point(0, 0);

    private double PanelOffsetY() => PanelOffset().Y;

    /// <summary>
    /// The item layout in panel coordinates: origin of item 0, cell size and items per row. Details
    /// is one column of fixed-height rows; the icon views are a grid of fixed-size tiles.
    /// </summary>
    private (double X0, double Y0, double W, double H, int Cols) Geometry()
    {
        if (_viewMode == Tandem.Core.Session.ViewMode.Details)
        {
            var (firstRowY, pitch) = RowGeometry();
            return (0, firstRowY, double.MaxValue, pitch, 1);
        }

        var (w, h) = TileSize(_viewMode);
        var panel = List.ItemsPanelRoot;
        var cols = Math.Max(1, (int)Math.Floor((panel?.ActualWidth ?? w) / w));
        if (panel is not null && _bound is { } items)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (List.ContainerFromIndex(i) is not UIElement container) continue;
                var p = container.TransformToVisual(panel).TransformPoint(new Point(0, 0));
                return (p.X - TileMargin - i % cols * w, p.Y - TileMargin - i / cols * h, w, h, cols);
            }
        }
        return (0, 0, w, h, cols);
    }

    /// <summary>Top of row 0 and the row-to-row distance, in panel coordinates, measured from live rows.</summary>
    private (double FirstRowY, double Pitch) RowGeometry()
    {
        if (List.ItemsPanelRoot is not { } panel || _bound is not { Count: > 0 } items) return (0, 32);
        for (var i = 0; i < items.Count - 1; i++)
        {
            if (List.ContainerFromIndex(i) is UIElement a && List.ContainerFromIndex(i + 1) is UIElement b)
            {
                var ya = a.TransformToVisual(panel).TransformPoint(new Point(0, 0)).Y;
                var yb = b.TransformToVisual(panel).TransformPoint(new Point(0, 0)).Y;
                var pitch = yb - ya;
                if (pitch > 0) return (ya - i * pitch, pitch);
            }
        }
        return List.ContainerFromIndex(0) is UIElement only
            ? (only.TransformToVisual(panel).TransformPoint(new Point(0, 0)).Y, Math.Max(1, ((FrameworkElement)only).ActualHeight))
            : (0, 32);
    }

    /// <summary>
    /// True when the press is not on a row and not on the scrollbar. (NativeAOT note: elements can
    /// arrive typed as base classes, so rows are recognised by their data and the scrollbar by
    /// its template part name, not by type.)
    /// </summary>
    private bool IsEmptySpace(DependencyObject? source, Point position)
    {
        if (position.X > List.ActualWidth - 18) return false; // vertical scrollbar strip
        for (var node = source; node is not null && !ReferenceEquals(node, List); node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement fe)
            {
                if (fe.DataContext is FileItem) return false;
                if (fe.Name.Contains("ScrollBar", StringComparison.Ordinal)) return false;
            }
        }
        return true;
    }

    private ScrollViewer? FindScroller()
    {
        if (_scroller is not null) return _scroller;
        var part = FindByName(List, "ScrollViewer");
        _scroller = part?.As<ScrollViewer>();
        return _scroller;
    }

    private static FrameworkElement? FindByName(DependencyObject parent, string name)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement fe && fe.Name == name) return fe;
            if (FindByName(child, name) is { } found) return found;
        }
        return null;
    }
}
