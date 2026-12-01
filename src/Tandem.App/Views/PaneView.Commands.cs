using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Tandem.Core.Files;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell.Operations;

namespace Tandem.Views;

/// <summary>
/// File commands for this tab: clipboard, delete, rename, new folder, drops and transfers from
/// the other pane. Operations run in Windows' copy engine; the folder watcher then shows the
/// results, and the affected items get selected once they appear.
/// </summary>
public sealed partial class PaneView
{
    private static readonly TimeSpan ExpectTimeout = TimeSpan.FromSeconds(15);

    private HashSet<string>? _expectedNames;
    private string? _renameWhenPresent;
    private DateTime _expectedSince;
    private int? _selectIndexAfterDelete;

    /// <summary>F5/F6: copy or move these to the other pane (the window decides and confirms).</summary>
    public event Action<IReadOnlyList<string>, bool>? TransferRequested;

    /// <summary>Whether a second pane is open (the window answers).</summary>
    public Func<bool>? HasOtherPane { get; set; }

    private static nint Owner => WindowHandle.Value;

    private void InitializeCommands()
    {
        Files.CommandRequested += command => _ = RunCommandAsync(command);
        Files.FilesDropped += (paths, target, move) => _ = TransferAsync(paths, target, move);
        Files.CurrentFolder = () => IsHome ? null : Location;
        Files.HasOtherPane = () => HasOtherPane?.Invoke() == true;
        Files.SelectionChanged += UpdateCommandButtons;
        SizeChanged += (_, e) => UpdateToolbarLayout(e.NewSize.Width);
        BuildMoreMenu();
        UpdateCommandButtons();
    }

    public async Task RunCommandAsync(FileCommand command)
    {
        if (IsHome) return;
        var selected = Files.SelectedItems;
        var paths = selected.Select(i => i.FullPath).ToArray();

        switch (command)
        {
            case FileCommand.Open:
                OnItemsInvoked(selected);
                break;
            case FileCommand.OpenInNewTab:
                foreach (var folder in selected.Where(i => i.IsDirectory)) OpenInNewTabRequested?.Invoke(folder.FullPath);
                break;
            case FileCommand.Copy or FileCommand.Cut when paths.Length > 0:
                if (!FileClipboard.SetFiles(Owner, paths, cut: command == FileCommand.Cut))
                    ShowMessage(InfoBarSeverity.Warning, "Clipboard busy", "Another app is using the clipboard. Try again.");
                break;
            case FileCommand.Paste:
                await PasteAsync();
                break;
            case FileCommand.Rename when selected is [var item]:
                BeginRename(item);
                break;
            case FileCommand.Delete or FileCommand.DeletePermanently when selected.Count > 0:
                await DeleteAsync(selected, permanently: command == FileCommand.DeletePermanently);
                break;
            case FileCommand.NewFolder:
                await NewFolderAsync();
                break;
            case FileCommand.CopyPath:
                FileClipboard.SetText(Owner, paths.Length > 0 ? string.Join("\r\n", paths) : Location);
                break;
            case FileCommand.CopyToOtherPane or FileCommand.MoveToOtherPane:
                TransferRequested?.Invoke(paths, command == FileCommand.MoveToOtherPane);
                break;
            case FileCommand.Properties:
                Tandem.Shell.Menus.ShellContextMenu.InvokeVerb(Owner, paths, Location, "properties");
                break;
            case FileCommand.WindowsMenu:
                ShowWindowsMenu(selected, paths);
                break;
        }
    }

    /// <summary>
    /// Windows' full context menu for the selection (or the folder background). Verbs that need
    /// Tandem's own handling are intercepted: opening folders navigates here instead of launching
    /// Explorer, and rename / delete / paste / new folder use Tandem's versions.
    /// </summary>
    private void ShowWindowsMenu(IReadOnlyList<FileItem> selected, IReadOnlyList<string> paths)
    {
        var (x, y) = Files.MenuAnchor;
        var singleFolder = selected is [{ IsDirectory: true } folder] ? folder : null;

        // Tandem's own commands, added to Windows' menu.
        var extras = new List<Tandem.Shell.Menus.MenuExtra>();
        if (singleFolder is not null)
        {
            extras.Add(new("Open in new tab", () => OpenInNewTabRequested?.Invoke(singleFolder.FullPath)));
            extras.Add(PinExtra(singleFolder.FullPath, singleFolder.Name));
        }
        else if (selected.Count == 0)
        {
            extras.Add(PinExtra(Location, null));
            extras.Add(new("Open PowerShell here", OpenPowerShell));
        }
        if (selected.Count > 0 && HasOtherPane?.Invoke() == true)
        {
            extras.Add(new("Copy to other pane\tF5", () => TransferRequested?.Invoke(paths, false)));
            extras.Add(new("Move to other pane\tF6", () => TransferRequested?.Invoke(paths, true)));
        }

        // Always the extended menu (what Explorer shows with Shift held).
        Tandem.Shell.Menus.ShellContextMenu.Show(Owner, paths, Location, x, y, extended: true, verb =>
        {
            switch (verb.ToLowerInvariant())
            {
                case "open" or "explore" when singleFolder is not null:
                    _ = NavigateAsync(singleFolder.FullPath);
                    return true;
                case "opennewwindow" or "opennewtab" or "opennewprocess" when singleFolder is not null:
                    OpenInNewTabRequested?.Invoke(singleFolder.FullPath);
                    return true;
                case "rename" when selected is [var item]:
                    BeginRename(item);
                    return true;
                case "delete" when selected.Count > 0:
                    _ = DeleteAsync(selected, permanently: false);
                    return true;
                case "paste" when selected.Count == 0:
                    _ = PasteAsync();
                    return true;
                case "newfolder":
                    _ = NewFolderAsync();
                    return true;
                default:
                    return false; // everything else (extensions, Open with, Send to, Properties, ...) runs as in Explorer
            }
        }, extras);
    }

