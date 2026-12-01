using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core.Diagnostics;
using Tandem.Models;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;
using Windows.Storage;

namespace Tandem.Views;

/// <summary>
/// Drag and drop, in and out: between panes and tabs, and with Explorer, the desktop and other
/// apps. Files travel as standard "storage items" so every Windows app understands them; drags
/// that start in Tandem also carry the plain paths, so drops between Tandem panes are instant.
/// </summary>
public sealed partial class FileListView
{
    private const string TandemPathsFormat = "Tandem.Paths";

    private DataPackageView? _dragView;
    private IReadOnlyList<string>? _dragPaths;

    /// <summary>The folder shown (target for drops on empty space), or null on the Home page.</summary>
    public Func<string?>? CurrentFolder { get; set; }

    /// <summary>Files were dropped: copy or move them into the target folder.</summary>
    public event Action<IReadOnlyList<string>, string, bool>? FilesDropped;

    private void InitializeDragDrop()
    {
        List.CanDragItems = true;
        List.DragItemsStarting += OnDragItemsStarting;

        // The list handles drag events itself when a drag starts inside it (that's what blocked
        // dropping onto a folder in the same pane), so listen to handled events too.
        AllowDrop = true;
        List.AllowDrop = true;
        AddHandler(DragEnterEvent, new DragEventHandler(OnDragEnter), handledEventsToo: true);
        AddHandler(DragOverEvent, new DragEventHandler(OnDragOver), handledEventsToo: true);
        AddHandler(DropEvent, new DragEventHandler(OnDrop), handledEventsToo: true);
        AddHandler(DragLeaveEvent, new DragEventHandler((_, _) => HighlightDropRow(null)), handledEventsToo: true);
        // No cache clearing on DragLeave: it also fires when moving between rows. The cache is per
        // drag (keyed by its data), so a new drag always re-reads.
    }

    private Grid? _highlightedRow;

    /// <summary>Highlights the folder row a drop would go into (like Explorer), or clears it.</summary>
    private void HighlightDropRow(FileItem? folder)
    {
        var row = folder is null ? null : (List.ContainerFromItem(folder) as ContentControl)?.ContentTemplateRoot as Grid;
        if (ReferenceEquals(row, _highlightedRow)) return;
        if (_highlightedRow is not null) _highlightedRow.Background = null;
        _highlightedRow = row;
        if (row is not null) row.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
    }

    // ---------------------------------------------------------------- dragging out

