using System.IO.Enumeration;
using Tandem.Core.Files;

namespace Tandem.Shell.Files;

public sealed record ReadOptions(bool ShowHidden, bool ShowProtectedSystemFiles)
{
    public static ReadOptions FromExplorer() =>
        new(ExplorerSettings.ShowHidden, ExplorerSettings.ShowProtectedSystemFiles);
}

/// <summary>Why a folder could not be read, in terms the UI can explain.</summary>
public enum FolderError
{
    AccessDenied,
    NotFound,
    DriveNotReady,
    NotAFolder,
    Other,
}

public sealed class FolderReadException(FolderError error, string path, Exception inner)
    : IOException(inner.Message, inner)
{
    public FolderError Error { get; } = error;
    public string Path { get; } = path;
}

/// <summary>
/// Lists a folder as fast as .NET allows. FileSystemEnumerable calls NtQueryDirectoryFile with large
/// buffers (the same thing FindFirstFileEx does) and hands us each raw entry without allocating
/// FileInfo objects. Hidden and system files follow the Explorer settings.
/// </summary>
public static class DirectoryReader
{
    // Hidden and system files are filtered by ShouldInclude, so nothing is skipped by attribute here.
    private static readonly EnumerationOptions Options = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false,
        BufferSize = 64 * 1024,
    };

    /// <summary>Reads all entries. Calls <paramref name="progress"/> every 2,000 entries (on this thread).</summary>
    public static List<FileEntry> Read(string folder, ReadOptions options, CancellationToken cancel, Action<int>? progress = null)
    {
        var result = new List<FileEntry>();
        try
        {
            // In OneDrive and other synced folders, also work out each entry's sync status.
            var transform = CloudFolders.IsInSyncRoot(folder)
                ? (FileSystemEnumerable<FileEntry>.FindTransform)ToCloudEntry
                : ToEntry;
            var enumerable = new FileSystemEnumerable<FileEntry>(folder, transform, Options)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) => IsVisible(e.Attributes, options),
            };

            foreach (var entry in enumerable)
            {
                result.Add(entry);
                if ((result.Count & 1023) == 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (result.Count % 2048 == 0) progress?.Invoke(result.Count);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw Classify(ex, folder);
        }

        return result;
    }

    /// <summary>Reads a single entry (used by live updates). Returns null if it no longer exists or is filtered out.</summary>
    public static FileEntry? ReadOne(string path, ReadOptions options)
    {
        try
        {
            FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
            if (!info.Exists || !IsVisible(info.Attributes, options))
                return null;

            return new FileEntry
            {
                Name = info.Name,
                FullPath = info.FullName,
                IsDirectory = info is DirectoryInfo,
                Size = info is FileInfo f ? f.Length : 0,
                LastWriteTimeUtc = info.LastWriteTimeUtc,
                Attributes = info.Attributes,
                CloudStatus = CloudFolders.IsInSyncRoot(path)
                    ? CloudStatuses.FromAttributes(info.Attributes, info is DirectoryInfo)
                    : CloudStatus.None,
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static bool IsVisible(FileAttributes a, ReadOptions options)
    {
        if ((a & FileAttributes.Hidden) == 0) return true;
        if (!options.ShowHidden) return false;
        // Hidden + System = "protected operating system file".
        return (a & FileAttributes.System) == 0 || options.ShowProtectedSystemFiles;
    }

    private static FileEntry ToEntry(ref FileSystemEntry e) => new()
    {
        Name = e.FileName.ToString(),
        FullPath = e.ToFullPath(),
        IsDirectory = e.IsDirectory,
        Size = e.IsDirectory ? 0 : e.Length,
        LastWriteTimeUtc = e.LastWriteTimeUtc.UtcDateTime,
        Attributes = e.Attributes,
    };

    private static FileEntry ToCloudEntry(ref FileSystemEntry e) => new()
    {
        Name = e.FileName.ToString(),
        FullPath = e.ToFullPath(),
        IsDirectory = e.IsDirectory,
        Size = e.IsDirectory ? 0 : e.Length,
        LastWriteTimeUtc = e.LastWriteTimeUtc.UtcDateTime,
        Attributes = e.Attributes,
        CloudStatus = CloudStatuses.FromAttributes(e.Attributes, e.IsDirectory),
    };

    private static FolderReadException Classify(Exception ex, string path)
    {
        const int ErrorNotReady = unchecked((int)0x80070015);
        const int ErrorInvalidName = unchecked((int)0x8007007B); // "filename, directory name, or volume label syntax is incorrect"
        const int ErrorBadNetPath = unchecked((int)0x80070035);  // "network path was not found"
        var error = ex switch
        {
            UnauthorizedAccessException => FolderError.AccessDenied,
            DirectoryNotFoundException or FileNotFoundException => FolderError.NotFound,
            ArgumentException => FolderError.NotFound,
            IOException io when io.HResult is ErrorInvalidName or ErrorBadNetPath => FolderError.NotFound,
            IOException io when io.HResult == ErrorNotReady => FolderError.DriveNotReady,
            // Windows reports "parameter is incorrect" when a file is opened as a folder.
            IOException when File.Exists(path) => FolderError.NotAFolder,
            _ => FolderError.Other,
        };
        return new FolderReadException(error, path, ex);
    }
}