    private static Tandem.Shell.Menus.MenuExtra PinExtra(string folder, string? name) =>
        Pins.Store.IsPinned(folder)
            ? new("Unpin from sidebar", () => Pins.Store.Unpin(folder))
            : new("Pin to sidebar", () => Pins.Store.Pin(folder, name));

    /// <summary>Opens this folder in File Explorer, with the selected item selected there too (Ctrl+Shift+E).</summary>
    public void OpenInExplorer()
    {
        var selected = IsHome ? null : Files.SelectedItems.FirstOrDefault()?.FullPath;
        var folder = IsHome ? null : Location;
        if (Tandem.Shell.ShellLauncher.OpenInExplorer(folder, selected) is { } error)
            ShowMessage(InfoBarSeverity.Warning, "File Explorer", error);
    }

    /// <summary>Opens PowerShell in this tab's folder (on Home: the user's profile folder).</summary>
    public void OpenPowerShell()
    {
        var folder = IsHome ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : Location;
        if (Tandem.Shell.Terminal.OpenPowerShell(folder, AppSettingsService.Current.Shell) is { } error)
            ShowMessage(InfoBarSeverity.Warning, "PowerShell", error);
    }

    /// <summary>Shows a short informational message above the file list.</summary>
    public void ShowInfo(string title, string message) => ShowMessage(InfoBarSeverity.Informational, title, message);

    /// <summary>Copies or moves into any folder, reporting problems in this tab (drops on the sidebar).</summary>
    public Task TransferToAsync(IReadOnlyList<string> paths, string target, bool move) => TransferAsync(paths, target, move);

    /// <summary>Copies or moves into this tab's folder (F5/F6 from the other pane).</summary>
    public Task TransferIntoAsync(IReadOnlyList<string> paths, bool move) => TransferAsync(paths, Location, move);

