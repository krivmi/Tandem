namespace Tandem.Core.Navigation;

/// <summary>Back/forward history for one tab. Locations are paths or special ids like <see cref="Locations.Home"/>.</summary>
public sealed class NavigationHistory
{
    private const int MaxEntries = 100;
    private readonly List<string> _back = [];
    private readonly List<string> _forward = [];

    public NavigationHistory(string start) => Current = start;

    public string Current { get; private set; }

    public bool CanGoBack => _back.Count > 0;
    public bool CanGoForward => _forward.Count > 0;

    public IReadOnlyList<string> BackEntries => _back;
    public IReadOnlyList<string> ForwardEntries => _forward;

    /// <summary>Records a new location. Clears the forward list, like a browser.</summary>
    public void Navigate(string location)
    {
        if (Locations.AreSame(location, Current))
            return;

        _back.Add(Current);
        if (_back.Count > MaxEntries)
            _back.RemoveAt(0);
        _forward.Clear();
        Current = location;
    }

    /// <summary>Location that <see cref="GoBack"/> would move to, without moving.</summary>
    public string? PeekBack() => CanGoBack ? _back[^1] : null;

    public string? PeekForward() => CanGoForward ? _forward[^1] : null;

    public string GoBack()
    {
        if (!CanGoBack) throw new InvalidOperationException("Nothing to go back to.");
        _forward.Add(Current);
        Current = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        return Current;
    }

    public string GoForward()
    {
        if (!CanGoForward) throw new InvalidOperationException("Nothing to go forward to.");
        _back.Add(Current);
        Current = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        return Current;
    }

    /// <summary>Replaces the current entry (e.g. when the folder was renamed or deleted) without adding history.</summary>
    public void ReplaceCurrent(string location) => Current = location;
}
