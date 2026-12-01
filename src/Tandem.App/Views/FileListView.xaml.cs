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
        new(SortColumn.Status, "Status", 50),
        new(SortColumn.DateModified, "Date modified", 80),
        new(SortColumn.Type, "Type", 60),
        new(SortColumn.Size, "Size", 60, AlignRight: true),
    ];

    // Name (index 0) fills whatever space is left, so a half-width pane still shows every
    // column. The other columns have fixed, user-resizable widths.
    private const double NameMinWidth = 120;
    private const int StatusColumn = 1;
    private const int TypeColumn = 3;
    private const double ComfortableNameWidth = 200;
    private readonly double[] _widths = [0, 64, 130, 120, 90];
    private readonly FontIcon[] _sortGlyphs = new FontIcon[Columns.Length];
    private readonly UIElement[] _headerCells = new UIElement[Columns.Length * 2];

    // Narrow panes (e.g. two panes in a small window) hide the Type column, which the icon
    // already conveys, rather than squeezing the names.
    private bool _typeHidden;
    // Status (OneDrive sync state) only shows in synced folders, like Explorer.
    private bool _statusShown;
    private double _availableWidth;
    private FolderContents? _contents;

    public FileListView()
    {
        InitializeComponent();
        BuildHeader();
        InitializeDragDrop();
        InitializeMarquee();
        SizeChanged += (_, e) => UpdateResponsiveColumns(e.NewSize.Width);
        Loaded += (_, _) => CutFiles.Changed += UpdateCutItems;
        List.CharacterReceived += OnCharacterReceived;
        Unloaded += (_, _) => CutFiles.Changed -= UpdateCutItems;
        // Middle-click a folder: open it in a new tab. Rows handle pointer presses themselves,
        // so listen to handled events too.
        List.AddHandler(PointerPressedEvent, new PointerEventHandler(OnListPointerPressed), handledEventsToo: true);
    }

    /// <summary>User middle-clicked a folder.</summary>
    public event Action<FileItem>? OpenInNewTabRequested;

    /// <summary>Tab pressed in the list: switch to the other pane. Returns true if it did.</summary>
    public Func<bool>? SwitchPaneRequested { get; set; }

    /// <summary>User double-clicked or pressed Enter on these items.</summary>
    public event Action<IReadOnlyList<FileItem>>? ItemsInvoked;

    /// <summary>Esc while filtered: the pane clears and closes its filter box.</summary>
    public event Action? FilterCloseRequested;

    /// <summary>User pressed Backspace: go up.</summary>
    public event Action? UpRequested;

    /// <summary>User clicked a column header.</summary>
    public event Action<SortColumn>? SortRequested;

    public event Action? SelectionChanged;

    public IReadOnlyList<FileItem> SelectedItems => List.SelectedItems.OfType<FileItem>().ToList();

    public void Show(FolderContents contents)
    {
        _contents = contents;
        SetStatusColumn(Tandem.Shell.Files.CloudFolders.IsInSyncRoot(contents.Path));
        Bind(contents.Items);
        UpdateSortGlyphs(contents.Sort);
    }

    /// <summary>Whether the Status column is showing (the folder is in OneDrive or another synced folder).</summary>
    public bool ShowsStatus => _statusShown;

    /// <summary>Call after <see cref="FolderContents.Resort"/> (the collection is replaced). Keeps the selection.</summary>
    public void ShowResorted(FolderContents contents)
    {
        var selected = SelectedItems;
        Bind(contents.Items);
        foreach (var item in selected.Where(IsShown)) List.SelectedItems.Add(item);
        if (selected.Count > 0) List.ScrollIntoView(selected[0]);
        UpdateSortGlyphs(contents.Sort);
    }

    // _source: all of the folder's items. _bound: what the list shows (the same collection, or the
    // items matching the filter).
    private System.Collections.ObjectModel.ObservableCollection<FileItem>? _source;
    private System.Collections.ObjectModel.ObservableCollection<FileItem>? _bound;
    private string _filter = "";
    private bool _refilterQueued;

    /// <summary>Raised when the shown items change because of the filter (for "3 of 120").</summary>
    public event Action? ShownItemsChanged;

    public bool IsFiltered => _filter.Length > 0;

    public int ShownCount => _bound?.Count ?? 0;

    private bool IsShown(FileItem item) => _filter.Length == 0 || NameFilter.Matches(item.Name, _filter);

    /// <summary>Shows only the items whose name matches (see <see cref="NameFilter"/>); empty shows all.</summary>
    public void SetFilter(string filter)
    {
        filter = filter.Trim();
        if (filter == _filter) return;
        _filter = filter;
        ShowFiltered();
    }

    private void Bind(System.Collections.ObjectModel.ObservableCollection<FileItem> items)
    {
        if (_source is not null) _source.CollectionChanged -= OnItemsChanged;
        _source = items;
        items.CollectionChanged += OnItemsChanged;
        ShowFiltered();
    }

    private void ShowFiltered()
    {
        if (_source is null) return;
        var selected = SelectedItems;
        _bound = _filter.Length == 0
            ? _source
            : new System.Collections.ObjectModel.ObservableCollection<FileItem>(_source.Where(IsShown));
        List.ItemsSource = _bound;
        foreach (var item in selected.Where(IsShown)) List.SelectedItems.Add(item);
        UpdateEmptyText();
        ShownItemsChanged?.Invoke();
    }

    private void OnItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_filter.Length == 0)
        {
            UpdateEmptyText();
            return;
        }
        // Filtered: rebuild the shown list once after a burst of live changes.
        if (_refilterQueued) return;
        _refilterQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _refilterQueued = false;
            ShowFiltered();
        });
    }

    /// <summary>Files were cut (or the clipboard changed): fade or restore their icons.</summary>
    private void UpdateCutItems()
    {
        if (_source is null) return;
        foreach (var item in _source) item.IsCut = CutFiles.Contains(item.FullPath);
    }

    private void UpdateEmptyText()
    {
        var empty = _bound is { Count: 0 };
        EmptyText.Text = _filter.Length > 0 ? $"No items match \u201C{_filter}\u201D." : "This folder is empty.";
        var wasFocused = EmptyState.FocusState != FocusState.Unfocused;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        // A file appeared in an empty folder while it had focus: move focus to the list.
        if (!empty && wasFocused) List.Focus(FocusState.Programmatic);
    }

    public void Select(IEnumerable<string> names)
    {
        if (_contents is null) return;
        FileItem? first = null;
        foreach (var name in names)
        {
            var item = _contents.Find(name);
            if (item is null || !IsShown(item)) continue;
            List.SelectedItems.Add(item);
            first ??= item;
        }
        if (first is not null) List.ScrollIntoView(first);
    }

    /// <summary>Selects exactly these names (others are deselected) and scrolls to the first.</summary>
    public void SelectOnly(IEnumerable<string> names)
    {
        List.SelectedItems.Clear();
        Select(names);
    }

    /// <summary>Focuses the selected item, or selects and focuses the first one (Down from the filter box).</summary>
    public void FocusFirstItem()
    {
        if (_bound is not { Count: > 0 } items)
        {
            FocusList();
            return;
        }
        var item = SelectedItems.FirstOrDefault() ?? items[0];
        if (List.SelectedItems.Count == 0) List.SelectedItems.Add(item);
        List.ScrollIntoView(item);
        DispatcherQueue.TryEnqueue(() =>
        {
            List.UpdateLayout();
            if (List.ContainerFromItem(item) is Control row) row.Focus(FocusState.Keyboard);
            else List.Focus(FocusState.Keyboard);
        });
    }

    /// <summary>Focuses the list, or the "empty folder" area when there is nothing to focus in the list.</summary>
    public void FocusList()
    {
        if (_bound is { Count: 0 }) EmptyState.Focus(FocusState.Programmatic);
        else List.Focus(FocusState.Programmatic);
    }

    private void BuildHeader()
    {
        for (var i = 0; i < Columns.Length; i++)
        {
            var col = Columns[i];
            var index = i;
            Header.ColumnDefinitions.Add(i == 0
                ? new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = NameMinWidth }
                : new ColumnDefinition { Width = new GridLength(EffectiveWidth(i)) });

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
                // Like Explorer: headers are not tab stops, and clicking one keeps keyboard focus
                // in the file list. (Focus left on a header also let a stray Enter re-sort the list.)
                IsTabStop = false,
                AllowFocusOnInteraction = false,
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, col.Title);
            ToolTipService.SetToolTip(button, $"Sort by {col.Title.ToLowerInvariant()}");
            button.Click += (_, _) => SortRequested?.Invoke(col.Sort);
            Grid.SetColumn(button, i);
            Header.Children.Add(button);
            _headerCells[i * 2] = button;

            var splitter = new ColumnSplitter();
            splitter.Dragged += delta => Resize(index, delta);
            Grid.SetColumn(splitter, i);
            // Above the next column's header button, which would otherwise cover the half of the
            // grab area that sticks out past the column edge.
            Canvas.SetZIndex(splitter, 1);
            Header.Children.Add(splitter);
            _headerCells[i * 2 + 1] = splitter;
        }
        ApplyHeaderVisibility();

    }

    /// <summary>
    /// Dragging the edge after a fixed column changes that column (and Name absorbs the rest).
    /// Dragging the edge after Name trades width between Name and Date: right = more Name.
    /// </summary>
    private void Resize(int edge, double delta)
    {
        var column = edge;
        if (edge == 0)
        {
            // Name's edge trades with the first visible column after it (Status is often hidden).
            column = 1;
            while (column < Columns.Length - 1 && IsHidden(column)) column++;
            delta = -delta;
        }
        _widths[column] = Math.Max(Columns[column].MinWidth, _widths[column] + delta);
        Header.ColumnDefinitions[column].Width = new GridLength(EffectiveWidth(column));
        ApplyToRealizedRows();
    }

    private bool IsHidden(int column) =>
        (column == TypeColumn && _typeHidden) || (column == StatusColumn && !_statusShown);

    private double EffectiveWidth(int column) => IsHidden(column) ? 0 : _widths[column];

    private void SetStatusColumn(bool shown)
    {
        if (shown == _statusShown) return;
        _statusShown = shown;
        UpdateResponsiveColumns(_availableWidth, force: true);
    }

    private void UpdateResponsiveColumns(double available, bool force = false)
    {
        _availableWidth = available;
        var fixedWidth = 16.0; // header/row padding
        for (var i = 1; i < _widths.Length; i++)
            if (i != TypeColumn && !IsHidden(i)) fixedWidth += _widths[i];
        fixedWidth += _widths[TypeColumn];
        var hide = available > 0 && available < ComfortableNameWidth + fixedWidth;
        if (hide == _typeHidden && !force) return;

        _typeHidden = hide;
        ApplyHeaderVisibility();
        ApplyToRealizedRows();
    }

    private void ApplyHeaderVisibility()
    {
        for (var i = 1; i < Columns.Length; i++)
        {
            var visibility = IsHidden(i) ? Visibility.Collapsed : Visibility.Visible;
            _headerCells[i * 2].Visibility = visibility;
            _headerCells[i * 2 + 1].Visibility = visibility;
            Header.ColumnDefinitions[i].Width = new GridLength(EffectiveWidth(i));
        }
    }

    private void ApplyToRealizedRows()
    {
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
        // A zero-width grid column doesn't clip its content, so hide hidden columns' cells too.
        // (Row children are: name, status, date, type, size, in that order.)
        for (var i = 1; i < _widths.Length; i++)
        {
            var visibility = IsHidden(i) ? Visibility.Collapsed : Visibility.Visible;
            if (row.Children.Count > i && row.Children[i].Visibility != visibility)
                row.Children[i].Visibility = visibility;

            var width = EffectiveWidth(i);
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
        if (_viewMode == Tandem.Core.Session.ViewMode.Details && args.ItemContainer.ContentTemplateRoot is Grid row) ApplyWidths(row);
        PrepareContainer(args);
    }

    private void OnDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileItem item)
            ItemsInvoked?.Invoke(new[] { item });
    }

    private readonly TypeAhead _typeAhead = new();

    /// <summary>Typing letters jumps to the item whose name starts with them, like Explorer.</summary>
    private void OnCharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        var c = e.Character;
        if (_bound is not { Count: > 0 } items || char.IsControl(c) || IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu))
            return;
        var now = Environment.TickCount64;
        if (c == ' ' && !_typeAhead.IsActive(now)) return; // a lone space keeps its usual meaning

        e.Handled = true;
        var current = FocusManager.GetFocusedElement(XamlRoot) is DependencyObject focused && List.IndexFromContainer(focused) is >= 0 and var i
            ? i
            : List.SelectedIndex;
        var index = _typeAhead.Type(c, now, items.Count, n => items[n].DisplayName, current);
        if (index < 0) return;

        var item = items[index];
        List.SelectedItems.Clear();
        List.SelectedItems.Add(item);
        List.ScrollIntoView(item);
        // Move keyboard focus too, so arrow keys continue from here. WinUI settles focus after
        // the key event, so do it a moment later.
        DispatcherQueue.TryEnqueue(() =>
        {
            List.UpdateLayout();
            (List.ContainerFromItem(item) as Control)?.Focus(FocusState.Keyboard);
        });
    }

    private void OnListKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            case VirtualKey.Enter when IsDown(VirtualKey.Menu):
                CommandRequested?.Invoke(FileCommand.Properties); // Alt+Enter
                e.Handled = true;
                break;
            case VirtualKey.Enter:
                var selected = SelectedItems;
                if (selected.Count > 0) ItemsInvoked?.Invoke(selected);
                e.Handled = true;
                break;
            case VirtualKey.Application:
            case VirtualKey.F10 when IsDown(VirtualKey.Shift):
                ShowMenuFromKeyboard();
                e.Handled = true;
                break;
            case VirtualKey.Back:
                UpRequested?.Invoke();
                e.Handled = true;
                break;
            case VirtualKey.Escape when IsFiltered:
                FilterCloseRequested?.Invoke();
                e.Handled = true;
                break;
            case VirtualKey.Tab when !IsDown(VirtualKey.Shift) && !IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Menu):
                // Total Commander habit. Without a second pane, Tab keeps its normal focus behaviour.
                if (SwitchPaneRequested?.Invoke() == true) e.Handled = true;
                break;
            default:
                if (IsDown(VirtualKey.Control) && IsDown(VirtualKey.Shift) && ViewForKey(e.Key) is { } view)
                {
                    e.Handled = true;
                    ViewModeRequested?.Invoke(view);
                    break;
                }
                // File commands (Ctrl+C, Delete, F2, F5, ...) only act while the file list has focus,
                // so they never interfere with typing in the address bar.
                if (CommandForKey(e.Key) is { } command)
                {
                    e.Handled = true;
                    CommandRequested?.Invoke(command);
                }
                break;
        }
    }

    private static bool IsDown(VirtualKey key) =>
        Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void OnListPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(List).Properties.IsMiddleButtonPressed) return;
        if ((e.OriginalSource as FrameworkElement)?.DataContext is FileItem { IsDirectory: true } item)
        {
            OpenInNewTabRequested?.Invoke(item);
            e.Handled = true;
        }
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => SelectionChanged?.Invoke();
}
