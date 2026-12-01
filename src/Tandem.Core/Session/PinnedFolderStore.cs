using System.Text.Json;
using System.Text.Json.Serialization;
using Tandem.Core.Diagnostics;

namespace Tandem.Core.Session;

/// <summary>A folder pinned to the sidebar (and the Home page).</summary>
public sealed record PinnedFolder(string Name, string Path);

/// <summary>
/// The user's pinned folders, in their order. Starts with the standard folders (Desktop,
/// Downloads, ...) until the user changes something; every change is saved right away.
/// </summary>
public sealed class PinnedFolderStore
{
    private readonly string _file;
    private readonly Lock _gate = new();
    private List<PinnedFolder> _items;

    public PinnedFolderStore(string file, Func<IEnumerable<PinnedFolder>> defaults)
    {
        _file = file;
        _items = Load(file) ?? defaults().ToList();
    }

    /// <summary>Raised after any change (on the thread that made it).</summary>
    public event Action? Changed;

    public IReadOnlyList<PinnedFolder> Items
    {
        get { lock (_gate) return _items.ToArray(); }
    }

    public bool IsPinned(string path)
    {
        lock (_gate) return IndexOf(path) >= 0;
    }

    /// <summary>Adds the folder at the end. Returns false if it was already pinned.</summary>
    public bool Pin(string path, string? name = null)
    {
        lock (_gate)
        {
            if (IndexOf(path) >= 0) return false;
            _items.Add(new PinnedFolder(string.IsNullOrWhiteSpace(name) ? DefaultName(path) : name, path));
        }
        Commit();
        return true;
    }

    public bool Unpin(string path)
    {
        lock (_gate)
        {
            var index = IndexOf(path);
            if (index < 0) return false;
            _items.RemoveAt(index);
        }
        Commit();
        return true;
    }

    /// <summary>Gives a pin another name; an empty name goes back to the folder's own name.</summary>
    public bool Rename(string path, string? name)
    {
        lock (_gate)
        {
            var index = IndexOf(path);
            if (index < 0) return false;
            var pin = _items[index];
            _items[index] = pin with { Name = string.IsNullOrWhiteSpace(name) ? DefaultName(pin.Path) : name.Trim() };
        }
        Commit();
        return true;
    }

    /// <summary>Moves a pin up (negative) or down (positive). Returns false if it can't move.</summary>
    public bool Move(string path, int delta)
    {
        lock (_gate)
        {
            var index = IndexOf(path);
            var target = index + delta;
            if (index < 0 || target < 0 || target >= _items.Count || delta == 0) return false;
            var item = _items[index];
            _items.RemoveAt(index);
            _items.Insert(target, item);
        }
        Commit();
        return true;
    }

    /// <summary>"Projects" for C:\Users\me\Projects, "D:" for a drive root.</summary>
    public static string DefaultName(string path)
    {
        var trimmed = path.TrimEnd('\\');
        var name = System.IO.Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    private int IndexOf(string path)
    {
        var key = path.TrimEnd('\\');
        return _items.FindIndex(p => string.Equals(p.Path.TrimEnd('\\'), key, StringComparison.OrdinalIgnoreCase));
    }

    private void Commit()
    {
        Save();
        Changed?.Invoke();
    }

    private void Save()
    {
        string json;
        lock (_gate) json = JsonSerializer.Serialize(new PinnedFile { Pinned = _items }, PinnedJsonContext.Default.PinnedFile);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_file)!);
            var temp = _file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Could not save pinned folders: {ex.Message}");
        }
    }

    private static List<PinnedFolder>? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var loaded = JsonSerializer.Deserialize(File.ReadAllText(file), PinnedJsonContext.Default.PinnedFile);
            return loaded?.Pinned?.Where(p => !string.IsNullOrWhiteSpace(p.Path)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn($"Ignoring unreadable pinned folders {file}: {ex.Message}");
            return null;
        }
    }
}

internal sealed class PinnedFile
{
    public List<PinnedFolder>? Pinned { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(PinnedFile))]
internal sealed partial class PinnedJsonContext : JsonSerializerContext;
