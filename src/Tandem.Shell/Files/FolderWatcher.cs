using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Files;

/// <summary>What changed in a watched folder since the last batch.</summary>
public sealed class FolderChanges
{
    /// <summary>Names (not paths) that were created, changed or deleted. Check each on disk to see which.</summary>
    public HashSet<string> Names { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when Windows dropped events (buffer overflow): reload the whole folder.</summary>
    public bool NeedsFullReload { get; set; }
}

/// <summary>
/// Watches one folder (not subfolders) through ReadDirectoryChangesW and reports changes in
/// batches, at most every <see cref="Debounce"/>. Events arrive on a thread-pool thread.
/// </summary>
public sealed class FolderWatcher : IDisposable
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(120);

    private readonly FileSystemWatcher _watcher;
    private readonly Action<FolderChanges> _onChanges;
    private readonly Lock _gate = new();
    private readonly Timer _timer;
    private FolderChanges _pending = new();
    private bool _scheduled;
    private bool _disposed;

    private FolderWatcher(string folder, Action<FolderChanges> onChanges)
    {
        _onChanges = onChanges;
        _timer = new Timer(_ => Flush());
        _watcher = new FileSystemWatcher(folder)
        {
            IncludeSubdirectories = false,
            InternalBufferSize = 64 * 1024,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size
                | NotifyFilters.LastWrite | NotifyFilters.Attributes,
        };
        _watcher.Created += (_, e) => Add(e.Name);
        _watcher.Deleted += (_, e) => Add(e.Name);
        _watcher.Changed += (_, e) => Add(e.Name);
        _watcher.Renamed += (_, e) => { Add(e.OldName); Add(e.Name); };
        _watcher.Error += (_, e) =>
        {
            Log.Warn($"Folder watcher error for {folder}: {e.GetException().Message}");
            lock (_gate) _pending.NeedsFullReload = true;
            Schedule();
        };
        _watcher.EnableRaisingEvents = true;
    }

    /// <summary>Starts watching, or returns null when the folder can't be watched (some network shares, removed drives).</summary>
    public static FolderWatcher? TryStart(string folder, Action<FolderChanges> onChanges)
    {
        try
        {
            return new FolderWatcher(folder, onChanges);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Log.Warn($"Can't watch {folder}: {ex.Message}");
            return null;
        }
    }

    private void Add(string? name)
    {
        if (string.IsNullOrEmpty(name)) return;
        lock (_gate) _pending.Names.Add(name);
        Schedule();
    }

    // Throttle, not debounce: a long copy that keeps raising events still updates the view
    // every ~120 ms instead of waiting until it ends.
    private void Schedule()
    {
        lock (_gate)
        {
            if (_disposed || _scheduled) return;
            _scheduled = true;
            _timer.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Flush()
    {
        FolderChanges batch;
        lock (_gate)
        {
            if (_disposed) return;
            _scheduled = false;
            batch = _pending;
            _pending = new FolderChanges();
        }

        if (batch.Names.Count > 0 || batch.NeedsFullReload)
            _onChanges(batch);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _timer.Dispose();
    }
}
