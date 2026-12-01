using System.Text.Json;
using System.Text.Json.Serialization;
using Tandem.Core.Diagnostics;
using Tandem.Core.Files;

namespace Tandem.Core.Session;

public enum ViewMode
{
    Details,
    MediumIcons,
    LargeIcons,
}

/// <summary>How one folder is shown: view and sort order.</summary>
public sealed record FolderView(ViewMode View, SortColumn SortColumn, bool Descending)
{
    public static FolderView Default { get; } = new(ViewMode.Details, SortColumn.Name, false);

    public SortOrder Sort => new(SortColumn, Descending);
}

/// <summary>
/// Remembers the view and sort order per folder, like Explorer. Keeps the most recently used
/// entries (up to <see cref="Capacity"/>) and saves to disk a moment after a change.
/// </summary>
public sealed class FolderViewStore
{
    public const int Capacity = 2000;
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(2);

    private readonly string _file;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, FolderViewEntry> _entries;
    private readonly Timer _saveTimer;

    public FolderViewStore(string file)
    {
        _file = file;
        _entries = Load(file);
        _saveTimer = new Timer(_ => SaveNow());
    }

    public FolderView? Get(string folder)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(Key(folder), out var entry)) return null;
            entry.LastUsed = DateTime.UtcNow.Ticks;
            return new FolderView(entry.View, entry.SortColumn, entry.Descending);
        }
    }

    public void Set(string folder, FolderView view)
    {
        lock (_gate)
        {
            _entries[Key(folder)] = new FolderViewEntry
            {
                View = view.View,
                SortColumn = view.SortColumn,
                Descending = view.Descending,
                LastUsed = DateTime.UtcNow.Ticks,
            };
            if (_entries.Count > Capacity)
            {
                // Forget the least recently used tenth in one go.
                foreach (var old in _entries.OrderBy(e => e.Value.LastUsed).Take(Capacity / 10).Select(e => e.Key).ToList())
                    _entries.Remove(old);
            }
        }
        _saveTimer.Change(SaveDelay, Timeout.InfiniteTimeSpan);
    }

    public int Count
    {
        get { lock (_gate) return _entries.Count; }
    }

    public void SaveNow()
    {
        string json;
        lock (_gate) json = JsonSerializer.Serialize(_entries, FolderViewJsonContext.Default.DictionaryStringFolderViewEntry);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not save folder views: {ex.Message}");
        }
    }

    private static string Key(string folder) => folder.TrimEnd('\\').ToUpperInvariant();

    private static Dictionary<string, FolderViewEntry> Load(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var loaded = JsonSerializer.Deserialize(File.ReadAllText(file), FolderViewJsonContext.Default.DictionaryStringFolderViewEntry);
                if (loaded is not null) return new Dictionary<string, FolderViewEntry>(loaded, StringComparer.Ordinal);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Ignoring unreadable folder views {file}: {ex.Message}");
        }
        return new Dictionary<string, FolderViewEntry>(StringComparer.Ordinal);
    }
}

public sealed class FolderViewEntry
{
    public ViewMode View { get; set; }
    public SortColumn SortColumn { get; set; }
    public bool Descending { get; set; }
    public long LastUsed { get; set; }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Dictionary<string, FolderViewEntry>))]
internal sealed partial class FolderViewJsonContext : JsonSerializerContext;
