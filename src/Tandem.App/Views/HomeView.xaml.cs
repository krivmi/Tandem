using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tandem.Core.Files;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell;
using Tandem.Shell.Files;
using Tandem.Shell.Menus;

namespace Tandem.Views;

/// <summary>A pinned folder on the Home page.</summary>
public sealed record PinnedCard(string Name, string Path, string Glyph);

/// <summary>A recently used file on the Home page.</summary>
public sealed record RecentEntry(FileItem Item, string Folder, string UsedText);

/// <summary>Start page: pinned folders, drives with usage bars, and recently used files.</summary>
public sealed partial class HomeView : UserControl
{
    private const int RecentCount = 20;

    private readonly ObservableCollection<PinnedCard> _pinned = [];
    private readonly ObservableCollection<RecentEntry> _recent = [];
    private int _recentVersion;

    public HomeView()
    {
        InitializeComponent();
        // NativeAOT: ItemsSource is set in code (see README).
        PinnedGrid.ItemsSource = _pinned;
        DriveGrid.ItemsSource = DriveService.Instance.Drives;
        RecentList.ItemsSource = _recent;
        // Only while on screen, so closed tabs don't stay subscribed.
        Loaded += (_, _) =>
        {
            Pins.Store.Changed += RefreshPins;
            RefreshPins();
        };
        Unloaded += (_, _) => Pins.Store.Changed -= RefreshPins;
    }

    /// <summary>User picked a folder or drive.</summary>
    public event Action<string>? LocationInvoked;

    /// <summary>User wants a folder in a new tab.</summary>
    public event Action<string>? NewTabRequested;

    /// <summary>"Open file location" on a recent file: show its folder with the file selected.</summary>
    public event Action<string>? FileLocationRequested;

    /// <summary>A file couldn't be opened; the message explains why.</summary>
    public event Action<string>? OpenFailed;

    /// <summary>Re-reads the recent files (call when the page is shown).</summary>
    public async void Refresh()
    {
        var version = ++_recentVersion;
        List<RecentFile> files;
        try
        {
            files = await ShellThread.InvokeAsync(() => RecentFiles.Read(RecentCount));
        }
        catch (Exception ex)
        {
            Tandem.Core.Diagnostics.Log.Warn($"Couldn't list recent files: {ex.Message}");
            return;
        }
        if (version != _recentVersion) return; // a newer refresh is on its way

        _recent.Clear();
        foreach (var file in files)
        {
            var entry = new FileEntry
            {
                Name = Path.GetFileName(file.Path),
                FullPath = file.Path,
            };
            var item = new FileItem(entry, hideKnownExtension: false);
            IconCache.Instance.Request(item);
            _recent.Add(new RecentEntry(item, Path.GetDirectoryName(file.Path) ?? "", Describe(file.LastUsedUtc)));
        }
        NoRecent.Visibility = _recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RefreshPins()
    {
        _pinned.Clear();
        foreach (var pin in Pins.Store.Items) _pinned.Add(new PinnedCard(pin.Name, pin.Path, Pins.GlyphFor(pin.Path)));
        NoPins.Visibility = _pinned.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Today 14:05", "Yesterday 09:12", or a date.</summary>
    private static string Describe(DateTime utc)
    {
        var local = utc.ToLocalTime();
        var days = (DateTime.Today - local.Date).Days;
        return days switch
        {
            0 => $"Today {local:t}",
            1 => $"Yesterday {local:t}",
            _ => local.ToString("g"),
        };
    }

    private void OnDriveClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is DriveItem drive) LocationInvoked?.Invoke(drive.Root);
    }

    private void OnPinnedClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is PinnedCard pin) LocationInvoked?.Invoke(pin.Path);
    }

    private async void OnRecentClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not RecentEntry recent) return;
        if (await ShellLauncher.OpenAsync(recent.Item.FullPath) is { } error) OpenFailed?.Invoke(error);
    }

    /// <summary>Right-click a pinned folder: Windows' menu, plus Open in new tab and Unpin.</summary>
    private void OnPinnedRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not PinnedCard pin) return;
        e.Handled = true;
        var (x, y) = ShellContextMenu.CursorPosition();
        var extras = new[]
        {
            new MenuExtra("Open in new tab", () => NewTabRequested?.Invoke(pin.Path)),
            new MenuExtra("Unpin from sidebar", () => Pins.Store.Unpin(pin.Path)),
        };
        ShellContextMenu.Show(WindowHandle.Value, new[] { pin.Path }, pin.Path, x, y, extended: true, verb =>
        {
            switch (verb.ToLowerInvariant())
            {
                case "open" or "explore":
                    LocationInvoked?.Invoke(pin.Path);
                    return true;
                case "opennewwindow" or "opennewtab" or "opennewprocess":
                    NewTabRequested?.Invoke(pin.Path);
                    return true;
                default:
                    return false;
            }
        }, extras);
    }

    /// <summary>Right-click a recent file: Windows' menu, plus Open file location.</summary>
    private void OnRecentRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is not RecentEntry recent) return;
        e.Handled = true;
        var (x, y) = ShellContextMenu.CursorPosition();
        var path = recent.Item.FullPath;
        var extras = new[] { new MenuExtra("Open file location", () => FileLocationRequested?.Invoke(path)) };
        ShellContextMenu.Show(WindowHandle.Value, new[] { path }, recent.Folder, x, y, extended: true, _ => false, extras);
        Refresh(); // the file may have been deleted or renamed from the menu
    }
}
