namespace Tandem.Core.Files;

/// <summary>
/// Where a file in a cloud-synced folder (OneDrive, Synology Drive, ...) lives, as Explorer's
/// "Status" column shows it. The order is the sort order.
/// </summary>
public enum CloudStatus : byte
{
    /// <summary>Not in a synced folder, or nothing to show (folders, excluded system files).</summary>
    None,

    /// <summary>"Always keep on this device" (pinned).</summary>
    AlwaysAvailable,

    /// <summary>Downloaded; may be freed up again.</summary>
    Available,

    /// <summary>Not uploaded yet (a plain file in the synced folder), or a transfer in progress.</summary>
    SyncPending,

    /// <summary>The provider reports a sync error or warning.</summary>
    Problem,

    /// <summary>Only a placeholder: opening it downloads it.</summary>
    OnlineOnly,
}

/// <summary>
/// A first guess at the status from the attributes the directory listing already returns, so the
/// column fills in instantly. The provider's own answer (see Tandem.Shell.Files.CloudState)
/// replaces it for visible rows: Windows disguises cloud placeholders as plain files for most
/// apps, so attributes can't tell a synced file from one that is still waiting to upload.
/// </summary>
public static class CloudStatuses
{
    private const FileAttributes Pinned = (FileAttributes)0x80000;          // FILE_ATTRIBUTE_PINNED
    private const FileAttributes Unpinned = (FileAttributes)0x100000;       // FILE_ATTRIBUTE_UNPINNED
    private const FileAttributes RecallOnOpen = (FileAttributes)0x40000;    // FILE_ATTRIBUTE_RECALL_ON_OPEN
    private const FileAttributes RecallOnData = (FileAttributes)0x400000;   // FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS
    private const FileAttributes ProtectedSystem = FileAttributes.Hidden | FileAttributes.System;

    /// <summary>The likely status of an entry that is inside a synced folder.</summary>
    public static CloudStatus FromAttributes(FileAttributes a, bool isDirectory)
    {
        if ((a & ProtectedSystem) == ProtectedSystem) return CloudStatus.None; // desktop.ini & co. aren't synced
        if ((a & Pinned) != 0 && (a & Unpinned) == 0) return CloudStatus.AlwaysAvailable;
        if ((a & (RecallOnData | RecallOnOpen | FileAttributes.Offline)) != 0) return CloudStatus.OnlineOnly;
        // A folder's own attributes say nothing about its contents (Explorer adds them up).
        return isDirectory ? CloudStatus.None : CloudStatus.Available;
    }

    public static string? Describe(CloudStatus status) => status switch
    {
        CloudStatus.AlwaysAvailable => "Always available on this device",
        CloudStatus.Available => "Available on this device",
        CloudStatus.SyncPending => "Sync pending",
        CloudStatus.Problem => "Sync problem",
        CloudStatus.OnlineOnly => "Available when online",
        _ => null,
    };
}