    private async Task TransferAsync(IReadOnlyList<string> paths, string target, bool move)
    {
        if (string.Equals(target.TrimEnd('\\'), Location.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            ExpectItems(paths.Select(Path.GetFileName).OfType<string>());

        var result = move
            ? await FileOperations.MoveAsync(paths, target, Owner)
            : await FileOperations.CopyAsync(paths, target, Owner);
        Report(result, move ? "Move" : "Copy");
    }

    private async Task PasteAsync()
    {
        if (FileClipboard.GetFiles(Owner) is not var (paths, cut)) return;
        await TransferAsync(paths, Location, cut);
        // A cut can only be pasted once, as in Explorer.
        if (cut) FileClipboard.Clear(Owner);
    }

    private async Task DeleteAsync(IReadOnlyList<FileItem> items, bool permanently)
    {
        var firstIndex = items.Select(i => _contents?.Items.IndexOf(i) ?? -1).Where(i => i >= 0).DefaultIfEmpty(0).Min();
        var result = await FileOperations.DeleteAsync(items.Select(i => i.FullPath).ToArray(), permanently, Owner,
            confirmRecycle: AppSettingsService.Current.ConfirmRecycle);
        if (result.Succeeded)
        {
            // Keep the keyboard position: select whatever now sits where the first deleted item was.
            _selectIndexAfterDelete = firstIndex;
            ApplyExpectedSelection();
        }
        Report(result, "Delete");
    }

    private async Task NewFolderAsync()
    {
        var folder = Location;
        var name = await Task.Run(() => FileNames.Unique(folder, "New folder", p => Directory.Exists(p) || File.Exists(p)));
        ExpectItems(new[] { name });
        _renameWhenPresent = name;
        var result = await FileOperations.NewFolderAsync(folder, name, Owner);
        Report(result, "New folder");
    }

    private void BeginRename(FileItem item) => Files.BeginRename(item, async newName =>
    {
        if (newName == item.Name) return null;
        if (FileNames.Validate(newName) is { } invalid) return invalid;

        var target = Path.Combine(Path.GetDirectoryName(item.FullPath)!, newName);
        var caseOnly = string.Equals(newName, item.Name, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && await Task.Run(() => File.Exists(target) || Directory.Exists(target)))
            return $"\"{newName}\" already exists in this folder.";

        ExpectItems(new[] { newName });
        var result = await FileOperations.RenameAsync(item.FullPath, newName, Owner);
        if (result.Succeeded || result.Cancelled) return null;
        return result.Error ?? "The rename failed.";
    });

    private void Report(FileOperationResult result, string what)
    {
        if (!result.Succeeded && !result.Cancelled && result.Error is { } error)
            ShowMessage(InfoBarSeverity.Error, $"{what} failed", error);
    }

    // ---------------------------------------------------------------- selecting results

    /// <summary>Selects these names as soon as they show up in the folder (they arrive via the watcher).</summary>
    private void ExpectItems(IEnumerable<string> names)
    {
        _expectedNames = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        _expectedSince = DateTime.UtcNow;
        ApplyExpectedSelection();
    }

    /// <summary>Called after the folder changed: selects items we are waiting for.</summary>
    private void ApplyExpectedSelection()
    {
        if (_contents is null) return;

        if (_selectIndexAfterDelete is { } index)
        {
            _selectIndexAfterDelete = null;
            var items = _contents.Items;
            if (items.Count > 0)
            {
                Files.SelectOnly(new[] { items[Math.Min(index, items.Count - 1)].Name });
                if (HasFocusWithin()) Files.FocusList();
            }
        }

        if (_expectedNames is null) return;
        if (DateTime.UtcNow - _expectedSince > ExpectTimeout)
        {
            _expectedNames = null;
            _renameWhenPresent = null;
            return;
        }

        var present = _expectedNames.Where(n => _contents.Find(n) is not null).ToList();
        if (present.Count == 0) return;

        Files.SelectOnly(present);
        foreach (var name in present) _expectedNames.Remove(name);
        if (_expectedNames.Count == 0) _expectedNames = null;

        if (_renameWhenPresent is { } rename && _contents.Find(rename) is { } item)
        {
            _renameWhenPresent = null;
            BeginRename(item);
        }
        else if (HasFocusWithin())
        {
            Files.FocusList();
        }
    }

    /// <summary>
    /// Whether keyboard focus is in this tab. Results that appear later (a paste finishing, F5
    /// into this pane, a drop) are selected here but must not pull focus away from the pane or
    /// app part the user is working in now.
    /// </summary>
    private bool HasFocusWithin()
    {
        for (var node = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
             node is not null;
             node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (ReferenceEquals(node, this)) return true;
        }
        return false;
    }

    private void ClearExpectations()
    {
        _expectedNames = null;
        _renameWhenPresent = null;
        _selectIndexAfterDelete = null;
    }

    // ---------------------------------------------------------------- toolbar

    private static readonly (FileCommand Command, string Label, string Glyph, string Keys)[] ToolbarCommands =
    [
        (FileCommand.NewFolder, "New folder", "", "Ctrl+Shift+N"),
        (FileCommand.Cut, "Cut", "", "Ctrl+X"),
        (FileCommand.Copy, "Copy", "", "Ctrl+C"),
        (FileCommand.Paste, "Paste", "", "Ctrl+V"),
        (FileCommand.Rename, "Rename", "", "F2"),
        (FileCommand.Delete, "Delete", "", "Del"),
    ];

    private readonly Dictionary<FileCommand, Button> _commandButtons = [];
    private readonly Dictionary<FileCommand, MenuFlyoutItem> _moreItems = [];

    private void BuildMoreMenu()
    {
        var menu = new MenuFlyout();
        foreach (var (command, label, glyph, keys) in ToolbarCommands)
        {
            var button = new Button
            {
                Content = new FontIcon { Glyph = glyph, FontSize = 14 },
                Style = (Style)Application.Current.Resources["ToolbarButtonStyle"],
                AllowFocusOnInteraction = false, // act on the list's selection without stealing its focus
            };
            ToolTipService.SetToolTip(button, $"{label} ({keys})");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, label);
            button.Click += (_, _) => _ = RunCommandAsync(command);
            CommandButtons.Children.Add(button);
            _commandButtons[command] = button;

            var item = new MenuFlyoutItem { Text = label, Icon = new FontIcon { Glyph = glyph }, KeyboardAcceleratorTextOverride = keys };
            item.Click += (_, _) => _ = RunCommandAsync(command);
            menu.Items.Add(item);
            _moreItems[command] = item;
        }
        MoreButton.Flyout = menu;
    }

    /// <summary>Narrow panes (two panes in a small window) fold the command buttons into a "…" menu.</summary>
    private void UpdateToolbarLayout(double width)
    {
        var compact = width < 760;
        CommandButtons.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        MoreButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateCommandButtons()
    {
        var count = IsHome ? 0 : Files.SelectedItems.Count;
        foreach (var (command, _, _, _) in ToolbarCommands)
        {
            var enabled = !IsHome && command switch
            {
                FileCommand.Cut or FileCommand.Copy or FileCommand.Delete => count > 0,
                FileCommand.Rename => count == 1,
                _ => true,
            };
            _commandButtons[command].IsEnabled = enabled;
            _moreItems[command].IsEnabled = enabled;
        }
        MoreButton.IsEnabled = !IsHome;
    }
}
