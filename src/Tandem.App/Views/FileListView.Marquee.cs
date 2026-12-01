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
    private (int First, int Last)? _marqueeRange;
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
        _marqueeRange = null;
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

        // Rows covered, in content coordinates (unclamped, so off-screen rows count too).
        var contentTop = Math.Min(_marqueeStartContentY, _marqueeLast.Y - offset);
        var contentBottom = Math.Max(_marqueeStartContentY, _marqueeLast.Y - offset);
        SelectRows(contentTop, contentBottom);
    }

    private void SelectRows(double contentTop, double contentBottom)
    {
        var count = _bound?.Count ?? 0;
        var (firstRowY, pitch) = RowGeometry();
        (int, int)? range = null;
        if (count > 0 && pitch > 0)
        {
            var first = (int)Math.Floor((contentTop - firstRowY) / pitch);
            var last = (int)Math.Floor((contentBottom - firstRowY) / pitch);
            first = Math.Max(first, 0);
            last = Math.Min(last, count - 1);
            if (first <= last && contentBottom >= firstRowY) range = (first, last);
        }

        if (range == _marqueeRange) return;
        _marqueeRange = range;

        List.SelectedItems.Clear();
        foreach (var item in _marqueeBase) List.SelectedItems.Add(item);
        if (range is var (from, to))
            List.SelectRange(new ItemIndexRange(from, (uint)(to - from + 1)));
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

    /// <summary>The item whose row is at a point in list coordinates, or null (empty space).</summary>
    private FileItem? ItemAt(Point position)
    {
        if (_bound is not { Count: > 0 } items) return null;
        var (firstRowY, pitch) = RowGeometry();
        var index = (int)Math.Floor((position.Y - PanelOffsetY() - firstRowY) / pitch);
        return index >= 0 && index < items.Count ? items[index] : null;
    }

    /// <summary>
    /// Where the items panel's top is, in list coordinates (it moves up as the list scrolls).
    /// "Content Y" = list Y minus this, which stays fixed for a given row while scrolling.
    /// </summary>
    private double PanelOffsetY() =>
        List.ItemsPanelRoot is { } panel ? panel.TransformToVisual(List).TransformPoint(new Point(0, 0)).Y : 0;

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
