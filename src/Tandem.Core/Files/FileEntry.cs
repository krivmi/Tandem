namespace Tandem.Core.Files;

/// <summary>One file or folder as read from disk. Kept small: 100,000 of these must be cheap.</summary>
public sealed class FileEntry
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public bool IsDirectory { get; init; }
    public long Size { get; init; }
    public DateTime LastWriteTimeUtc { get; init; }
    public FileAttributes Attributes { get; init; }

    /// <summary>Sync state in a OneDrive (or other cloud) folder; <see cref="CloudStatus.None"/> elsewhere.</summary>
    public CloudStatus CloudStatus { get; init; }

    /// <summary>Friendly type, e.g. "Text Document". Filled in by the shell layer.</summary>
    public string TypeName { get; set; } = "";

    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;

    /// <summary>Cached culture sort key of <see cref="Name"/>, created on first sort.</summary>
    internal byte[]? NameSortKey { get; set; }

    /// <summary>Lower-case extension with the dot (".txt"), or "" for folders and files without one.</summary>
    public string Extension => IsDirectory ? "" : Path.GetExtension(Name).ToLowerInvariant();
}
