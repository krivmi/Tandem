using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Files;
using Tandem.Core.Formatting;
using Tandem.Shell.Files;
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
        _isCut = Tandem.Services.CutFiles.Contains(entry.FullPath);
    }

    private bool _isCut;

    /// <summary>On the clipboard as "cut": the icon is drawn faded, like in Explorer, until it's pasted.</summary>
    public bool IsCut
    {
        get => _isCut;
        set
        {
            if (Set(ref _isCut, value)) OnPropertyChanged(nameof(IconOpacity));
        }
    }

    public double IconOpacity => _isCut ? 0.4 : 1.0;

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

    /// <summary>Status column glyph (Segoe Fluent Icons), like Explorer's OneDrive icons.</summary>
    private CloudStatus? _providerStatus;

    /// <summary>The sync state the cloud provider reports, asked once the row is shown (see FileListView).</summary>
    public CloudStatus? ProviderStatus
    {
        get => _providerStatus;
        set
        {
            if (_providerStatus == value) return;
            _providerStatus = value;
            OnPropertyChanged(nameof(StatusGlyph));
            OnPropertyChanged(nameof(StatusText));
            OnPropertyChanged(nameof(StatusBrush));
        }
    }

    /// <summary>Whether <see cref="ProviderStatus"/> has been asked for.</summary>
    public bool ProviderStatusRequested { get; private set; }

    /// <summary>
    /// Asks the cloud provider for this item's state in the background. Only it knows a folder's
    /// state (it sums up the contents) or whether a file still has to upload.
    /// </summary>
    public async void RequestProviderStatus()
    {
        ProviderStatusRequested = true;
        var version = Entry;
        try
        {
            var status = await ThumbnailWorkers.RunAsync(() => CloudState.Query(version.FullPath));
            if (ReferenceEquals(Entry, version)) ProviderStatus = status; // not replaced by a newer change meanwhile
        }
        catch (Exception ex)
        {
            Tandem.Core.Diagnostics.Log.Debug($"Sync state of {version.FullPath}: {ex.Message}");
        }
    }

    /// <summary>What the Status column shows: the provider's answer, or the guess from attributes until then.</summary>
    public CloudStatus Status => _providerStatus ?? Entry.CloudStatus;

    public string StatusGlyph => Status switch
    {
        CloudStatus.OnlineOnly => "\uE753",      // cloud
        CloudStatus.Available => "\uE930",       // check in a circle
        CloudStatus.AlwaysAvailable => "\uEC61", // check in a filled circle
        CloudStatus.SyncPending => "\uE895",     // sync arrows
        CloudStatus.Problem => "\uE7BA",         // warning
        _ => "",
    };

    /// <summary>Status column tooltip and screen-reader text (null: no tooltip).</summary>
    public string? StatusText => CloudStatuses.Describe(Status);

    public Brush StatusBrush => (Brush)Application.Current.Resources[
        Status switch
        {
            CloudStatus.Available or CloudStatus.AlwaysAvailable => "SystemFillColorSuccessBrush",
            CloudStatus.Problem => "SystemFillColorCautionBrush",
            _ => "AccentTextFillColorPrimaryBrush",
        }];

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
        OnPropertyChanged(nameof(StatusGlyph));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(StatusBrush));
        // Attributes change when a file is downloaded, freed up or pinned: ask again if the row was shown.
        if (ProviderStatusRequested) RequestProviderStatus();
    }

    /// <summary>What screen readers announce for the row (ListView uses the item's ToString()).</summary>
    public override string ToString() => DisplayName;

    // The shell names unregistered extensions "XYZ File"; those keep their extension visible.
    private bool IsKnownType =>
        Entry.Extension.Length > 1 &&
        !string.Equals(Entry.TypeName, Entry.Extension[1..].ToUpperInvariant() + " File", StringComparison.Ordinal);
}
