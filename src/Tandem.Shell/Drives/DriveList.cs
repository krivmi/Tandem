using Tandem.Core.Diagnostics;
using Windows.Win32;

namespace Tandem.Shell.Drives;

public enum DriveKind
{
    Unknown,
    Fixed,
    Removable,
    Network,
    Optical,
    RamDisk,
}

public readonly record struct DriveEntry(string Root, DriveKind Kind)
{
    public string Letter => Root[..2];
}

/// <summary>Volume label and space. <see cref="IsReady"/> is false for empty card readers, disconnected shares, etc.</summary>
public sealed record DriveDetails(string Label, long TotalBytes, long FreeBytes, bool IsReady)
{
    public static DriveDetails NotReady { get; } = new("", 0, 0, false);

    public double UsedFraction => TotalBytes > 0 ? 1.0 - (double)FreeBytes / TotalBytes : 0;
}

/// <summary>
/// Lists drive letters without touching the drives themselves. GetLogicalDrives and GetDriveType
/// never spin up a disk or wait on a network share, so they are safe on the UI thread.
/// Labels and free space can block, so they are loaded with <see cref="GetDetailsAsync"/>.
/// </summary>
public static class DriveList
{
    private static readonly TimeSpan DetailsTimeout = TimeSpan.FromSeconds(3);

    public static IReadOnlyList<DriveEntry> GetDrives()
    {
        var mask = PInvoke.GetLogicalDrives();
        var drives = new List<DriveEntry>(capacity: 8);

        for (var i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) == 0)
                continue;

            var root = $"{(char)('A' + i)}:\\";
            drives.Add(new DriveEntry(root, ToKind(PInvoke.GetDriveType(root))));
        }

        return drives;
    }

    /// <summary>Loads label and space in the background. A dead network drive times out instead of hanging.</summary>
    public static async Task<DriveDetails> GetDetailsAsync(DriveEntry drive)
    {
        var work = Task.Run(() =>
        {
            try
            {
                var info = new DriveInfo(drive.Root);
                if (!info.IsReady) return DriveDetails.NotReady;
                return new DriveDetails(info.VolumeLabel, info.TotalSize, info.AvailableFreeSpace, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return DriveDetails.NotReady;
            }
        });

        var finished = await Task.WhenAny(work, Task.Delay(DetailsTimeout)).ConfigureAwait(false);
        if (finished == work)
            return await work.ConfigureAwait(false);

        Log.Warn($"Drive {drive.Root} did not answer within {DetailsTimeout.TotalSeconds:0} s");
        return DriveDetails.NotReady;
    }

    /// <summary>Explorer-style name: "Data (D:)", "Local Disk (C:)", "USB Drive (E:)".</summary>
    public static string DisplayName(DriveEntry drive, DriveDetails? details)
    {
        var label = details?.Label;
        if (string.IsNullOrWhiteSpace(label))
        {
            label = drive.Kind switch
            {
                DriveKind.Removable => "USB Drive",
                DriveKind.Network => "Network Drive",
                DriveKind.Optical => "DVD Drive",
                DriveKind.RamDisk => "RAM Disk",
                _ => "Local Disk",
            };
        }
        return $"{label} ({drive.Letter})";
    }

    private static DriveKind ToKind(uint type) => type switch
    {
        PInvoke.DRIVE_FIXED => DriveKind.Fixed,
        PInvoke.DRIVE_REMOVABLE => DriveKind.Removable,
        PInvoke.DRIVE_REMOTE => DriveKind.Network,
        PInvoke.DRIVE_CDROM => DriveKind.Optical,
        PInvoke.DRIVE_RAMDISK => DriveKind.RamDisk,
        _ => DriveKind.Unknown,
    };
}
