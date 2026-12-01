using System.Collections.ObjectModel;
using Tandem.Core.Files;

namespace Tandem.Models;

/// <summary>A live update for one name: the new entry, or null if it was deleted.</summary>
public readonly record struct EntryUpdate(string Name, FileEntry? Entry);

/// <summary>
/// The sorted items of one open folder. Can be built on a background thread; after it is shown,
/// only touch it on the UI thread.
/// </summary>
public sealed class FolderContents
{
    private readonly Dictionary<string, FileItem> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly bool _hideKnownExtensions;
    private IComparer<FileItem> _comparer;

    /// <param name="sortedEntries">Entries already sorted with <paramref name="sort"/>.</param>
    public FolderContents(string path, IReadOnlyList<FileEntry> sortedEntries, SortOrder sort, bool hideKnownExtensions)
    {
        Path = path;
        Sort = sort;
        _hideKnownExtensions = hideKnownExtensions;
        _comparer = ItemComparer(sort);

        var items = new List<FileItem>(sortedEntries.Count);
        foreach (var e in sortedEntries)
        {
            var item = new FileItem(e, hideKnownExtensions);
            items.Add(item);
            _byName[e.Name] = item;
        }
        Items = new ObservableCollection<FileItem>(items);
    }

    public string Path { get; }

    public SortOrder Sort { get; private set; }

    /// <summary>Replaced (not modified) when re-sorting, so the list resets once instead of 100,000 moves.</summary>
    public ObservableCollection<FileItem> Items { get; private set; }

    public int Count => Items.Count;

    public FileItem? Find(string name) => _byName.GetValueOrDefault(name);

    public void Resort(SortOrder sort)
    {
        Sort = sort;
        _comparer = ItemComparer(sort);
        var list = Items.ToList();
        list.Sort(_comparer);
        Items = new ObservableCollection<FileItem>(list);
    }

    /// <summary>Applies live changes in place, keeping the order. Returns false if a full reload is cheaper.</summary>
    public bool Apply(IReadOnlyList<EntryUpdate> updates)
    {
        if (updates.Count > 500)
            return false;

        foreach (var (name, entry) in updates)
        {
            var existing = _byName.GetValueOrDefault(name);

            if (entry is null)
            {
                if (existing is not null)
                {
                    Items.Remove(existing);
                    _byName.Remove(name);
                }
                continue;
            }

            if (existing is null)
            {
                var item = new FileItem(entry, _hideKnownExtensions);
                _byName[name] = item;
                Items.Insert(InsertIndex(item), item);
            }
            else if (existing.IsDirectory != entry.IsDirectory || !SamePosition(existing.Entry, entry))
            {
                // The sort key changed: move the row to its new place.
                Items.Remove(existing);
                existing.Update(entry);
                Items.Insert(InsertIndex(existing), existing);
            }
            else
            {
                existing.Update(entry);
            }
        }

        return true;
    }

    private bool SamePosition(FileEntry a, FileEntry b) => Sort.Column switch
    {
        SortColumn.Size => a.Size == b.Size,
        SortColumn.DateModified => a.LastWriteTimeUtc == b.LastWriteTimeUtc,
        SortColumn.Status => a.CloudStatus == b.CloudStatus,
        _ => true, // name and type don't change without a rename (which arrives as delete + create)
    };

    private int InsertIndex(FileItem item)
    {
        int lo = 0, hi = Items.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (_comparer.Compare(Items[mid], item) <= 0) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static IComparer<FileItem> ItemComparer(SortOrder sort)
    {
        var inner = new FileEntryComparer(sort);
        return Comparer<FileItem>.Create((a, b) => inner.Compare(a.Entry, b.Entry));
    }
}
