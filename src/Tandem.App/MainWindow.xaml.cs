using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Diagnostics;
using Tandem.Core.Formatting;
using Tandem.Core.Navigation;
using Tandem.Core.Session;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell;
using Windows.Graphics;

namespace Tandem;

/// <summary>
/// The main window: title bar, sidebar, one or two tabbed panes and the status bar.
/// Panes and keyboard shortcuts are in MainWindow.Panes.cs, session saving in MainWindow.Session.cs.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly List<NavigationViewItem> _locationItems = [];
    private readonly List<NavigationViewItem> _driveItems = [];
    private readonly List<NavigationViewItem> _pinnedItems = [];
    private readonly NavigationViewItemHeader _pinnedHeader = new() { Content = "Pinned" };
    private bool _syncingSidebar;

    public MainWindow()
    {
        InitializeComponent();
        IconCache.Initialize(DispatcherQueue);
        ThumbnailCache.Initialize(DispatcherQueue);
        WindowHandle.Value = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Shell.Operations.FileOperations.RunningChanged += () => DispatcherQueue.TryEnqueue(UpdateStatus);
        Shell.Interop.WindowHooks.Install(WindowHandle.Value);
        Shell.Interop.WindowHooks.DevicesChanged += OnDevicesChanged;
        // Cut files are drawn faded until pasted; the clipboard can change in any app.
        Shell.Interop.WindowHooks.ClipboardChanged += () => DispatcherQueue.TryEnqueue(CutFiles.Refresh);
        CutFiles.Refresh();
        Settings.CloseRequested += CloseSettings;
        Settings.ShortcutsRequested += ShowShortcuts;
        Settings.OpenFolderRequested += folder =>
        {
            CloseSettings();
            ActivePane.NewTab(folder);
        };
        Activated += (_, _) => DriveService.Instance.RefreshIfChanged();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon("Assets\\Tandem.ico");

        BuildSidebar();
        DriveService.Instance.DrivesChanged += RebuildDriveItems;
        InitializeSidebarExtras();
        InitializeSidebarDrop();

        RegisterShortcuts();
        PaneDivider.Dragged += OnPaneDividerDragged;
        RestoreSession();
        StartLocationChecks();

        Root.Loaded += (_, _) =>
        {
            CompositionTarget.Rendering += OnFirstFrame;
            UpdateCaptionButtonsInset();
        };
        AppWindow.Changed += OnAppWindowChanged;

        // Diagnostics: TANDEM_DEBUG_FOCUS=1 logs every keyboard-focus change (used to debug UI tests).
        if (Environment.GetEnvironmentVariable("TANDEM_DEBUG_FOCUS") == "1")
        {
            Microsoft.UI.Xaml.Input.FocusManager.GotFocus += (_, e) =>
            {
                var element = e.NewFocusedElement as FrameworkElement;
                var name = element is null ? "" : Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(element);
                Log.Info($"Focus -> {element?.Name}/{e.NewFocusedElement?.GetType().Name} '{name}'");
            };
        }
        Closed += (_, _) =>
        {
            SaveSessionNow();
            FolderViews.Store.SaveNow();
        };
    }

    // ---------------------------------------------------------------- settings

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (Settings.Visibility == Visibility.Visible) CloseSettings();
        else OpenSettings();
    }

    /// <summary>Shows the Settings page over the sidebar and panes (Esc or Back closes it).</summary>
    private void OpenSettings()
    {
        Settings.Visibility = Visibility.Visible;
        SettingsButton.IsChecked = true;
        Views.PreviewView.SetSuppressed(true); // preview handler windows would cover the page
        DispatcherQueue.TryEnqueue(Settings.FocusPage);
    }

    private void CloseSettings()
    {
        if (Settings.Visibility != Visibility.Visible) return;
        Settings.Visibility = Visibility.Collapsed;
        SettingsButton.IsChecked = false;
        Views.PreviewView.SetSuppressed(false);
        DispatcherQueue.TryEnqueue(() => ActiveView.FocusContent());
    }

    private void OnSettingsKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape) return;
        e.Handled = true;
        CloseSettings();
    }

    // ---------------------------------------------------------------- sidebar

    private void BuildSidebar()
    {
        // Home on its own at the top, then the user's pins, then drives and cloud folders.
        AddLocationItem(Sidebar.MenuItems, "Home", Locations.Home, "");

        // Pinned folders (the standard ones until the user changes them); right-click to unpin or move.
        Sidebar.MenuItems.Add(_pinnedHeader);
        RebuildPinnedItems();
        Pins.Store.Changed += RebuildPinnedItems;

        Sidebar.MenuItems.Add(new NavigationViewItemHeader { Content = "Drives" });
        DriveService.Instance.Refresh();
        RebuildDriveItems();
    }

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _deviceTimer;

    /// <summary>
    /// Windows sends several device messages for one USB stick; refresh once, half a second
    /// after the last one (the volume label is readable by then).
    /// </summary>
    private void OnDevicesChanged()
    {
        _deviceTimer ??= DispatcherQueue.CreateTimer();
        _deviceTimer.Interval = TimeSpan.FromMilliseconds(500);
        _deviceTimer.IsRepeating = false;
        _deviceTimer.Tick -= OnDeviceTimerTick;
        _deviceTimer.Tick += OnDeviceTimerTick;
        _deviceTimer.Start();
    }

    private void OnDeviceTimerTick(Microsoft.UI.Dispatching.DispatcherQueueTimer sender, object args) => DriveService.Instance.Refresh();

    /// <summary>Puts the pinned folders between the "Pinned" and "Drives" headers, in the user's order.</summary>
    private void RebuildPinnedItems()
    {
        foreach (var old in _pinnedItems)
        {
            Sidebar.MenuItems.Remove(old);
            _locationItems.Remove(old);
        }
        _pinnedItems.Clear();

        var pins = Pins.Store.Items;
        _pinnedHeader.Visibility = pins.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var index = Sidebar.MenuItems.IndexOf(_pinnedHeader) + 1;
        foreach (var pin in pins)
        {
            var item = CreateLocationItem(pin.Name, pin.Path, Pins.GlyphFor(pin.Path));
            Sidebar.MenuItems.Insert(index++, item);
            _pinnedItems.Add(item);
        }
        SyncSidebarSelection();
    }

    /// <summary>Right-click a drive or folder in the sidebar: Windows' menu for it (Eject, Disconnect, Format, Properties, ...).</summary>
    private void OnSidebarItemRightTapped(object sender, Microsoft.UI.Xaml.Input.RightTappedRoutedEventArgs e)
    {
        if (sender is not NavigationViewItem { Tag: string location } || Locations.IsHome(location)) return;
        e.Handled = true;
        var (x, y) = Shell.Menus.ShellContextMenu.CursorPosition();

        // Tandem's own items: open in a new tab; for pins and drives also rename and move.
        var entry = (NavigationViewItem)sender;
        var shownName = entry.Content as string ?? "";
        var extras = new List<Shell.Menus.MenuExtra> { new("Open in new tab", () => ActivePane.NewTab(location)) };
        if (_pinnedItems.Contains(entry))
        {
            var pins = Pins.Store.Items;
            var index = pins.ToList().FindIndex(p => Locations.AreSame(p.Path, location));
            extras.Add(new("Unpin from sidebar", () => Pins.Store.Unpin(location)));
            extras.Add(new("Rename…", () => _ = RenamePinAsync(location, shownName)));
            if (index > 0) extras.Add(new("Move up", () => Pins.Store.Move(location, -1)));
            if (index >= 0 && index < pins.Count - 1) extras.Add(new("Move down", () => Pins.Store.Move(location, +1)));
        }
        else if (_driveItems.Contains(entry))
        {
            var index = _driveItems.IndexOf(entry);
            extras.Add(new("Rename…", () => _ = RenameDriveAsync(location, shownName)));
            if (index > 0) extras.Add(new("Move up", () => MoveDrive(location, -1)));
            if (index < _driveItems.Count - 1) extras.Add(new("Move down", () => MoveDrive(location, +1)));
        }

        Shell.Menus.ShellContextMenu.Show(WindowHandle.Value, new[] { location }, location, x, y, extended: true, verb =>
        {
            switch (verb.ToLowerInvariant())
            {
                case "open" or "explore":
                    _ = ActiveView.NavigateAsync(location);
                    return true;
                case "opennewwindow" or "opennewtab" or "opennewprocess":
                    ActivePane.NewTab(location);
                    return true;
                default:
                    return false;
            }
        }, extras);
        DriveService.Instance.Refresh(); // after Eject / Disconnect
    }

    /// <summary>Swaps the glyph for Windows' own icon once it's loaded (drives, OneDrive, Synology Drive, ...).</summary>
    private static async void UseShellIcon(NavigationViewItem item, string path)
    {
        if (await LocationIcons.GetAsync(path) is { } source)
            item.Icon = new ImageIcon { Source = source, Width = 16, Height = 16 };
    }

    private NavigationViewItem AddLocationItem(IList<object> target, string name, string location, string glyph)
    {
        var item = CreateLocationItem(name, location, glyph);
        target.Add(item);
        return item;
    }

    private NavigationViewItem CreateLocationItem(string name, string location, string glyph)
    {
        var item = new NavigationViewItem
        {
            Content = name,
            Tag = location,
            Icon = new FontIcon { Glyph = glyph },
        };
        ToolTipService.SetToolTip(item, Locations.IsHome(location) ? null : location);
        item.RightTapped += OnSidebarItemRightTapped;
        _locationItems.Add(item);
        return item;
    }

    private readonly List<(DriveItem Drive, System.ComponentModel.PropertyChangedEventHandler Handler)> _driveHandlers = [];

    /// <summary>Drives, then cloud folders, in the user's order and with the user's names.</summary>
    private void RebuildDriveItems()
    {
        foreach (var old in _driveItems)
        {
            if (old.Tag is string oldPath && oldPath.Length <= 3) LocationIcons.Forget(oldPath);
            Sidebar.MenuItems.Remove(old);
            _locationItems.Remove(old);
        }
        _driveItems.Clear();
        foreach (var (drive, handler) in _driveHandlers) drive.PropertyChanged -= handler;
        _driveHandlers.Clear();

        var settings = AppSettingsService.Current;
        var entries = new List<(string Path, string Name, string Glyph, DriveItem? Drive)>();
        foreach (var drive in DriveService.Instance.Drives) entries.Add((drive.Root, drive.Name, drive.Glyph, drive));
        // OneDrive, Synology Drive and other synced folders belong with the drives.
        foreach (var cloud in Tandem.Shell.Files.CloudFolders.All())
            entries.Add((cloud.Path, cloud.Name, cloud.IsLibrary ? "\uE8F1" : "\uE753", null));

        foreach (var entry in SidebarOrder.Apply(entries, e => e.Path, settings.DriveOrder))
        {
            var item = AddLocationItem(Sidebar.MenuItems, settings.CustomName(entry.Path) ?? entry.Name, entry.Path, entry.Glyph);
            UseShellIcon(item, entry.Path);
            _driveItems.Add(item);
            if (entry.Drive is not { } drive) continue;

            System.ComponentModel.PropertyChangedEventHandler handler = (_, _) =>
            {
                var name = AppSettingsService.Current.CustomName(drive.Root) ?? drive.Name;
                item.Content = name;
                ToolTipService.SetToolTip(item, drive.SpaceText.Length > 0 ? $"{name}\n{drive.SpaceText}" : name);
                if (ActiveView.Location.StartsWith(drive.Root[..2], StringComparison.OrdinalIgnoreCase)) UpdateStatus();
            };
            drive.PropertyChanged += handler;
            _driveHandlers.Add((drive, handler));
        }
        SyncSidebarSelection();
    }

    // Selecting an entry (mouse, keyboard or accessibility tools) navigates via SelectionChanged.
    // Clicking the entry that is already selected doesn't change the selection, so ItemInvoked
    // handles that case: e.g. clicking "Downloads" while in Downloads\sub goes back to Downloads.
    private void OnSidebarSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (!_syncingSidebar && args.SelectedItemContainer?.Tag is string location)
        {
            CloseSettings();
            _ = ActiveView.NavigateAsync(location);
        }
    }

    private void OnSidebarItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        CloseSettings();
        if (args.InvokedItemContainer is { Tag: string location } item && ReferenceEquals(item, Sidebar.SelectedItem))
            _ = ActiveView.NavigateAsync(location);
    }

    /// <summary>Highlights the sidebar entry that contains the active pane's location (the deepest match wins).</summary>
    private void SyncSidebarSelection()
    {
        if (_panes.Count == 0) return;
        var location = ActiveView.Location;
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
        if (_panes.Count == 0) return;
        var view = ActiveView;
        if (view.LoadingCount is { } loading)
        {
            StatusText.Text = loading > 0 ? $"Loading… {loading:N0} items" : "Loading…";
        }
        else if (view.IsHome)
        {
            var count = DriveService.Instance.Drives.Count;
            StatusText.Text = $"{count} {(count == 1 ? "drive" : "drives")}";
        }
        else
        {
            var text = view.IsFiltered
                ? $"{view.ShownCount:N0} of {view.ItemCount:N0} items match the filter"
                : $"{view.ItemCount:N0} {(view.ItemCount == 1 ? "item" : "items")}";
            var selected = view.SelectedItems;
            if (selected.Count > 0)
            {
                text += $"   ·   {selected.Count:N0} selected";
                var bytes = selected.Where(i => !i.IsDirectory).Sum(i => i.Entry.Size);
                if (bytes > 0) text += $"  ({SizeFormatter.Format(bytes)})";
            }
            StatusText.Text = text;
        }

        var drive = view.IsHome ? null : DriveService.Instance.Find(view.Location);
        var space = drive is { IsReady: true }
            ? $"{drive.Entry.Letter} {SizeFormatter.Format(drive.FreeBytes)} free"
            : "";
        var running = Shell.Operations.FileOperations.Running;
        var operations = running > 0 ? $"{running} {(running == 1 ? "operation" : "operations")} running" : "";
        SpaceText.Text = string.Join("   ·   ", new[] { operations, space }.Where(s => s.Length > 0));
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

    /// <summary>Keeps the dual-pane toggle clear of the minimize/maximize/close buttons at any DPI.</summary>
    private void UpdateCaptionButtonsInset()
    {
        // While minimized Windows reports a meaningless inset (and the scale can be 0), which used
        // to produce an invalid width and crash. Only apply sane values.
        var scale = Root.XamlRoot?.RasterizationScale ?? 1.0;
        var inset = AppWindow.TitleBar.RightInset;
        if (scale <= 0 || inset <= 0) return;
        var width = inset / scale;
        if (double.IsFinite(width) && width < 1000)
            CaptionButtonsColumn.Width = new GridLength(width);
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
