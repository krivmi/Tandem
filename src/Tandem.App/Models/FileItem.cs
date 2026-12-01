using Microsoft.UI.Xaml.Media;
using Tandem.Core.Files;
using Tandem.Core.Formatting;
using Tandem.Shell.Icons;

namespace Tandem.Models;

/// <summary>
/// One row in the file list. Display strings are computed on demand, so creating 100,000 of
/// these is cheap: only the ~40 visible rows ever format a date or size.
/// </summary>
public sealed partial class FileItem : ObservableObject
{
    private readonly bool _hideKnownExtension;
    private ImageSource? _icon;

    public FileItem(FileEntry entry, bool hideKnownExtension)
    {
        Entry = entry;
        _hideKnownExtension = hideKnownExtension;
        IconKey = IconExtractor.GetCacheKey(entry.FullPath, entry.Extension, entry.IsDirectory, entry.Attributes);
    }

    public FileEntry Entry { get; private set; }

    public string IconKey { get; private set; }

    public string Name => Entry.Name;
    public string FullPath => Entry.FullPath;
    public bool IsDirectory => Entry.IsDirectory;

    /// <summary>Name as Explorer shows it: without the extension for known types when that setting is on.</summary>
    public string DisplayName =>
        _hideKnownExtension && !Entry.IsDirectory && IsKnownType ? Path.GetFileNameWithoutExtension(Entry.Name) : Entry.Name;

    public string DateText => Entry.LastWriteTimeUtc.ToLocalTime().ToString("g");

    public string TypeText => Entry.TypeName;

    public string SizeText => Entry.IsDirectory ? "" : SizeFormatter.Format(Entry.Size);

    /// <summary>Hidden files are drawn faded, like in Explorer.</summary>
    public double Opacity => Entry.IsHidden ? 0.55 : 1.0;

    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            if (Set(ref _icon, value)) OnPropertyChanged(nameof(LargeImage));
        }
    }

    private ImageSource? _thumbnail;

    /// <summary>Thumbnail for the icon views (set by ThumbnailCache).</summary>
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            if (Set(ref _thumbnail, value)) OnPropertyChanged(nameof(LargeImage));
        }
    }

    /// <summary>Which thumbnail (path, size, date) <see cref="Thumbnail"/> is or will be.</summary>
    public string? ThumbnailKey { get; set; }

    /// <summary>What the icon views draw: the thumbnail, or the small icon until it arrives.</summary>
    public ImageSource? LargeImage => _thumbnail ?? _icon;

    /// <summary>Replaces the data after a live change (size, date, attributes) and refreshes the row.</summary>
    public void Update(FileEntry entry)
    {
        Entry = entry;
        var key = IconExtractor.GetCacheKey(entry.FullPath, entry.Extension, entry.IsDirectory, entry.Attributes);
        if (key != IconKey)
        {
            IconKey = key;
            Icon = null;
        }
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(DateText));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(Opacity));
    }

    /// <summary>What screen readers announce for the row (ListView uses the item's ToString()).</summary>
    public override string ToString() => DisplayName;

    // The shell names unregistered extensions "XYZ File"; those keep their extension visible.
    private bool IsKnownType =>
        Entry.Extension.Length > 1 &&
        !string.Equals(Entry.TypeName, Entry.Extension[1..].ToUpperInvariant() + " File", StringComparison.Ordinal);
}