    private void OnDragItemsStarting(object sender, DragItemsStartingEventArgs args)
    {
        var paths = args.Items.OfType<FileItem>().Select(i => i.FullPath).ToArray();
        Log.Debug($"Drag starting: {args.Items.Count} items, {paths.Length} paths");
        if (paths.Length == 0)
        {
            args.Cancel = true;
            return;
        }

        args.Data.RequestedOperation = DataPackageOperation.Copy | DataPackageOperation.Move;
        args.Data.SetData(TandemPathsFormat, string.Join('\n', paths));

        // Other apps get real storage items, created only if and when they ask for them.
        args.Data.SetDataProvider(StandardDataFormats.StorageItems, async request =>
        {
            var deferral = request.GetDeferral();
            try
            {
                var items = new List<IStorageItem>(paths.Length);
                foreach (var path in paths)
                {
                    items.Add(Directory.Exists(path)
                        ? await StorageFolder.GetFolderFromPathAsync(path)
                        : await StorageFile.GetFileFromPathAsync(path));
                }
                request.SetData(items);
            }
            catch (Exception ex)
            {
                Log.Warn($"Drag: couldn't provide storage items: {ex.Message}");
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    // ---------------------------------------------------------------- dropping in

    /// <summary>Reads the dragged paths once per drag (it is async, DragOver fires constantly).</summary>
    private async void OnDragEnter(object sender, DragEventArgs e)
    {
        Log.Debug($"DragEnter: same view={ReferenceEquals(_dragView, e.DataView)} formats={string.Join(",", e.DataView.AvailableFormats)}");
        if (ReferenceEquals(_dragView, e.DataView)) return;
        _dragView = e.DataView;
        _dragPaths = null;
        var deferral = e.GetDeferral();
        try
        {
            _dragPaths = await ReadPathsAsync(e.DataView);
            Log.Debug($"DragEnter: read {_dragPaths?.Count ?? 0} paths");
        }
        finally
        {
            deferral.Complete();
        }
        UpdateDropFeedback(e);
    }

    private void OnDragOver(object sender, DragEventArgs e) => UpdateDropFeedback(e);

    private async void OnDrop(object sender, DragEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            var paths = _dragPaths ?? await ReadPathsAsync(e.DataView);
            var (target, operation) = Evaluate(e, paths);
            Log.Debug($"Drop: {paths?.Count ?? 0} paths -> {target} ({operation})");
            if (target is null || paths is null || operation == DataPackageOperation.None)
            {
                e.AcceptedOperation = DataPackageOperation.None;
                return;
            }

            FilesDropped?.Invoke(paths, target, operation == DataPackageOperation.Move);

            // We perform moves ourselves. Reporting "move" back to the source app could make it
            // delete the originals too, so report a move as "nothing for you to do".
            e.AcceptedOperation = operation == DataPackageOperation.Move ? DataPackageOperation.None : operation;
        }
        finally
        {
            e.Handled = true;
            HighlightDropRow(null);
            ClearDrag();
            deferral.Complete();
        }
    }

    private void UpdateDropFeedback(DragEventArgs e)
    {
        var (target, operation) = Evaluate(e, _dragPaths);
        e.AcceptedOperation = operation;
        e.Handled = true;
        HighlightDropRow(operation != DataPackageOperation.None ? FolderUnderPointer(e) : null);
        if (target is null || operation == DataPackageOperation.None) return;

        var folderName = Path.GetFileName(target.TrimEnd('\\'));
        if (folderName.Length == 0) folderName = target; // drive root
        e.DragUIOverride.Caption = $"{(operation == DataPackageOperation.Move ? "Move" : "Copy")} to {folderName}";
        e.DragUIOverride.IsCaptionVisible = true;
        e.DragUIOverride.IsGlyphVisible = true;
    }

    /// <summary>
    /// Where the drop goes and what it does. A folder row under the pointer is the target,
    /// otherwise the current folder. Same drive moves, other drive copies; Ctrl forces copy,
    /// Shift forces move (as in Explorer). Never into one of the dragged folders itself.
    /// </summary>
    private (string? Target, DataPackageOperation Operation) Evaluate(DragEventArgs e, IReadOnlyList<string>? paths)
    {
        var target = FolderUnderPointer(e) is { } row ? row.FullPath : CurrentFolder?.Invoke();
        if (target is null || paths is not { Count: > 0 }) return (null, DataPackageOperation.None);

        foreach (var path in paths)
        {
            var p = path.TrimEnd('\\');
            if (string.Equals(p, target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                || target.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
                return (null, DataPackageOperation.None);
        }

        var allowed = e.DataView.RequestedOperation;
        var sameDrive = string.Equals(Path.GetPathRoot(paths[0]), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase);
        var wanted = (e.Modifiers & DragDropModifiers.Control) != 0 ? DataPackageOperation.Copy
            : (e.Modifiers & DragDropModifiers.Shift) != 0 ? DataPackageOperation.Move
            : sameDrive ? DataPackageOperation.Move : DataPackageOperation.Copy;

        if ((allowed & wanted) == 0)
            wanted = (allowed & DataPackageOperation.Copy) != 0 ? DataPackageOperation.Copy : DataPackageOperation.None;

        // Moving within the same folder does nothing.
        if (wanted == DataPackageOperation.Move && paths.All(p => string.Equals(Path.GetDirectoryName(p), target.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            return (target, DataPackageOperation.None);

        return (target, wanted);
    }

    /// <summary>
    /// The folder row under the pointer, found from its position. (During a drag that started in
    /// this list, the reported source element is the list itself, not the row under the pointer.)
    /// </summary>
    private FileItem? FolderUnderPointer(DragEventArgs e)
    {
        var position = e.GetPosition(List);
        if (position.X < 0 || position.Y < 0 || position.X > List.ActualWidth || position.Y > List.ActualHeight) return null;
        return ItemAt(position) is { IsDirectory: true } folder ? folder : null;
    }

    /// <summary>The paths in a drag from Tandem, Explorer or any app (null if none).</summary>
    internal static async Task<IReadOnlyList<string>?> ReadPathsAsync(DataPackageView view)
    {
        try
        {
            if (view.Contains(TandemPathsFormat) && await view.GetDataAsync(TandemPathsFormat) is string text)
                return text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            if (view.Contains(StandardDataFormats.StorageItems))
            {
                var items = await view.GetStorageItemsAsync();
                var paths = items.Select(i => i.Path).Where(p => !string.IsNullOrEmpty(p)).ToArray();
                return paths.Length > 0 ? paths : null;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Drop: couldn't read the dragged items: {ex.Message}");
        }
        return null;
    }

    private void ClearDrag()
    {
        _dragView = null;
        _dragPaths = null;
    }
}
