using System.Runtime.InteropServices;

namespace Tandem.Shell.Drives;

/// <summary>Windows' own "Map network drive" and "Disconnect network drive" dialogs.</summary>
public static partial class NetworkDrives
{
    private const uint RESOURCETYPE_DISK = 1;

    /// <summary>Shows "Map network drive". Returns true if a drive was connected.</summary>
    public static bool ShowConnectDialog(nint owner) => WNetConnectionDialog(owner, RESOURCETYPE_DISK) == 0;

    /// <summary>Shows "Disconnect network drives". Returns true if something was disconnected.</summary>
    public static bool ShowDisconnectDialog(nint owner) => WNetDisconnectDialog(owner, RESOURCETYPE_DISK) == 0;

    [LibraryImport("mpr.dll")]
    private static partial uint WNetConnectionDialog(nint hwnd, uint dwType);

    [LibraryImport("mpr.dll")]
    private static partial uint WNetDisconnectDialog(nint hwnd, uint dwType);
}
