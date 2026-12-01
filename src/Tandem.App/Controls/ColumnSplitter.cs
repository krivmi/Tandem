using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Tandem.Controls;

/// <summary>Thin drag handle between two column headers. Shows the resize cursor and reports horizontal drags.</summary>
public sealed partial class ColumnSplitter : Grid
{
    private double _startX;
    private bool _dragging;

    public ColumnSplitter()
    {
        Width = 9;
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent); // makes the whole strip hit-testable
        HorizontalAlignment = HorizontalAlignment.Right;
        Margin = new Thickness(0, 0, -5, 0);
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);

        Children.Add(new Border
        {
            Width = 1,
            Margin = new Thickness(0, 8, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
        });

        PointerPressed += OnPressed;
        PointerMoved += OnMoved;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => _dragging = false;
    }

    /// <summary>Horizontal movement since the previous event, in pixels (device-independent).</summary>
    public event Action<double>? Dragged;

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(null);
        if (!point.Properties.IsLeftButtonPressed) return;

        _startX = point.Position.X;
        _dragging = CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        var x = e.GetCurrentPoint(null).Position.X;
        var delta = x - _startX;
        if (Math.Abs(delta) < 1) return;
        _startX = x;
        Dragged?.Invoke(delta);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        e.Handled = true;
    }
}
