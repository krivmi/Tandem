using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Tandem.Core.Files;
using Tandem.Models;
using Tandem.Shell.Operations;
using Windows.System;

namespace Tandem.Views;

/// <summary>File commands: keyboard shortcuts, the right-click menu and in-place rename.</summary>
public sealed partial class FileListView
{
    /// <summary>A file command from a key or the context menu. The pane carries it out.</summary>
    public event Action<FileCommand>? CommandRequested;

    /// <summary>Whether a second pane is open (shows "Copy/Move to other pane" in the menu).</summary>
    public Func<bool>? HasOtherPane { get; set; }

    private FileCommand? CommandForKey(VirtualKey key)
    {
        var ctrl = IsDown(VirtualKey.Control);
        var shift = IsDown(VirtualKey.Shift);
        var alt = IsDown(VirtualKey.Menu);
        if (alt) return null;

        return (key, ctrl, shift) switch
        {
            (VirtualKey.C, true, false) => FileCommand.Copy,
            (VirtualKey.X, true, false) => FileCommand.Cut,
            (VirtualKey.V, true, false) => FileCommand.Paste,
            (VirtualKey.C, true, true) => FileCommand.CopyPath,
            (VirtualKey.N, true, true) => FileCommand.NewFolder,
            (VirtualKey.Delete, false, false) => FileCommand.Delete,
            (VirtualKey.Delete, false, true) => FileCommand.DeletePermanently,
            (VirtualKey.F2, false, false) => FileCommand.Rename,
            (VirtualKey.F5, false, false) => FileCommand.CopyToOtherPane,
            (VirtualKey.F6, false, false) => FileCommand.MoveToOtherPane,
            _ => null,
        };
    }

    // ---------------------------------------------------------------- context menu

    /// <summary>
    /// Right-click: on an unselected row, select just that row first (like Explorer); on empty
    /// space, clear the selection so the menu acts on the folder.
    /// </summary>
    private void OnListRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var item = (e.OriginalSource as FrameworkElement)?.DataContext as FileItem;
        if (item is null)
        {
            List.SelectedItems.Clear();
        }
        else if (!List.SelectedItems.Contains(item))
        {
            List.SelectedItems.Clear();
            List.SelectedItems.Add(item);
        }

        e.Handled = true;
        MenuAnchor = Tandem.Shell.Menus.ShellContextMenu.CursorPosition();

