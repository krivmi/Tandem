using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Navigation;
using Tandem.Core.Paths;
using Tandem.Core.Session;
using Tandem.Core.Tabs;

namespace Tandem.Views;

/// <summary>
/// One pane: a tab strip plus one <see cref="PaneView"/> per tab. Only the active tab's view is
/// visible; the others stay alive (scroll position, selection, live updates) but hidden. A tab's
/// view is created the first time the tab is shown, so restoring many tabs is cheap.
/// </summary>
public sealed partial class TabbedPane : UserControl
{
    private sealed class TabEntry(TabViewItem item)
    {
        public TabViewItem Item { get; } = item;
        public PaneView? View { get; set; }
    }

    private readonly Dictionary<TabState, TabEntry> _entries = [];
    private TabList _tabs = new();
    private bool _syncing;

    public TabbedPane(PaneSession session)
    {
        InitializeComponent();

        // Pane activation: any focus or click inside the pane makes it the active pane.
        GotFocus += (_, _) => Activated?.Invoke(this); // bubbles up from every child
        AddHandler(PointerPressedEvent, new PointerEventHandler((_, _) => Activated?.Invoke(this)), handledEventsToo: true);

        Restore(session);
    }

    /// <summary>The view of the active tab (created on demand).</summary>
    public PaneView ActiveView => EnsureView(_tabs.Active);

    public int TabCount => _tabs.Count;

    /// <summary>Views of tabs that have been opened (tabs never shown have no view yet).</summary>
    public IEnumerable<PaneView> LoadedViews => _entries.Values.Select(e => e.View).OfType<PaneView>();

    /// <summary>The pane was clicked or received focus.</summary>
    public event Action<TabbedPane>? Activated;

    /// <summary>The active tab changed, or the active tab navigated somewhere else.</summary>
    public event Action? ActiveLocationChanged;

    /// <summary>Item counts, selection or loading state of the active tab changed.</summary>
    public event Action? ActiveStatusChanged;

    /// <summary>Tabs were added, closed, moved or navigated: the session should be saved.</summary>
    public event Action? SessionChanged;

    /// <summary>The user tried to close the pane's only tab (the window decides: close the pane or ignore).</summary>
    public event Action<TabbedPane>? LastTabCloseRequested;

    /// <summary>Tab pressed in a file list. Returns true if the window switched panes.</summary>
    public Func<bool>? SwitchPaneRequested { get; set; }

    /// <summary>F5/F6 in one of this pane's tabs: copy or move these paths to the other pane.</summary>
    public event Action<PaneView, IReadOnlyList<string>, bool>? TransferRequested;

    /// <summary>Whether a second pane is open (the window answers).</summary>
    public Func<bool>? HasOtherPane { get; set; }

    /// <summary>Accent frame for the active pane; only shown when two panes are open.</summary>
    public void SetHighlight(bool on) =>
        Frame.BorderBrush = on
            ? (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
            : new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    public PaneSession ToSession() => new()
    {
        Tabs = _tabs.Tabs.Select(t => t.Location).ToList(),
        ActiveTab = _tabs.ActiveIndex,
    };

    // ---------------------------------------------------------------- tab commands

    public void NewTab(string location, bool activate = true)
    {
        var tab = _tabs.Add(location, activate);
        InsertItem(tab);
        if (activate) ShowActive(focus: true);
        SessionChanged?.Invoke();
    }

    public void DuplicateTab(TabState tab)
    {
        var copy = _tabs.Duplicate(tab);
        InsertItem(copy);
        ShowActive(focus: true);
        SessionChanged?.Invoke();
    }

    public void CloseActiveTab() => CloseTab(_tabs.Active);

    public void CloseTab(TabState tab)
    {
        if (!_tabs.Close(tab))
        {
            LastTabCloseRequested?.Invoke(this);
            return;
        }

        if (_entries.Remove(tab, out var entry))
        {
            entry.View?.Close();
            if (entry.View is not null) Host.Children.Remove(entry.View);
            _syncing = true;
            try { Strip.TabItems.Remove(entry.Item); }
            finally { _syncing = false; }
        }
        ShowActive(focus: true);
        SessionChanged?.Invoke();
    }

    public void CloseOtherTabs(TabState keep)
    {
        foreach (var tab in _tabs.Tabs.Where(t => !ReferenceEquals(t, keep)).ToList())
            CloseTab(tab);
    }

    public void ReopenClosedTab()
    {
        if (_tabs.ReopenClosed() is not { } tab) return;
        InsertItem(tab);
        ShowActive(focus: true);
        SessionChanged?.Invoke();
    }

    public void NextTab(bool backwards)
    {
        if (_tabs.Count < 2) return;
        _tabs.ActivateNext(backwards);
        ShowActive(focus: true);
    }

    /// <summary>Stops all folder watchers. Call before removing the pane.</summary>
    public void CloseAll()
    {
        foreach (var entry in _entries.Values) entry.View?.Close();
    }

    public void FocusContent() => ActiveView.FocusContent();

    // ---------------------------------------------------------------- building

    private void Restore(PaneSession session)
    {
        _tabs = new TabList(session.Tabs[0]);
        foreach (var location in session.Tabs.Skip(1))
        {
            var tab = _tabs.Add(location, activate: false);
            _tabs.Move(tab, _tabs.Count); // keep the saved order (Add inserts next to the active tab)
        }
        _tabs.Activate(_tabs.Tabs[Math.Clamp(session.ActiveTab, 0, _tabs.Count - 1)]);

        foreach (var tab in _tabs.Tabs) InsertItem(tab);
        ShowActive(focus: false);
    }

    private void InsertItem(TabState tab)
    {
        var item = new TabViewItem();
        var entry = new TabEntry(item);
        _entries[tab] = entry;
        UpdateHeader(tab);

        // Middle-click a tab to close it, like in a browser.
        item.AddHandler(PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (e.GetCurrentPoint(item).Properties.IsMiddleButtonPressed)
            {
                e.Handled = true;
                CloseTab(tab);
            }
        }), handledEventsToo: true);

