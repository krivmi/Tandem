using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tandem.Controls;
using Tandem.Core.Files;
using Tandem.Models;
using Tandem.Services;
using Windows.System;

namespace Tandem.Views;

/// <summary>
/// Details view: virtualized rows (only visible rows exist), sortable and resizable columns,
/// multi-select. Knows nothing about navigation; it raises events instead.
/// </summary>
public sealed partial class FileListView : UserControl
{
    private sealed record Column(SortColumn Sort, string Title, double MinWidth, bool AlignRight = false);

    private static readonly Column[] Columns =
    [
        new(SortColumn.Name, "Name", 120),
        new(SortColumn.DateModified, "Date modified", 80),
        new(SortColumn.Type, "Type", 60),
        new(SortColumn.Size, "Size", 60, AlignRight: true),
    ];

    private readonly double[] _widths = [320, 160, 170, 96];
    private readonly FontIcon[] _sortGlyphs = new FontIcon[Columns.Length];
    private FolderContents? _contents;

    public FileListView()
    {
        InitializeComponent();
        BuildHeader();
    }

    /// <summary>User double-clicked or pressed Enter on these items.</summary>
    public event Action<IReadOnlyList<FileItem>>? ItemsInvoked;

    /// <summary>User pressed Backspace: go up.</summary>
    public event Action? UpRequested;

    /// <summary>User clicked a column header.</summary>
    public event Action<SortColumn>? SortRequested;

    public event Action? SelectionChanged;

    public IReadOnlyList<FileItem> SelectedItems => List.SelectedItems.OfType<FileItem>().ToList();

    public void Show(FolderContents contents)
    {
        _contents = contents;
        Bind(contents.Items);
        UpdateSortGlyphs(contents.Sort);
    }

    /// <summary>Call after <see cref="FolderContents.Resort"/> (the collection is replaced). Keeps the selection.</summary>
    public void ShowResorted(FolderContents contents)
    {
        var selected = SelectedItems;
        Bind(contents.Items);
        foreach (var item in selected) List.SelectedItems.Add(item);
        if (selected.Count > 0) List.ScrollIntoView(selected[0]);
        UpdateSortGlyphs(contents.Sort);
    }

    private System.Collections.ObjectModel.ObservableCollection<FileItem>? _bound;

    private void Bind(System.Collections.ObjectModel.ObservableCollection<FileItem> items)
    {
        if (_bound is not null) _bound.CollectionChanged -= OnItemsChanged;
        _bound = items;
        items.CollectionChanged += OnItemsChanged;
        List.ItemsSource = items;
        UpdateEmptyText();
    }

    private void OnItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => UpdateEmptyText();

    private void UpdateEmptyText() =>
        EmptyText.Visibility = _bound is { Count: 0 } ? Visibility.Visible : Visibility.Collapsed;

    public void Select(IEnumerable<string> names)
    {
        if (_contents is null) return;
        FileItem? first = null;
        foreach (var name in names)
        {
            var item = _contents.Find(name);
            if (item is null) continue;
            List.SelectedItems.Add(item);
            first ??= item;
        }
        if (first is not null) List.ScrollIntoView(first);
    }

    public void FocusList() => List.Focus(FocusState.Programmatic);

    private void BuildHeader()
    {
        for (var i = 0; i < Columns.Length; i++)
        {
            var col = Columns[i];
            var index = i;
            Header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(_widths[i]) });

            _sortGlyphs[i] = new FontIcon { Glyph = "", FontSize = 10, Visibility = Visibility.Collapsed };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            content.Children.Add(new TextBlock { Text = col.Title });
            content.Children.Add(_sortGlyphs[i]);

            var button = new Button
            {
                Content = content,
                Style = (Style)Application.Current.Resources["ColumnHeaderButtonStyle"],
                HorizontalContentAlignment = col.AlignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                Padding = col.AlignRight ? new Thickness(8, 0, 16, 0) : new Thickness(0, 0, 8, 0),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, col.Title);
            ToolTipService.SetToolTip(button, $"Sort by {col.Title.ToLowerInvariant()}");
            button.Click += (_, _) => SortRequested?.Invoke(col.Sort);
            Grid.SetColumn(button, i);
            Header.Children.Add(button);

            var splitter = new ColumnSplitter();
            splitter.Dragged += delta => Resize(index, delta);
            Grid.SetColumn(splitter, i);
            // Above the next column's header button, which would otherwise cover the half of the
            // grab area that sticks out past the column edge.
            Canvas.SetZIndex(splitter, 1);
            Header.Children.Add(splitter);
        }

        Header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
    }

    private void Resize(int column, double delta)
    {
        _widths[column] = Math.Max(Columns[column].MinWidth, _widths[column] + delta);
        Header.ColumnDefinitions[column].Width = new GridLength(_widths[column]);

        // Only realized (visible) rows exist; recycled rows get widths in ContainerContentChanging.
        // NativeAOT note: rows arrive typed as SelectorItem, not ListViewItem, so match the base class.
        if (List.ItemsPanelRoot is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (child is ContentControl { ContentTemplateRoot: Grid row }) ApplyWidths(row);
            }
        }
    }

    private void ApplyWidths(Grid row)
    {
        for (var i = 0; i < _widths.Length; i++)
        {
            var width = _widths[i];
            if (row.ColumnDefinitions[i].Width.Value != width)
                row.ColumnDefinitions[i].Width = new GridLength(width);
        }
    }

    private void UpdateSortGlyphs(SortOrder sort)
    {
        for (var i = 0; i < Columns.Length; i++)
        {
            var active = Columns[i].Sort == sort.Column;
            _sortGlyphs[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            _sortGlyphs[i].Glyph = sort.Descending ? "" : ""; // chevron down / up
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue) return;
        if (args.ItemContainer.ContentTemplateRoot is Grid row) ApplyWidths(row);
        if (args.Item is FileItem item) IconCache.Instance.Request(item);
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileItem item)
            ItemsInvoked?.Invoke(new[] { item });
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter:
                var selected = SelectedItems;
                if (selected.Count > 0) ItemsInvoked?.Invoke(selected);
                e.Handled = true;
                break;
            case VirtualKey.Back:
                UpRequested?.Invoke();
                e.Handled = true;
                break;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => SelectionChanged?.Invoke();
}
