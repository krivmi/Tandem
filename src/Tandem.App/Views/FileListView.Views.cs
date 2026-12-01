using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core.Session;
using Tandem.Models;
using Tandem.Services;
using VirtualKey = Windows.System.VirtualKey;
using WinRT;

namespace Tandem.Views;

/// <summary>Details, Medium icons and Large icons views (thumbnails in the icon views).</summary>
public sealed partial class FileListView
{
    private const double TileMargin = 2; // TileItemStyle's Margin

    private ViewMode _viewMode = ViewMode.Details;

    /// <summary>Ctrl+Shift+6 / 3 / 2 (Explorer's shortcuts): the pane switches and remembers the view.</summary>
    public event Action<ViewMode>? ViewModeRequested;

    public ViewMode ViewMode => _viewMode;

    /// <summary>Tile slot sizes; must match ItemWidth/ItemHeight of the panels in FileListView.xaml.</summary>
    private static (double W, double H) TileSize(ViewMode mode) => mode == ViewMode.MediumIcons ? (100, 108) : (140, 164);

    /// <summary>Thumbnail size in pixels for the current view and display scale.</summary>
    private int ThumbnailPixels()
    {
        var logical = _viewMode == ViewMode.MediumIcons ? 48 : 96;
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        return (int)Math.Ceiling(logical * scale);
    }

    public void SetViewMode(ViewMode mode)
    {
        if (mode == _viewMode) return;
        _viewMode = mode;

        var selected = SelectedItems;
        var (template, panel, style) = mode switch
        {
            ViewMode.MediumIcons => ("MediumTileTemplate", "MediumPanel", "TileItemStyle"),
            ViewMode.LargeIcons => ("LargeTileTemplate", "LargePanel", "TileItemStyle"),
            _ => ("DetailsTemplate", "DetailsPanel", "FileRowStyle"),
        };

        // NativeAOT note: resources may arrive typed as a base class; convert via As<T>().
        List.ItemContainerStyle = Resource(style).As<Style>();
        List.ItemTemplate = Resource(template).As<DataTemplate>();
        List.ItemsPanel = Resource(panel).As<ItemsPanelTemplate>();

        // Column headers only make sense in Details; the icon views sort through the View menu.
        Header.Visibility = mode == ViewMode.Details ? Visibility.Visible : Visibility.Collapsed;
        _scroller = null;

        foreach (var item in selected) List.SelectedItems.Add(item);
        if (selected.Count > 0) List.ScrollIntoView(selected[0]);
    }

    private object Resource(string key) =>
        Resources.TryGetValue(key, out var value) ? value : Application.Current.Resources[key];

    private ViewMode? ViewForKey(VirtualKey key) => key switch
    {
        VirtualKey.Number6 => ViewMode.Details,
        VirtualKey.Number3 => ViewMode.MediumIcons,
        VirtualKey.Number2 => ViewMode.LargeIcons,
        _ => null,
    };

    /// <summary>Called for each row/tile as it is shown: icons always, thumbnails in the icon views.</summary>
    private void PrepareContainer(ContainerContentChangingEventArgs args)
    {
        if (args.Item is not FileItem item) return;
        IconCache.Instance.Request(item);
        if (_viewMode != ViewMode.Details) ThumbnailCache.Instance.Request(item, ThumbnailPixels());
        else if (_statusShown && !item.ProviderStatusRequested) item.RequestProviderStatus();
    }
}
