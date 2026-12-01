using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Tandem.Views;

/// <summary>The filter box (Ctrl+F): narrows the folder to matching names while you type.</summary>
public sealed partial class PaneView
{
    private void InitializeFilter()
    {
        Files.ShownItemsChanged += UpdateFilterCount;
        Files.FilterCloseRequested += () => CloseFilter();
    }

    public bool IsFiltered => Files.IsFiltered;

    /// <summary>How many items the list shows (fewer than <see cref="ItemCount"/> while filtered).</summary>
    public int ShownCount => Files.ShownCount;

    /// <summary>Opens the filter box and puts the cursor in it.</summary>
    public void ShowFilter()
    {
        if (IsHome) return;
        FilterBar.Visibility = Visibility.Visible;
        DispatcherQueue.TryEnqueue(() =>
        {
            FilterBox.Focus(FocusState.Keyboard);
            FilterBox.SelectAll();
        });
    }

    /// <summary>Clears the filter and hides the box (on Esc, the × button, or another folder).</summary>
    public void CloseFilter(bool focusList = true)
    {
        if (FilterBar.Visibility == Visibility.Collapsed && !Files.IsFiltered) return;
        FilterBox.Text = "";
        Files.SetFilter("");
        FilterBar.Visibility = Visibility.Collapsed;
        if (focusList) DispatcherQueue.TryEnqueue(Files.FocusList);
    }

    private void OnFilterTextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e) => Files.SetFilter(FilterBox.Text);

    private void OnFilterKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Escape:
                e.Handled = true;
                CloseFilter();
                break;
            case VirtualKey.Enter or VirtualKey.Down:
                // On to the results, keeping the filter.
                e.Handled = true;
                Files.FocusFirstItem();
                break;
        }
    }

    private void OnFilterCloseClick(object sender, RoutedEventArgs e) => CloseFilter();

    private void UpdateFilterCount()
    {
        FilterCount.Text = Files.IsFiltered ? $"{Files.ShownCount:N0} of {ItemCount:N0}" : "";
        StatusChanged?.Invoke();
    }
}
