using Tandem.Shell.Operations;

namespace Tandem.Services;

/// <summary>
/// The files currently cut to the clipboard (by Tandem, Explorer or any app), so the lists can
/// draw their icons faded until they are pasted or the clipboard changes.
/// </summary>
public static class CutFiles
{
    private static volatile HashSet<string> _paths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised on the UI thread when the set of cut files changes.</summary>
    public static event Action? Changed;

    /// <summary>Safe from any thread (the set is replaced, never modified).</summary>
    public static bool Contains(string path)
    {
        var paths = _paths;
        return paths.Count > 0 && paths.Contains(path);
    }

    /// <summary>Reads the clipboard again. Call on the UI thread after it changed.</summary>
    public static void Refresh()
    {
        var files = FileClipboard.HasFiles() ? FileClipboard.GetFiles(WindowHandle.Value) : null;
        var next = files is { Cut: true } cut
            ? new HashSet<string>(cut.Paths.Select(p => p.TrimEnd('\\')), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (next.SetEquals(_paths)) return;
        _paths = next;
        Changed?.Invoke();
    }
}