        Tandem.Core.Diagnostics.Log.Debug($"Right-tap: item={item?.Name} shift={IsDown(VirtualKey.Shift)} at {MenuAnchor}");
        // Shift+right-click goes straight to Windows' full menu, as in Explorer.
        if (IsDown(VirtualKey.Shift))
        {
            CommandRequested?.Invoke(FileCommand.WindowsMenu);
            return;
        }
        BuildMenu().ShowAt((FrameworkElement)sender, new FlyoutShowOptions { Position = e.GetPosition((UIElement)sender) });
    }

    /// <summary>Where Windows' menu should open, in screen pixels: at the mouse, or at the selected row for the keyboard.</summary>
    public (int X, int Y) MenuAnchor { get; private set; }

    /// <summary>Context-menu key or Shift+F10: Tandem's menu at the selected row (or the top of the list).</summary>
    private void ShowMenuFromKeyboard()
    {
        var anchor = (SelectedItems.FirstOrDefault() is { } item ? List.ContainerFromItem(item) as FrameworkElement : null)
            ?? (FrameworkElement)(EmptyState.Visibility == Visibility.Visible ? EmptyState : List);
        var local = new Windows.Foundation.Point(24, Math.Min(anchor.ActualHeight, 32));
        MenuAnchor = ToScreen(anchor, local);
        BuildMenu().ShowAt(anchor, new FlyoutShowOptions { Position = local });
    }

    /// <summary>A point in an element to screen pixels (XAML is in DIPs relative to the window's client area).</summary>
    private (int X, int Y) ToScreen(UIElement element, Windows.Foundation.Point point)
    {
        var client = element.TransformToVisual(null).TransformPoint(point);
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        return Tandem.Shell.Menus.ShellContextMenu.ClientToScreen(Services.WindowHandle.Value, (int)(client.X * scale), (int)(client.Y * scale));
    }

    private MenuFlyout BuildMenu()
    {
        var menu = new MenuFlyout();
        var selected = SelectedItems;
        var dual = HasOtherPane?.Invoke() == true;
        var canPaste = FileClipboard.HasFiles();

        if (selected.Count > 0)
        {
            Add(menu, "Open", "", FileCommand.Open, "Enter");
            if (selected is [{ IsDirectory: true }])
                Add(menu, "Open in new tab", "", FileCommand.OpenInNewTab, "Middle-click");
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "Cut", "", FileCommand.Cut, "Ctrl+X");
            Add(menu, "Copy", "", FileCommand.Copy, "Ctrl+C");
            if (canPaste) Add(menu, "Paste", "", FileCommand.Paste, "Ctrl+V");
            if (dual)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                Add(menu, "Copy to other pane", "", FileCommand.CopyToOtherPane, "F5");
                Add(menu, "Move to other pane", "", FileCommand.MoveToOtherPane, "F6");
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            if (selected.Count == 1) Add(menu, "Rename", "", FileCommand.Rename, "F2");
            Add(menu, "Delete", "", FileCommand.Delete, "Del");
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, selected.Count == 1 ? "Copy path" : "Copy paths", "", FileCommand.CopyPath, "Ctrl+Shift+C");
            Add(menu, "Properties", "", FileCommand.Properties, "Alt+Enter");
        }
        else
        {
            Add(menu, "Paste", "", FileCommand.Paste, "Ctrl+V").IsEnabled = canPaste;
            Add(menu, "New folder", "", FileCommand.NewFolder, "Ctrl+Shift+N");
            menu.Items.Add(new MenuFlyoutSeparator());
            Add(menu, "Copy folder path", "", FileCommand.CopyPath, "Ctrl+Shift+C");
            Add(menu, "Properties", "", FileCommand.Properties, "Alt+Enter");
        }
        menu.Items.Add(new MenuFlyoutSeparator());
        Add(menu, "More options", "", FileCommand.WindowsMenu, "Shift+right-click");
        return menu;
    }

    private MenuFlyoutItem Add(MenuFlyout menu, string text, string glyph, FileCommand command, string shortcut)
    {
        var item = new MenuFlyoutItem
        {
            Text = text,
            Icon = new FontIcon { Glyph = glyph },
            KeyboardAcceleratorTextOverride = shortcut,
        };
        item.Click += (_, _) => CommandRequested?.Invoke(command);
        menu.Items.Add(item);
        return item;
    }

    // ---------------------------------------------------------------- rename

    /// <summary>
    /// Shows a small editor on the item's row. <paramref name="commit"/> returns null when the
    /// rename worked (or nothing changed), or a message to show while the editor stays open.
    /// </summary>
    public void BeginRename(FileItem item, Func<string, Task<string?>> commit)
    {
        List.SelectedItems.Clear();
        List.SelectedItems.Add(item);
        List.ScrollIntoView(item);
        List.UpdateLayout();
        if (List.ContainerFromItem(item) is not FrameworkElement row) return;

        var box = new TextBox { Text = item.Name, MinWidth = 280, MaxWidth = 520 };
        var error = new TextBlock
        {
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 280,
            Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SystemFillColorCriticalBrush"],
        };
        var panel = new StackPanel();
        panel.Children.Add(box);
        panel.Children.Add(error);

        var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        var busy = false;

        // Select the name without its extension, like Explorer. WinUI may move the caret a frame
        // or two after the box gets focus, so until the user types (and only briefly) put the
        // selection back whenever it changes; otherwise typing would be inserted, not replace.
        var stem = FileNames.StemLength(item.Name, item.IsDirectory);
        var untouched = true;
        var openedAt = Environment.TickCount64;
        void SelectStem() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (untouched) box.Select(0, stem);
        });
        box.GotFocus += (_, _) =>
        {
            if (untouched) box.Select(0, stem); // now, before any keystroke can arrive
            SelectStem();                        // and again once WinUI has settled
        };
        box.SelectionChanged += (_, _) =>
        {
            // Re-select right away (not queued): a fast first keystroke must not slip in between.
            // Selecting again raises SelectionChanged once more, but then the check is false.
            if (untouched && Environment.TickCount64 - openedAt < 500 && (box.SelectionStart != 0 || box.SelectionLength != stem))
                box.Select(0, stem);
        };
        box.TextChanged += (_, _) => untouched = false;

        box.KeyDown += async (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                flyout.Hide();
            }
            else if (e.Key == VirtualKey.Enter && !busy)
            {
                e.Handled = true;
                busy = true;
                var message = await commit(box.Text.Trim());
                busy = false;
                if (message is null)
                {
                    flyout.Hide();
                }
                else
                {
                    error.Text = message;
                    error.Visibility = Visibility.Visible;
                }
            }
        };

        flyout.ShowAt(row);
    }
}
