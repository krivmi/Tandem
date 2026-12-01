using Tandem.Core.Navigation;
using Tandem.Core.Paths;

namespace Tandem.Core.Tabs;

/// <summary>One tab: where it is. The pane keeps the tab's history and view next to it.</summary>
public sealed class TabState(string location)
{
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Current folder path or <see cref="Locations.Home"/>. Updated as the tab navigates.</summary>
    public string Location { get; set; } = location;

    /// <summary>Text on the tab: "Home", "C:" for a drive root, otherwise the folder name.</summary>
    public string Title
    {
        get
        {
            if (Locations.IsHome(Location)) return "Home";
            var segments = PathSegments.Split(Location);
            return segments.Count > 0 ? segments[^1].Name : Location;
        }
    }
}

/// <summary>
/// The tabs of one pane, browser-style: new tabs open next to the active one, closing the
/// active tab activates its right neighbour (or the left one at the end), and recently closed
/// tabs can be reopened. A pane always has at least one tab.
/// </summary>
public sealed class TabList
{
    private const int MaxClosed = 20;

    private readonly List<TabState> _tabs = [];
    private readonly List<string> _closed = [];

    public TabList(string location = Locations.Home)
    {
        _tabs.Add(new TabState(location));
        Active = _tabs[0];
    }

    public IReadOnlyList<TabState> Tabs => _tabs;

    public TabState Active { get; private set; }

    public int ActiveIndex => _tabs.IndexOf(Active);

    public int Count => _tabs.Count;

    public bool CanReopenClosed => _closed.Count > 0;

    /// <summary>Raised after the active tab changes (by Add, Close, Activate, ...).</summary>
    public event Action<TabState>? ActiveChanged;

    /// <summary>Opens a tab right after the active one (Ctrl+T, middle-click a folder).</summary>
    public TabState Add(string location, bool activate = true)
    {
        var tab = new TabState(location);
        _tabs.Insert(ActiveIndex + 1, tab);
        if (activate) SetActive(tab);
        return tab;
    }

    /// <summary>Opens a copy of a tab right after it, and activates the copy.</summary>
    public TabState Duplicate(TabState tab)
    {
        var copy = new TabState(tab.Location);
        _tabs.Insert(IndexOfOrThrow(tab) + 1, copy);
        SetActive(copy);
        return copy;
    }

    /// <summary>
    /// Closes a tab. Returns false (and closes nothing) when it is the pane's only tab, so the
    /// caller decides what that means: close the second pane, or keep the window open.
    /// </summary>
    public bool Close(TabState tab)
    {
        var index = IndexOfOrThrow(tab);
        if (_tabs.Count == 1) return false;

        _tabs.RemoveAt(index);
        _closed.Add(tab.Location);
        if (_closed.Count > MaxClosed) _closed.RemoveAt(0);

        if (ReferenceEquals(tab, Active))
            SetActive(_tabs[Math.Min(index, _tabs.Count - 1)]);
        return true;
    }

    /// <summary>Closes every tab except <paramref name="keep"/>.</summary>
    public void CloseOthers(TabState keep)
    {
        IndexOfOrThrow(keep);
        foreach (var tab in _tabs.Where(t => !ReferenceEquals(t, keep)).ToList())
            Close(tab);
        SetActive(keep);
    }

    /// <summary>Reopens the most recently closed tab next to the active one (Ctrl+Shift+T).</summary>
    public TabState? ReopenClosed()
    {
        if (_closed.Count == 0) return null;
        var location = _closed[^1];
        _closed.RemoveAt(_closed.Count - 1);
        return Add(location);
    }

    public void Activate(TabState tab)
    {
        IndexOfOrThrow(tab);
        SetActive(tab);
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab: next or previous tab, wrapping around.</summary>
    public void ActivateNext(bool backwards = false)
    {
        var step = backwards ? -1 : 1;
        SetActive(_tabs[(ActiveIndex + step + _tabs.Count) % _tabs.Count]);
    }

    /// <summary>Drag-to-reorder: moves a tab to a new index (clamped to the valid range).</summary>
    public void Move(TabState tab, int newIndex)
    {
        _tabs.RemoveAt(IndexOfOrThrow(tab));
        _tabs.Insert(Math.Clamp(newIndex, 0, _tabs.Count), tab);
    }

    private void SetActive(TabState tab)
    {
        if (ReferenceEquals(tab, Active)) return;
        Active = tab;
        ActiveChanged?.Invoke(tab);
    }

    private int IndexOfOrThrow(TabState tab)
    {
        var index = _tabs.IndexOf(tab);
        return index >= 0 ? index : throw new ArgumentException("The tab is not in this list.", nameof(tab));
    }
}
