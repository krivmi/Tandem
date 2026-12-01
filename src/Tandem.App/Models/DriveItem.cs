using Tandem.Core.Formatting;
using Tandem.Shell.Drives;

namespace Tandem.Models;

/// <summary>A drive shown in the sidebar and on the Home page. Details fill in asynchronously.</summary>
public sealed partial class DriveItem : ObservableObject
{
    private DriveDetails? _details;

    public DriveItem(DriveEntry entry) => Entry = entry;

    public DriveEntry Entry { get; }

    public string Root => Entry.Root;

    public string Name => DriveList.DisplayName(Entry, _details);

    public string Glyph => Entry.Kind switch
    {
        DriveKind.Removable => "", // USB
        DriveKind.Network => "",   // MapDrive
        DriveKind.Optical => "",   // Disc
        _ => "",                   // HardDrive
    };

    public bool IsReady => _details?.IsReady == true;

    /// <summary>"112 GB free of 476 GB".</summary>
    public string SpaceText => _details switch
    {
        null => "",
        { IsReady: false } => "Not available",
        var d => $"{SizeFormatter.Format(d.FreeBytes)} free of {SizeFormatter.Format(d.TotalBytes)}",
    };

    public double UsedPercent => (_details?.UsedFraction ?? 0) * 100;

    /// <summary>Over 90% full: the usage bar turns red, like in Explorer.</summary>
    public bool IsAlmostFull => _details is { IsReady: true, UsedFraction: > 0.9 };

    public long FreeBytes => _details?.FreeBytes ?? 0;

    public async Task LoadDetailsAsync()
    {
        _details = await DriveList.GetDetailsAsync(Entry);
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(SpaceText));
        OnPropertyChanged(nameof(UsedPercent));
        OnPropertyChanged(nameof(IsAlmostFull));
        OnPropertyChanged(nameof(FreeBytes));
    }
}
