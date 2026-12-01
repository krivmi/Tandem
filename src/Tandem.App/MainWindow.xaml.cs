using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Diagnostics;
using Tandem.Core.Formatting;
using Tandem.Core.Navigation;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell;
using Windows.Graphics;

namespace Tandem;

public sealed partial class MainWindow : Window
{
    private readonly List<NavigationViewItem> _locationItems = [];
    private readonly List<NavigationViewItem> _driveItems = [];
    private NavigationViewItemHeader? _drivesHeader;
    private bool _syncingSidebar;

    public MainWindow()
    {
        InitializeComponent();
        IconCache.Initialize(DispatcherQueue);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets\\Tandem.ico");
        SizeAndCenter();

        BuildSidebar();
        DriveService.Instance.DrivesChanged += RebuildDriveItems;

        Pane.LocationChanged += () => { SyncSidebarSelection(); UpdateStatus(); };
        Pane.StatusChanged += UpdateStatus;
        SyncSidebarSelection();
        UpdateStatus();

        Root.Loaded += (_, _) => CompositionTarget.Rendering += OnFirstFrame;
    }

    /// <summary>Opens a folder given on the command line. Focus can only move into the list once the window is active.</summary>
    public async void OpenLocation(string location)
    {
        if (await Pane.NavigateAsync(location))
        {
            // The sidebar grabs focus while the window first activates; take it back afterwards.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, Pane.FocusContent);
        }
    }

    // ---------------------------------------------------------------- sidebar

    private void BuildSidebar()
    {
        AddLocationItem(Sidebar.MenuItems, "Home", Locations.Home, "");

        Sidebar.MenuItems.Add(new NavigationViewItemHeader { Content = "Folders" });
        foreach (var folder in KnownFolders.GetAll())
            AddLocationItem(Sidebar.MenuItems, folder.Name, folder.Path, folder.Glyph);

        _drivesHeader = new NavigationViewItemHeader { Content = "Drives" };
        Sidebar.MenuItems.Add(_drivesHeader);
        DriveService.Instance.Refresh();
        RebuildDriveItems();
    }

    private NavigationViewItem AddLocationItem(IList<object> target, string name, string location, string glyph)
    {
        var item = new NavigationViewItem
        {
            Content = name,
            Tag = location,
            Icon = new FontIcon { Glyph = glyph },
        };
        ToolTipService.SetToolTip(item, Locations.IsHome(location) ? null : location);
        target.Add(item);
        _locationItems.Add(item);
        return item;
    }

    private void RebuildDriveItems()
    {
        foreach (var old in _driveItems)
        {
            Sidebar.MenuItems.Remove(old);
            _locationItems.Remove(old);
        }
        _driveItems.Clear();

        foreach (var drive in DriveService.Instance.Drives)
        {
            var item = AddLocationItem(Sidebar.MenuItems, drive.Name, drive.Root, drive.Glyph);
            _driveItems.Add(item);
            drive.PropertyChanged += (_, _) =>
            {
                item.Content = drive.Name;
                ToolTipService.SetToolTip(item, drive.SpaceText.Length > 0 ? $"{drive.Name}\n{drive.SpaceText}" : drive.Name);
                if (Pane.Location.StartsWith(drive.Root[..2], StringComparison.OrdinalIgnoreCase)) UpdateStatus();
            };
        }
        SyncSidebarSelection();
    }

    // Selecting an entry (mouse, keyboard or accessibility tools) navigates via SelectionChanged.
    // Clicking the entry that is already selected doesn't change the selection, so ItemInvoked
    // handles that case: e.g. clicking "Downloads" while in Downloads\sub goes back to Downloads.
    private void OnSidebarSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_syncingSidebar && args.SelectedItemContainer?.Tag is string location)
            _ = Pane.NavigateAsync(location);
    }

    private void OnSidebarItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (args.InvokedItemContainer is { Tag: string location } item && ReferenceEquals(item, Sidebar.SelectedItem))
            _ = Pane.NavigateAsync(location);
    }

    /// <summary>Highlights the sidebar entry that contains the current location (the deepest match wins).</summary>
    private void SyncSidebarSelection()
    {
        var location = Pane.Location;
        NavigationViewItem? best = null;
        var bestLength = -1;

        foreach (var item in _locationItems)
        {
            if (item.Tag is not string tag) continue;
            var matches = Locations.AreSame(tag, location)
                || (!Locations.IsHome(tag) && !Locations.IsHome(location)
                    && location.StartsWith(tag.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
            if (matches && tag.Length > bestLength)
            {
                best = item;
                bestLength = tag.Length;
            }
        }

        _syncingSidebar = true;
        try { Sidebar.SelectedItem = best; }
        finally { _syncingSidebar = false; }
    }

    // ---------------------------------------------------------------- status bar

    private void UpdateStatus()
    {
        if (Pane.LoadingCount is { } loading)
        {
            StatusText.Text = loading > 0 ? $"Loading… {loading:N0} items" : "Loading…";
        }
        else if (Pane.IsHome)
        {
            var count = DriveService.Instance.Drives.Count;
            StatusText.Text = $"{count} {(count == 1 ? "drive" : "drives")}";
        }
        else
        {
            var text = $"{Pane.ItemCount:N0} {(Pane.ItemCount == 1 ? "item" : "items")}";
            var selected = Pane.SelectedItems;
            if (selected.Count > 0)
            {
                text += $"   ·   {selected.Count:N0} selected";
                var bytes = selected.Where(i => !i.IsDirectory).Sum(i => i.Entry.Size);
                if (bytes > 0) text += $"  ({SizeFormatter.Format(bytes)})";
            }
            StatusText.Text = text;
        }

        var drive = Pane.IsHome ? null : DriveService.Instance.Find(Pane.Location);
        SpaceText.Text = drive is { IsReady: true }
            ? $"{drive.Entry.Letter} {SizeFormatter.Format(drive.FreeBytes)} free"
            : "";
    }

    // ---------------------------------------------------------------- window

    /// <summary>Opens at 75% x 80% of the screen's work area, centered. Works at any DPI.</summary>
    private void SizeAndCenter()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var width = (int)(area.Width * 0.75);
        var height = (int)(area.Height * 0.8);
        AppWindow.MoveAndResize(new RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width,
            height));
    }

    /// <summary>Logs the time from process start to the first rendered frame.</summary>
    private void OnFirstFrame(object? sender, object e)
    {
        CompositionTarget.Rendering -= OnFirstFrame;
        var elapsed = DateTime.Now - Process.GetCurrentProcess().StartTime;

        // Warm up the shell (first type-name lookup costs ~70 ms) while the user is still looking at the window.
        _ = ShellThread.InvokeAsync(() => Shell.Files.FileTypeNames.Folder);

        // A NativeAOT build is a single native exe; a normal build ships a managed Tandem.dll next to it.
        var mode = File.Exists(Path.Combine(AppContext.BaseDirectory, "Tandem.dll")) ? "JIT" : "NativeAOT";
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"Startup: first frame after {elapsed.TotalMilliseconds:0} ms ({mode})"));
    }
}
