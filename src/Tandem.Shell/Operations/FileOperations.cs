using System.Runtime.InteropServices;
using Tandem.Core.Diagnostics;
using Tandem.Shell.Interop;

namespace Tandem.Shell.Operations;

/// <summary>Outcome of one file operation. <see cref="Cancelled"/> covers the user pressing Cancel or Skip.</summary>
public sealed record FileOperationResult(bool Succeeded, bool Cancelled, string? Error)
{
    public static FileOperationResult Ok { get; } = new(true, false, null);
}

/// <summary>
/// Copy, move, delete and rename through Windows' own copy engine (IFileOperation): the same
/// progress window, conflict dialogs, Recycle Bin handling and administrator prompts as File
/// Explorer. Each operation runs on its own background thread, so Tandem stays responsive and
/// several operations can run at once.
/// </summary>
public static class FileOperations
{
    // FOF_* / FOFX_* flags from ShObjIdl_core.h / shellapi.h
    private const uint FOF_SILENT = 0x0004;
    private const uint FOF_RENAMEONCOLLISION = 0x0008;
    private const uint FOF_NOCONFIRMATION = 0x0010;
    private const uint FOF_ALLOWUNDO = 0x0040;
    private const uint FOF_NOCONFIRMMKDIR = 0x0200;
    private const uint FOF_NOERRORUI = 0x0400;
    private const uint FOF_WANTNUKEWARNING = 0x4000;
    private const uint FOFX_SHOWELEVATIONPROMPT = 0x00040000;
    private const uint FOFX_RECYCLEONDELETE = 0x00080000;

    private const uint BaseFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMMKDIR | FOFX_SHOWELEVATIONPROMPT;

    /// <summary>Flags that suppress every dialog. Used by tests; never answers a real conflict for the user.</summary>
    private const uint SilentFlags = FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI;

    private static int _running;

    /// <summary>Number of operations in progress (for the status bar).</summary>
    public static int Running => Volatile.Read(ref _running);

    /// <summary>Raised (on a background thread) when <see cref="Running"/> changes.</summary>
    public static event Action? RunningChanged;

    /// <summary>
    /// Raised (on a background thread) after any operation finishes, successful or not, so open
    /// views can check that the folders they show still exist.
    /// </summary>
    public static event Action? Completed;

    /// <summary>
    /// Copies into a folder. Copying into the folder the items are already in makes "name - Copy"
    /// duplicates, like Ctrl+C/Ctrl+V in Explorer.
    /// </summary>
    public static Task<FileOperationResult> CopyAsync(IReadOnlyList<string> sources, string destinationFolder, nint owner, bool silent = false)
    {
        var flags = BaseFlags;
        if (sources.Any(s => SameFolder(Path.GetDirectoryName(s), destinationFolder))) flags |= FOF_RENAMEONCOLLISION;
        return RunAsync("Copy", owner, flags, silent, op =>
        {
            var destination = ShellCom.CreateItem(destinationFolder);
            foreach (var source in sources) op.CopyItem(ShellCom.CreateItem(source), destination, null, 0);
        });
    }

    /// <summary>Moves into a folder. Items already in that folder are skipped (nothing to do).</summary>
    public static Task<FileOperationResult> MoveAsync(IReadOnlyList<string> sources, string destinationFolder, nint owner, bool silent = false)
    {
        var toMove = sources.Where(s => !SameFolder(Path.GetDirectoryName(s), destinationFolder)).ToList();
        if (toMove.Count == 0) return Task.FromResult(FileOperationResult.Ok);
        return RunAsync("Move", owner, BaseFlags, silent, op =>
        {
            var destination = ShellCom.CreateItem(destinationFolder);
            foreach (var source in toMove) op.MoveItem(ShellCom.CreateItem(source), destination, null, 0);
        });
    }

    /// <summary>
    /// Deletes to the Recycle Bin without asking (like Explorer), or permanently after Windows'
    /// own confirmation. Where there is no Recycle Bin (some USB and network drives), Windows
    /// warns before deleting permanently instead of doing it silently.
    /// </summary>
    public static Task<FileOperationResult> DeleteAsync(IReadOnlyList<string> paths, bool permanently, nint owner, bool silent = false, bool confirmRecycle = false)
    {
        // confirmRecycle: Windows asks "Are you sure you want to move this to the Recycle Bin?".
        var flags = permanently
            ? FOF_NOCONFIRMMKDIR | FOFX_SHOWELEVATIONPROMPT
            : BaseFlags | FOFX_RECYCLEONDELETE | FOF_WANTNUKEWARNING | (confirmRecycle ? 0 : FOF_NOCONFIRMATION);
        return RunAsync(permanently ? "Delete permanently" : "Delete", owner, flags, silent, op =>
        {
            foreach (var path in paths) op.DeleteItem(ShellCom.CreateItem(path), 0);
        });
    }

    public static Task<FileOperationResult> RenameAsync(string path, string newName, nint owner, bool silent = false) =>
        RunAsync("Rename", owner, BaseFlags, silent, op => op.RenameItem(ShellCom.CreateItem(path), newName, 0));

    /// <summary>Creates a folder (asking for administrator rights where needed, like Explorer).</summary>
    public static Task<FileOperationResult> NewFolderAsync(string parentFolder, string name, nint owner, bool silent = false)
    {
        const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;
        return RunAsync("New folder", owner, BaseFlags, silent, op =>
            op.NewItem(ShellCom.CreateItem(parentFolder), FILE_ATTRIBUTE_DIRECTORY, name, null, 0));
    }

    private static bool SameFolder(string? a, string b) =>
        a is not null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static Task<FileOperationResult> RunAsync(string name, nint owner, uint flags, bool silent, Action<IFileOperation> queue)
    {
        var tcs = new TaskCompletionSource<FileOperationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            Interlocked.Increment(ref _running);
            RunningChanged?.Invoke();
            try
            {
                tcs.SetResult(Run(name, owner, silent ? flags | SilentFlags : flags, queue));
            }
            catch (Exception ex)
            {
                Log.Error($"{name} failed", ex);
                tcs.SetResult(new FileOperationResult(false, false, ex.Message));
            }
            finally
            {
                Interlocked.Decrement(ref _running);
                RunningChanged?.Invoke();
                Completed?.Invoke();
            }
        })
        {
            IsBackground = true,
            Name = $"Tandem {name}",
        };
        thread.SetApartmentState(ApartmentState.STA); // the copy engine and its dialogs expect STA
        thread.Start();
        return tcs.Task;
    }

    private static FileOperationResult Run(string name, nint owner, uint flags, Action<IFileOperation> queue)
    {
        const int ErrorCancelled = unchecked((int)0x800704C7);   // HRESULT_FROM_WIN32(ERROR_CANCELLED)
        const int CopyEngineCancelled = unchecked((int)0x80270000);

        var op = ShellCom.CreateFileOperation();
        op.SetOperationFlags(flags);
        if (owner != 0) op.SetOwnerWindow(owner);
        queue(op);

        var hr = op.PerformOperations();
        var aborted = op.GetAnyOperationsAborted();
        if (hr is ErrorCancelled or CopyEngineCancelled || aborted)
            return new FileOperationResult(false, true, null);
        if (hr < 0)
        {
            var message = Marshal.GetExceptionForHR(hr)?.Message ?? $"0x{hr:X8}";
            Log.Warn($"{name} failed: {message}");
            return new FileOperationResult(false, false, message);
        }
        return FileOperationResult.Ok;
    }
}
