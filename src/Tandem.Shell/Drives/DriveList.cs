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

/// <summary>
/// Lists drive letters without touching the drives themselves. GetLogicalDrives and GetDriveType
/// never spin up a disk or wait on a network share, so this is safe on the UI thread.
/// Volume labels and free space (which can block) are loaded separately in M1.
/// </summary>
public static class DriveList
{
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
