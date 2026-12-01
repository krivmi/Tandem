using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core.Session;
using Tandem.Services;

namespace Tandem;

/// <summary>Sidebar extras: drag its edge to resize, reorder and rename drives, rename pins.</summary>
public sealed partial class MainWindow
{
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _sidebarWidthSaveTimer;

    private void InitializeSidebarExtras()
    {
        SidebarSplitter.HorizontalAlignment = HorizontalAlignment.Left;
        SidebarSplitter.Children[0].Opacity = 0; // the sidebar's edge is the line; the handle stays invisible
        SidebarSplitter.Dragged += OnSidebarSplitterDragged;
        SidebarSplitter.DoubleTapped += (_, _) => SetSidebarWidth(AppSettings.DefaultSidebarWidth, save: true);
        SetSidebarWidth(AppSettingsService.Current.SidebarWidth, save: false);
        AppSettingsService.Store.Changed += RebuildDriveItems; // order and names
        AppSettingsService.Store.Changed += RefreshIfListingChanged;
        _listing = (AppSettingsService.ShowHidden, AppSettingsService.HideKnownExtensions);
    }

    private (bool ShowHidden, bool HideExtensions) _listing;

    /// <summary>Hidden items or extensions were switched: show every open folder again.</summary>
    private void RefreshIfListingChanged()
    {
        var listing = (AppSettingsService.ShowHidden, AppSettingsService.HideKnownExtensions);
        if (listing == _listing) return;
        _listing = listing;
        foreach (var pane in _panes)
        {
            foreach (var view in pane.LoadedViews)
            {
                if (!view.IsHome) _ = view.RefreshAsync();
            }
        }
    }

    private void OnSidebarSplitterDragged(double delta) => SetSidebarWidth(Sidebar.OpenPaneLength + delta, save: true);

    private void SetSidebarWidth(double width, bool save)
    {
        width = Math.Clamp(width, AppSettings.MinSidebarWidth, AppSettings.MaxSidebarWidth);
        Sidebar.OpenPaneLength = width;
        SidebarSplitter.Margin = new Thickness(width - 5, 0, 0, 0);
        if (!save) return;

        // Save once the drag settles, not on every pixel.
        if (_sidebarWidthSaveTimer is null)
        {
            _sidebarWidthSaveTimer = DispatcherQueue.CreateTimer();
            _sidebarWidthSaveTimer.Interval = TimeSpan.FromMilliseconds(500);
            _sidebarWidthSaveTimer.IsRepeating = false;
            _sidebarWidthSaveTimer.Tick += (_, _) => AppSettingsService.Store.UpdateQuietly(s => s.SidebarWidth = Sidebar.OpenPaneLength);
        }
        _sidebarWidthSaveTimer.Start();
    }

    /// <summary>The paths of the drives and cloud folders in the order the sidebar shows them.</summary>
    private List<string> ShownDrivePaths() => _driveItems.Select(i => i.Tag as string).OfType<string>().ToList();

    private void MoveDrive(string path, int delta)
    {
        if (SidebarOrder.Move(ShownDrivePaths(), path, delta) is { } order)
            AppSettingsService.Store.Update(s => s.DriveOrder = order);
    }

    private async Task RenameDriveAsync(string path, string currentName)
    {
        if (await AskNameAsync("Rename in the sidebar", currentName) is not { } name) return;
        AppSettingsService.Store.Update(s =>
        {
            if (string.IsNullOrWhiteSpace(name)) s.CustomNames.Remove(AppSettings.Key(path));
            else s.CustomNames[AppSettings.Key(path)] = name.Trim();
        });
    }

    private async Task RenamePinAsync(string path, string currentName)
    {
        if (await AskNameAsync("Rename pinned folder", currentName) is { } name) Pins.Store.Rename(path, name);
    }

    /// <summary>A small dialog asking for a name. Empty = the original name. Null if cancelled.</summary>
    private async Task<string?> AskNameAsync(string title, string current)
    {
        var box = new TextBox
        {
            Text = current,
            PlaceholderText = "Leave empty for the original name",
            MinWidth = 320,
        };
        box.Loaded += (_, _) =>
        {
            box.SelectAll();
            box.Focus(FocusState.Programmatic);
        };
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = title,
            Content = box,
            PrimaryButtonText = "Rename",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        Views.PreviewView.SetSuppressed(true); // preview handler windows would cover the dialog
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
        }
        finally
        {
            Views.PreviewView.SetSuppressed(Settings.Visibility == Visibility.Visible);
        }
    }
}
