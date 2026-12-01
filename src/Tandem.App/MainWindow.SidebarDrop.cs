using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Navigation;
using Tandem.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.ApplicationModel.DataTransfer.DragDrop;

namespace Tandem;

/// <summary>
/// Drag and drop onto the sidebar: folders dropped on the "Pinned" header (or empty space) are
/// pinned; files dropped on a drive or pinned folder are copied or moved into it.
/// </summary>
public sealed partial class MainWindow
{
    private DataPackageView? _sidebarDragView;
    private IReadOnlyList<string>? _sidebarDragPaths;

    private void InitializeSidebarDrop()
    {
        Sidebar.AllowDrop = true;
        Sidebar.AddHandler(UIElement.DragOverEvent, new DragEventHandler(OnSidebarDragOver), handledEventsToo: true);
        Sidebar.AddHandler(UIElement.DropEvent, new DragEventHandler(OnSidebarDrop), handledEventsToo: true);
        Sidebar.DragLeave += (_, _) => _sidebarDragView = null;
    }

    private async void OnSidebarDragOver(object sender, DragEventArgs e)
    {
        if (!IsOverSidebarPane(e)) return; // the panes handle their own drops
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            if (!ReferenceEquals(_sidebarDragView, e.DataView))
            {
                _sidebarDragView = e.DataView;
                _sidebarDragPaths = await Views.FileListView.ReadPathsAsync(e.DataView);
            }
            var (action, target, operation) = EvaluateSidebarDrop(e, _sidebarDragPaths);
            e.AcceptedOperation = operation;
            if (operation == DataPackageOperation.None) return;
            e.DragUIOverride.Caption = action == SidebarDrop.Pin
                ? "Pin to sidebar"
                : $"{(operation == DataPackageOperation.Move ? "Move" : "Copy")} to {DisplayName(target!)}";
            e.DragUIOverride.IsCaptionVisible = true;
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OnSidebarDrop(object sender, DragEventArgs e)
    {
        if (!IsOverSidebarPane(e)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            var paths = await Views.FileListView.ReadPathsAsync(e.DataView);
            var (action, target, operation) = EvaluateSidebarDrop(e, paths);
            if (operation == DataPackageOperation.None || paths is null) return;
            if (action == SidebarDrop.Pin)
            {
                foreach (var folder in paths) Pins.Store.Pin(folder);
                e.AcceptedOperation = DataPackageOperation.None; // nothing for the source to do
            }
            else
            {
                var move = operation == DataPackageOperation.Move;
                await ActiveView.TransferToAsync(paths, target!, move);
                // Like a drop in a pane: the copy engine already moved the files.
                e.AcceptedOperation = move ? DataPackageOperation.None : operation;
            }
        }
        finally
        {
            _sidebarDragView = null;
            deferral.Complete();
        }
    }

    private enum SidebarDrop
    {
        Pin,
        Transfer,
    }

    /// <summary>What a drop here would do: pin folders, or copy / move into the drive or folder under the pointer.</summary>
    private (SidebarDrop Action, string? Target, DataPackageOperation Operation) EvaluateSidebarDrop(DragEventArgs e, IReadOnlyList<string>? paths)
    {
        if (paths is not { Count: > 0 }) return (SidebarDrop.Pin, null, DataPackageOperation.None);

        var item = SidebarElementAt<NavigationViewItem>(e);
        if (item is { Tag: string location } && !Locations.IsHome(location))
        {
            // Never into one of the dragged folders, or where they already are.
            foreach (var path in paths)
            {
                var p = path.TrimEnd('\\');
                if (Locations.AreSame(p, location) || location.StartsWith(p + "\\", StringComparison.OrdinalIgnoreCase))
                    return (SidebarDrop.Transfer, null, DataPackageOperation.None);
            }
            if (paths.All(p => Locations.AreSame(Path.GetDirectoryName(p) ?? "", location)))
                return (SidebarDrop.Transfer, null, DataPackageOperation.None);

            var sameDrive = string.Equals(Path.GetPathRoot(paths[0]), Path.GetPathRoot(location), StringComparison.OrdinalIgnoreCase);
            var operation = (e.Modifiers & DragDropModifiers.Control) != 0 ? DataPackageOperation.Copy
                : (e.Modifiers & DragDropModifiers.Shift) != 0 ? DataPackageOperation.Move
                : sameDrive ? DataPackageOperation.Move : DataPackageOperation.Copy;
            if ((e.DataView.RequestedOperation & operation) == 0)
                operation = (e.DataView.RequestedOperation & DataPackageOperation.Copy) != 0 ? DataPackageOperation.Copy : DataPackageOperation.None;
            return (SidebarDrop.Transfer, location, operation);
        }

        // Anywhere else (the "Pinned" header, gaps, empty space): pin the dragged folders.
        // Pinning leaves the files alone; accept whichever operation the source offers (a drag
        // from a file list offers copy and move, not link).
        var folders = paths.All(Directory.Exists) && paths.Any(p => !Pins.Store.IsPinned(p));
        var offered = e.DataView.RequestedOperation;
        var pinOperation = (offered & DataPackageOperation.Link) != 0 ? DataPackageOperation.Link
            : (offered & DataPackageOperation.Copy) != 0 ? DataPackageOperation.Copy
            : offered & DataPackageOperation.Move;
        return (SidebarDrop.Pin, null, folders ? pinOperation : DataPackageOperation.None);
    }

    /// <summary>The sidebar's own column (not the panes, which are the NavigationView's content).</summary>
    private bool IsOverSidebarPane(DragEventArgs e) => e.GetPosition(Sidebar).X <= Sidebar.OpenPaneLength;

    private T? SidebarElementAt<T>(DragEventArgs e) where T : class
    {
        var point = e.GetPosition(null);
        foreach (var element in VisualTreeHelper.FindElementsInHostCoordinates(point, Sidebar))
        {
            if (element is NavigationViewItem nav && typeof(T) == typeof(NavigationViewItem)) return nav as T;
        }
        return null;
    }

    private string DisplayName(string location) =>
        _locationItems.FirstOrDefault(i => i.Tag is string tag && Locations.AreSame(tag, location))?.Content as string
        ?? Path.GetFileName(location.TrimEnd('\\'));
}