        var menu = new MenuFlyout();
        menu.Items.Add(MenuItem("New tab", "", () => NewTab(Locations.Home)));
        menu.Items.Add(MenuItem("Duplicate tab", "", () => DuplicateTab(tab)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MenuItem("Close tab", "", () => CloseTab(tab)));
        menu.Items.Add(MenuItem("Close other tabs", null, () => CloseOtherTabs(tab)));
        menu.Items.Add(MenuItem("Reopen closed tab", "", ReopenClosedTab));
        item.ContextFlyout = menu;

        _syncing = true;
        try { Strip.TabItems.Insert(_tabs.Tabs.ToList().IndexOf(tab), item); }
        finally { _syncing = false; }
    }

    private static MenuFlyoutItem MenuItem(string text, string? glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (glyph is not null) item.Icon = new FontIcon { Glyph = glyph };
        item.Click += (_, _) => action();
        return item;
    }

    private PaneView EnsureView(TabState tab)
    {
        var entry = _entries[tab];
        if (entry.View is not null) return entry.View;

        var view = new PaneView { Visibility = Visibility.Collapsed };
        entry.View = view;
        Host.Children.Add(view);

        view.LocationChanged += () =>
        {
            tab.Location = view.Location;
            UpdateHeader(tab);
            SessionChanged?.Invoke();
            if (ReferenceEquals(tab, _tabs.Active)) ActiveLocationChanged?.Invoke();
        };
        view.StatusChanged += () =>
        {
            if (ReferenceEquals(tab, _tabs.Active)) ActiveStatusChanged?.Invoke();
        };
        view.OpenInNewTabRequested += location => NewTab(location, activate: false);
        view.SwitchPaneRequested = () => SwitchPaneRequested?.Invoke() ?? false;
        view.TransferRequested += (paths, move) => TransferRequested?.Invoke(view, paths, move);
        view.HasOtherPane = () => HasOtherPane?.Invoke() == true;

        if (!Locations.IsHome(tab.Location))
            _ = view.OpenAsync(tab.Location);
        return view;
    }

    /// <summary>Shows the active tab's view (creating it if needed) and hides the others.</summary>
    private void ShowActive(bool focus)
    {
        var active = _tabs.Active;
        var view = EnsureView(active);
        foreach (var (tab, entry) in _entries)
        {
            if (entry.View is not null)
                entry.View.Visibility = ReferenceEquals(tab, active) ? Visibility.Visible : Visibility.Collapsed;
        }

        _syncing = true;
        try { Strip.SelectedItem = _entries[active].Item; }
        finally { _syncing = false; }

        if (focus) DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, view.FocusContent);
        _ = view.CheckLocationAsync(); // a background tab's folder may have gone meanwhile
        ActiveLocationChanged?.Invoke();
        ActiveStatusChanged?.Invoke();
    }

    private void UpdateHeader(TabState tab)
    {
        var item = _entries[tab].Item;
        item.Header = tab.Title;
        item.IconSource = new FontIconSource { Glyph = TabGlyph(tab.Location) };
        ToolTipService.SetToolTip(item, Locations.IsHome(tab.Location) ? "Home" : tab.Location);
    }

    private static string TabGlyph(string location)
    {
        if (Locations.IsHome(location)) return "";
        return PathSegments.Split(location).Count == 1 ? "" : ""; // drive or folder
    }

    private TabState? TabFor(object? item) =>
        _entries.FirstOrDefault(kv => ReferenceEquals(kv.Value.Item, item)).Key;

    // ---------------------------------------------------------------- TabView events

    private void OnAddTabClick(TabView sender, object args) => NewTab(Locations.Home);

    private void OnTabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (TabFor(args.Tab) is { } tab) CloseTab(tab);
    }

    private void OnStripSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || TabFor(Strip.SelectedItem) is not { } tab || ReferenceEquals(tab, _tabs.Active)) return;
        _tabs.Activate(tab);
        ShowActive(focus: false);
        SessionChanged?.Invoke();
    }

    /// <summary>The user reordered tabs by dragging: copy the strip's new order into the model.</summary>
    private void OnTabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args)
    {
        var order = Strip.TabItems.Select(TabFor).OfType<TabState>().ToList();
        for (var i = 0; i < order.Count; i++) _tabs.Move(order[i], i);
        SessionChanged?.Invoke();
    }
}
