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
        set => Set(ref _icon, value);
    }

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
