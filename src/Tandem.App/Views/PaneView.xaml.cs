using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Tandem.Core.Diagnostics;
using Tandem.Core.Files;
using Tandem.Core.Navigation;
using Tandem.Core.Paths;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell;
using Tandem.Shell.Drives;
using Tandem.Shell.Files;
using Windows.System;
using WinRT;

namespace Tandem.Views;

/// <summary>
/// The view of one tab: toolbar, address bar and content (Home page or a folder).
/// Owns the tab's history and the live view of its current folder. Keyboard shortcuts live in
/// MainWindow, which sends them to the active pane's active tab.
/// </summary>
public sealed partial class PaneView : UserControl
{
    private enum NavigationKind { New, Back, Forward, Replace }

    private static readonly TimeSpan SpinnerDelay = TimeSpan.FromMilliseconds(150);

    private readonly NavigationHistory _history = new(Locations.Home);
    private SortOrder _sort = SortOrder.Default;
    private FolderContents? _contents;
    private FolderWatcher? _watcher;
    private CancellationTokenSource? _loadCts;
    private int _suggestVersion;
    private bool _focusWhenShown;
    private int _addressSession;
    private bool _addressUntouched;
    private long _addressOpenedAt;
    private TextBox? _addressTextBox;

    public PaneView()
    {
        InitializeComponent();

        Files.ItemsInvoked += OnItemsInvoked;
        Files.UpRequested += () => _ = GoUpAsync();
        Files.SortRequested += OnSortRequested;
        Files.SelectionChanged += () => StatusChanged?.Invoke();
        Files.OpenInNewTabRequested += item => OpenInNewTabRequested?.Invoke(item.FullPath);
        Files.ViewModeRequested += ApplyView;
        ViewButton.Click += (_, _) =>
        {
            if (IsHome) return;
            BuildViewMenu().ShowAt(ViewButton, new Microsoft.UI.Xaml.Controls.Primitives.FlyoutShowOptions { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight });
        };
        Files.SwitchPaneRequested = () => SwitchPaneRequested?.Invoke() ?? false;
        HomePage.LocationInvoked += location => _ = NavigateAsync(location);
        HomePage.NewTabRequested += location => OpenInNewTabRequested?.Invoke(location);
        HomePage.FileLocationRequested += path =>
        {
            if (Path.GetDirectoryName(path) is { } folder) _ = NavigateAsync(folder, Path.GetFileName(path));
        };
        HomePage.OpenFailed += message => ShowMessage(InfoBarSeverity.Warning, "Couldn't open", message);
        TerminalButton.Click += (_, _) => OpenPowerShell();

        // Mouse back/forward buttons, even when a child already handled the click.
        AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), handledEventsToo: true);
        Unloaded += (_, _) => StopWatching();

        InitializeCommands();
        InitializeFilter();
        InitializePreview();
        ShowHome();
        UpdateChrome();
    }

    /// <summary>The current location: a folder path or <see cref="Locations.Home"/>.</summary>
    public string Location => _history.Current;

    public bool IsHome => Locations.IsHome(Location);

    public int ItemCount => _contents?.Count ?? 0;

    public IReadOnlyList<FileItem> SelectedItems => IsHome ? [] : Files.SelectedItems;

    /// <summary>Items read so far while a slow folder is loading, or null when not loading.</summary>
    public int? LoadingCount { get; private set; }

    public event Action? LocationChanged;

    public event Action? StatusChanged;

    /// <summary>The user middle-clicked a folder: open it in a new tab.</summary>
    public event Action<string>? OpenInNewTabRequested;

    /// <summary>Tab pressed in the file list: switch to the other pane. Returns true if there is one.</summary>
    public Func<bool>? SwitchPaneRequested { get; set; }

    public bool CanGoBack => _history.CanGoBack;

    public Task<bool> NavigateAsync(string location, string? selectName = null) =>
        GoAsync(location, NavigationKind.New, selectName is null ? null : new[] { selectName });

    /// <summary>
    /// Opens a location as the tab's starting point (restored or new tabs): no Back entry to the
    /// placeholder Home page it was created with.
    /// </summary>
    public Task<bool> OpenAsync(string location) => GoAsync(location, NavigationKind.Replace, null);

    /// <summary>Stops watching the folder. Call when the tab is closed.</summary>
    public void Close()
    {
        _loadCts?.Cancel();
        StopWatching();
        Preview.Close();
    }

    public async Task GoBackAsync()
    {
        if (_history.PeekBack() is { } target)
            await GoAsync(target, NavigationKind.Back, ChildToSelect(target));
    }

    public async Task GoForwardAsync()
    {
        if (_history.PeekForward() is { } target)
            await GoAsync(target, NavigationKind.Forward, ChildToSelect(target));
    }

    /// <summary>Goes to the parent folder and selects the folder we came from. From a drive root, goes Home.</summary>
    public async Task GoUpAsync()
    {
        if (IsHome) return;
        var parent = PathSegments.GetParent(Location) ?? Locations.Home;
        await GoAsync(parent, NavigationKind.New, ChildToSelect(parent));
    }

    /// <summary>Reloads the folder, keeping the selection. If the folder is gone, moves to the nearest parent that exists.</summary>
    public async Task RefreshAsync()
    {
        var selected = Files.SelectedItems.Select(i => i.Name).ToList();
        var result = await LoadAsync(Location, selected, focusList: false);
        if (result is FolderError.NotFound or FolderError.DriveNotReady && !IsHome)
            await MoveToExistingParentAsync(Location);
    }

    private Task<bool>? _existsCheck;

    /// <summary>
    /// Checks that the folder shown still exists, and if it is gone (deleted, moved, renamed,
    /// its drive removed), moves to the nearest parent that exists. Called after Tandem's own
    /// operations, every couple of seconds for visible tabs, and when a tab is shown. The folder
    /// watcher can't catch this: it watches the folder's contents, and when a folder goes to the
    /// Recycle Bin the watcher silently follows it there.
    /// </summary>
    public async Task CheckLocationAsync()
    {
        if (IsHome || _contents is null) return;
        if (_existsCheck is { IsCompleted: false }) return; // a slow (network) check is still running

        var location = Location;
        var check = Task.Run(() => Directory.Exists(location));
        _existsCheck = check;

        // Don't wait on a drive that isn't answering; the next check will see the result.
        if (await Task.WhenAny(check, Task.Delay(3000)) != check) return;
        if (check.Result || !Locations.AreSame(location, Location) || IsHome) return;

        Log.Info($"Folder disappeared: {location}");
        await MoveToExistingParentAsync(location);
    }

    private async Task MoveToExistingParentAsync(string missing)
    {
        var fallback = await Task.Run(() => NearestExistingParent(missing));
        // Only take keyboard focus if it was already here: another pane may be the one in use.
        if (await LoadAsync(fallback, null, focusList: HasFocusWithin()) is null)
        {
            _history.ReplaceCurrent(fallback);
            UpdateChrome();
            LocationChanged?.Invoke();
            ShowMessage(InfoBarSeverity.Warning, "Folder no longer available", $"\"{missing}\" was moved, deleted or disconnected.");
        }
    }

    /// <summary>Puts keyboard focus on the file list (when a folder is shown).</summary>
    public void FocusContent()
    {
        if (IsHome) return;
        // A new tab or pane may still be loading its folder: focus the list as soon as it's shown.
        if (_contents is null) _focusWhenShown = true;
        else Files.FocusList();
    }

    public void EditAddress()
    {
        BreadcrumbHost.Visibility = Visibility.Collapsed;
        AddressBox.Visibility = Visibility.Visible;
        AddressBox.UpdateLayout();

        // The whole path must be selected so the first keystroke replaces it.
        _addressSession++;
        _addressUntouched = true;
        _addressOpenedAt = Environment.TickCount64;
        AddressBox.Text = IsHome ? "" : Location;

        // Move focus after the current input event has finished. When this runs from a keyboard
        // shortcut (Ctrl+L), WinUI can otherwise put focus back on the element that received
        // the key, which closes the editor again right away.
        var session = _addressSession;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (session == _addressSession && AddressBox.Visibility == Visibility.Visible)
                AddressBox.Focus(FocusState.Programmatic);
        });
    }

    // ---------------------------------------------------------------- navigation core

    private async Task<bool> GoAsync(string location, NavigationKind kind, IReadOnlyList<string>? select)
    {
        var target = Resolve(location);
        // A filter belongs to one folder.
        if (!Locations.AreSame(target, Location)) CloseFilter(focusList: false);
        if (await LoadAsync(target, select, focusList: true) is not null)
            return false;

        switch (kind)
        {
            case NavigationKind.New: _history.Navigate(target); break;
            case NavigationKind.Back: _history.GoBack(); break;
            case NavigationKind.Forward: _history.GoForward(); break;
            case NavigationKind.Replace: _history.ReplaceCurrent(target); break;
        }

        UpdateChrome();
        LocationChanged?.Invoke();
        return true;
    }

    /// <summary>Loads and shows a location. Returns null on success, or why it failed (the error is already shown).</summary>
    private async Task<FolderError?> LoadAsync(string target, IReadOnlyList<string>? select, bool focusList)
    {
        _loadCts?.Cancel();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        IconCache.Instance.CancelPending();

        if (Locations.IsHome(target))
        {
            ShowHome();
            return null;
        }

        var options = AppSettingsService.ReadOptions();
        var hideExtensions = AppSettingsService.HideKnownExtensions;
        // Each folder remembers its own sort order (and view), like Explorer.
        var sort = FolderViews.For(target).Sort;
        ThumbnailCache.Instance.CancelPending();
        ShowSpinnerSoon(cts);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var contents = await Task.Run(() =>
            {
                var entries = DirectoryReader.Read(target, options, cts.Token, count => ReportProgress(cts, count));
                FileTypeNames.Fill(entries);
                FileEntryComparer.Sort(entries, sort);
                return new FolderContents(target, entries, sort, hideExtensions);
            }, cts.Token);

            if (_loadCts != cts) return FolderError.Other; // superseded by a newer navigation
            var readMs = timer.ElapsedMilliseconds;
            ShowFolder(contents, select, focusList);
            if (timer.ElapsedMilliseconds > 100)
                Log.Info($"Slow folder: {target} ({contents.Count:N0} items) read+sort {readMs} ms, shown after {timer.ElapsedMilliseconds} ms");
            return null;
        }
        catch (OperationCanceledException)
        {
            return FolderError.Other;
        }
        catch (FolderReadException ex)
        {
            if (_loadCts == cts) ShowReadError(ex);
            return ex.Error;
        }
        catch (Exception ex)
        {
            Log.Error($"Loading {target} failed", ex);
            if (_loadCts == cts) ShowMessage(InfoBarSeverity.Error, "Can't open this folder", ex.Message);
            return FolderError.Other;
        }
        finally
        {
            if (_loadCts == cts)
            {
                // Stops the delayed spinner and any queued progress report from switching "Loading…" back on.
                cts.Cancel();
                SetLoading(null);
            }
        }
    }

    private void ShowHome()
    {
        ClearExpectations();
        StopWatching();
        _contents = null;
        ApplyPreview();
        ErrorBar.IsOpen = false;
        Files.Visibility = Visibility.Collapsed;
        HomePage.Visibility = Visibility.Visible;
        SetLoading(null);
        DriveService.Instance.Refresh();
        HomePage.Refresh();
    }

    private void ShowFolder(FolderContents contents, IReadOnlyList<string>? select, bool focusList)
    {
        var previous = _contents?.Path;
        StopWatching();
        _contents = contents;
        _sort = contents.Sort;
        ErrorBar.IsOpen = false;
        HomePage.Visibility = Visibility.Collapsed;
        Files.Visibility = Visibility.Visible;
        Files.SetViewMode(FolderViews.For(contents.Path).View);
        Files.Show(contents);
        ApplyPreview();
        UpdatePreview();
        var sameFolder = previous is not null && Tandem.Core.Navigation.Locations.AreSame(previous, contents.Path);
        if (!sameFolder) ClearExpectations();
        if (select is { Count: > 0 }) Files.Select(select);
        if (focusList || _focusWhenShown) Files.FocusList();
        _focusWhenShown = false;
        StartWatching(contents);
        ApplyExpectedSelection();
        UpdateCommandButtons();
        StatusChanged?.Invoke();
    }

    /// <summary>When moving to a parent of the current folder, the child to re-select (the folder we came from).</summary>
    private IReadOnlyList<string>? ChildToSelect(string target) =>
        Locations.ChildOnPath(target, Location) is { } child ? new[] { child } : null;

    /// <summary>Expands %VARIABLES% and resolves paths typed relative to the current folder.</summary>
    private string Resolve(string location)
    {
        if (Locations.IsHome(location)) return Locations.Home;
        var path = Environment.ExpandEnvironmentVariables(location.Trim().Trim('"'));
        if (!Path.IsPathFullyQualified(path) && !path.StartsWith(@"\\", StringComparison.Ordinal) && !IsHome)
            path = Path.GetFullPath(Path.Combine(Location, path));
        return PathSegments.Normalize(path);
    }

    private static string NearestExistingParent(string path)
    {
        for (var p = PathSegments.GetParent(path); p is not null; p = PathSegments.GetParent(p))
        {
            if (Directory.Exists(p)) return p;
        }
        return Locations.Home;
    }

    // ---------------------------------------------------------------- live updates

    private void StartWatching(FolderContents contents)
    {
        var options = AppSettingsService.ReadOptions();
        _watcher = FolderWatcher.TryStart(contents.Path, changes => OnFolderChanged(contents, changes, options));
    }

    private void StopWatching()
    {
        _watcher?.Dispose();
        _watcher = null;
    }

    /// <summary>Runs on a thread-pool thread: reads the changed entries, then applies them on the UI thread.</summary>
    private void OnFolderChanged(FolderContents contents, FolderChanges changes, ReadOptions options)
    {
        List<EntryUpdate>? updates = null;
        if (!changes.NeedsFullReload && changes.Names.Count <= 500)
        {
            updates = changes.Names
                .Select(name => new EntryUpdate(name, DirectoryReader.ReadOne(Path.Combine(contents.Path, name), options)))
                .ToList();
            FileTypeNames.Fill(updates.Where(u => u.Entry is not null).Select(u => u.Entry!).ToList());
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_contents != contents) return; // the user moved on
            if (updates is null || !contents.Apply(updates))
                _ = RefreshAsync();
            else
                ApplyExpectedSelection();
            StatusChanged?.Invoke();
        });
    }

    // ---------------------------------------------------------------- opening items

    private async void OnItemsInvoked(IReadOnlyList<FileItem> items)
    {
        // Several files: open each (capped, like Explorer's warning threshold). Folders: open the first.
        string? folderToOpen = items.FirstOrDefault(i => i.IsDirectory)?.FullPath;
        foreach (var file in items.Where(i => !i.IsDirectory).Take(15))
        {
            // A shortcut to a folder opens the folder here instead of launching Explorer.
            if (file.Entry.Extension == ".lnk"
                && await ShellThread.InvokeAsync(() => Shortcuts.GetTarget(file.FullPath)) is { } target
                && await Task.Run(() => Directory.Exists(target)))
            {
                folderToOpen ??= target;
                continue;
            }

            if (await ShellLauncher.OpenAsync(file.FullPath) is { } error)
                ShowMessage(InfoBarSeverity.Error, "Can't open file", error);
        }

        if (folderToOpen is not null)
            await NavigateAsync(folderToOpen);
    }

    /// <summary>Address bar input: a folder opens; a file opens in its app and its folder is shown with it selected.</summary>
    private async Task OpenTypedAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        var target = Resolve(text);
        var isFile = await Task.Run(() => File.Exists(target));
        if (!isFile)
        {
            await GoAsync(target, NavigationKind.New, null);
            return;
        }

        if (await ShellLauncher.OpenAsync(target) is { } error)
            ShowMessage(InfoBarSeverity.Error, "Can't open file", error);
        if (Path.GetDirectoryName(target) is { } folder)
            await NavigateAsync(folder, Path.GetFileName(target));
    }

    // ---------------------------------------------------------------- sorting

    private void OnSortRequested(SortColumn column) => ApplySort(_sort.Toggle(column));

    private void ApplySort(SortOrder sort)
    {
        _sort = sort;
        if (_contents is null) return;
        _contents.Resort(_sort);
        Files.ShowResorted(_contents);
        RememberView();
    }

    private void ApplyView(Tandem.Core.Session.ViewMode mode)
    {
        if (IsHome) return;
        Files.SetViewMode(mode);
        RememberView();
    }

    private void RememberView() =>
        FolderViews.Store.Set(Location, new Tandem.Core.Session.FolderView(Files.ViewMode, _sort.Column, _sort.Descending));

    /// <summary>The View menu: the three views and "Sort by" (the icon views have no column headers).</summary>
    private MenuFlyout BuildViewMenu()
    {
        var menu = new MenuFlyout();
        foreach (var (mode, label, glyph, keys) in new[]
        {
            (Tandem.Core.Session.ViewMode.Details, "Details", "", "Ctrl+Shift+6"),
            (Tandem.Core.Session.ViewMode.MediumIcons, "Medium icons", "", "Ctrl+Shift+3"),
            (Tandem.Core.Session.ViewMode.LargeIcons, "Large icons", "", "Ctrl+Shift+2"),
        })
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = label,
                GroupName = "view",
                IsChecked = Files.ViewMode == mode,
                Icon = new FontIcon { Glyph = glyph },
                KeyboardAcceleratorTextOverride = keys,
            };
            item.Click += (_, _) => ApplyView(mode);
            menu.Items.Add(item);
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        var sortMenu = new MenuFlyoutSubItem { Text = "Sort by", Icon = new FontIcon { Glyph = "" } };
        foreach (var (column, label) in new[]
        {
            (SortColumn.Name, "Name"), (SortColumn.Status, "Status"), (SortColumn.DateModified, "Date modified"), (SortColumn.Type, "Type"), (SortColumn.Size, "Size"),
        })
        {
            if (column == SortColumn.Status && !Files.ShowsStatus) continue;
            var item = new RadioMenuFlyoutItem { Text = label, GroupName = "sort", IsChecked = _sort.Column == column };
            item.Click += (_, _) => ApplySort(_sort.Column == column ? _sort : new SortOrder(column, column is SortColumn.DateModified or SortColumn.Size));
            sortMenu.Items.Add(item);
        }
        sortMenu.Items.Add(new MenuFlyoutSeparator());
        var descending = new ToggleMenuFlyoutItem { Text = "Descending", IsChecked = _sort.Descending };
        descending.Click += (_, _) => ApplySort(_sort with { Descending = !_sort.Descending });
        sortMenu.Items.Add(descending);
        menu.Items.Add(sortMenu);

        // Explorer's View > Show toggles; they become Tandem's own setting (see Settings).
        menu.Items.Add(new MenuFlyoutSeparator());
        var hidden = new ToggleMenuFlyoutItem { Text = "Hidden items", IsChecked = AppSettingsService.ShowHidden };
        hidden.Click += (_, _) => AppSettingsService.Store.Update(s =>
            s.HiddenFiles = hidden.IsChecked ? Tandem.Core.Session.ExplorerOverride.Show : Tandem.Core.Session.ExplorerOverride.Hide);
        menu.Items.Add(hidden);
        var extensions = new ToggleMenuFlyoutItem { Text = "File name extensions", IsChecked = !AppSettingsService.HideKnownExtensions };
        extensions.Click += (_, _) => AppSettingsService.Store.Update(s =>
            s.FileExtensions = extensions.IsChecked ? Tandem.Core.Session.ExplorerOverride.Show : Tandem.Core.Session.ExplorerOverride.Hide);
        menu.Items.Add(extensions);
        return menu;
    }

    // ---------------------------------------------------------------- chrome: buttons, breadcrumb, status

    private void UpdateChrome()
    {
        BackButton.IsEnabled = _history.CanGoBack;
        ForwardButton.IsEnabled = _history.CanGoForward;
        UpButton.IsEnabled = !IsHome;

        var crumbs = new List<BreadcrumbItem>();
        if (IsHome)
        {
            crumbs.Add(new BreadcrumbItem("Home", Locations.Home));
            LocationIcon.Glyph = "\uE80F";
        }
        else
        {
            var segments = PathSegments.Split(Location);
            for (var i = 0; i < segments.Count; i++)
            {
                var name = segments[i].Name;
                if (i == 0 && DriveService.Instance.Find(segments[0].FullPath) is { } drive)
                    name = drive.Name;
                crumbs.Add(new BreadcrumbItem(name, segments[i].FullPath));
            }

            var kind = DriveService.Instance.Find(Location)?.Entry.Kind;
            LocationIcon.Glyph = segments.Count == 1
                ? kind == DriveKind.Network || Location.StartsWith(@"\\", StringComparison.Ordinal) ? "\uE8CE" : "\uEDA2"
                : "\uE8B7";
        }
        Breadcrumb.ItemsSource = crumbs;
        UpdateCommandButtons();
    }

    private void SetLoading(int? count)
    {
        LoadingCount = count;
        LoadingRing.IsActive = count is not null;
        StatusChanged?.Invoke();
    }

    /// <summary>Shows the spinner only for loads that take noticeably long, so fast folders never flicker.</summary>
    private async void ShowSpinnerSoon(CancellationTokenSource cts)
    {
        try { await Task.Delay(SpinnerDelay, cts.Token); }
        catch (OperationCanceledException) { return; }
        // The delay can elapse while the UI thread is busy finishing the load; the load cancels cts when done.
        if (_loadCts == cts && !cts.IsCancellationRequested && LoadingCount is null) SetLoading(0);
    }

    private void ReportProgress(CancellationTokenSource cts, int count) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_loadCts == cts && !cts.IsCancellationRequested) SetLoading(count);
        });

    private void ShowReadError(FolderReadException ex)
    {
        var name = PathSegments.Split(ex.Path).LastOrDefault().Name ?? ex.Path;
        var (title, message) = ex.Error switch
        {
            FolderError.AccessDenied => ("Access denied", $"You don't have permission to open \"{name}\"."),
            FolderError.NotFound => ("Folder not found", $"Tandem can't find \"{ex.Path}\". Check the spelling and try again."),
            FolderError.DriveNotReady => ("Drive not ready", $"\"{ex.Path}\" isn't available. Insert the disk or check the connection."),
            FolderError.NotAFolder => ("Not a folder", $"\"{ex.Path}\" is a file, not a folder."),
            _ => ("Can't open this folder", ex.Message),
        };
        ShowMessage(InfoBarSeverity.Error, title, message);
    }

    private void ShowMessage(InfoBarSeverity severity, string title, string message)
    {
        ErrorBar.Severity = severity;
        ErrorBar.Title = title;
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }

    // ---------------------------------------------------------------- event handlers

    private void OnBackClick(object sender, RoutedEventArgs e) => _ = GoBackAsync();
    private void OnForwardClick(object sender, RoutedEventArgs e) => _ = GoForwardAsync();
    private void OnUpClick(object sender, RoutedEventArgs e) => _ = GoUpAsync();
    private void OnRefreshClick(object sender, RoutedEventArgs e) => _ = RefreshAsync();


    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsXButton1Pressed) { _ = GoBackAsync(); e.Handled = true; }
        else if (props.IsXButton2Pressed) { _ = GoForwardAsync(); e.Handled = true; }
    }

    private void OnBreadcrumbClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Item is BreadcrumbItem crumb && !Locations.AreSame(crumb.Location, Location))
            _ = GoAsync(crumb.Location, NavigationKind.New, ChildToSelect(crumb.Location));
    }

    /// <summary>A click on the empty part of the address bar (not on a crumb) switches to typing.</summary>
    private void OnAddressTapped(object sender, TappedRoutedEventArgs e)
    {
        // A crumb (or anything inside it) has our BreadcrumbItem as DataContext. (Checking for
        // BreadcrumbBarItem doesn't work under NativeAOT, where it arrives as a base type.)
        for (var node = e.OriginalSource as DependencyObject; node is not null && node != BreadcrumbHost; node = VisualTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { DataContext: BreadcrumbItem }) return;
        }
        EditAddress();
    }

    private async void OnAddressTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.ProgrammaticChange) SelectWholeAddressSoon();
            return;
        }
        _addressUntouched = false;
        var version = ++_suggestVersion;
        var text = sender.Text;
        var baseFolder = IsHome ? null : Location;
        var options = AppSettingsService.ReadOptions();
        var suggestions = await Task.Run(() => SuggestFolders(text, baseFolder, options));
        if (version == _suggestVersion && AddressBox.Visibility == Visibility.Visible)
            sender.ItemsSource = suggestions;
    }

    private async void OnAddressSubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var text = args.ChosenSuggestion as string ?? args.QueryText;
        var session = _addressSession;
        sender.IsSuggestionListOpen = false;

        // Keep focus in the editor while navigating, then hand it to the file list.
        await OpenTypedAsync(text);

        // This continuation runs a moment after the navigation shows. If the user has already
        // opened the editor again (Ctrl+L right away), leave that new session alone.
        if (session != _addressSession) return;
        FocusContent();
        CloseAddressEditor();
    }

    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        CloseAddressEditor();
        if (!IsHome) Files.FocusList();
        e.Handled = true;
    }

    /// <summary>Selects the whole path once the inner text box really has focus (bubbles up from it).</summary>
    private void OnAddressGotFocus(object sender, RoutedEventArgs e)
    {
        if (_addressTextBox is null)
        {
            // The AutoSuggestBox's inner TextBox (template part "TextBox") only exists once the box
            // has been shown. NativeAOT note: it arrives typed as a plain Control, so `is TextBox`
            // fails; find it by name and cast through the WinRT interface instead.
            if (e.OriginalSource is not FrameworkElement { Name: "TextBox" } part) return;
            _addressTextBox = part.As<TextBox>();
            _addressTextBox.SelectionChanged += OnAddressSelectionChanged;
        }
        if (_addressUntouched) _addressTextBox.SelectAll(); // now, before any keystroke can arrive
        SelectWholeAddressSoon();                           // and again once WinUI has settled
    }

    private void SelectWholeAddressSoon() =>
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (_addressUntouched) _addressTextBox?.SelectAll();
        });

    /// <summary>
    /// AutoSuggestBox moves the caret to the end a frame or two after it gets focus, and the click
    /// that opened the editor can place the caret too. Until the user types, and only right after
    /// opening, any collapsed selection is turned back into "select all".
    /// </summary>
    private void OnAddressSelectionChanged(object sender, RoutedEventArgs e)
    {
        if (!_addressUntouched || Environment.TickCount64 - _addressOpenedAt > 500) return;
        // Re-select right away (not queued), so a fast first keystroke can't slip in between.
        if (_addressTextBox is { } box && box.SelectionLength != box.Text.Length)
            box.SelectAll();
    }

    private void OnAddressLostFocus(object sender, RoutedEventArgs e)
    {
        // Clicking a suggestion moves focus into the popup; keep the editor open for that.
        if (AddressBox.IsSuggestionListOpen) return;

        // Right after the editor opens, WinUI sometimes hands focus back to the element that had
        // it before (seen when that was the empty-folder area). That is not the user leaving the
        // editor, so take focus back instead of closing.
        if (_addressUntouched && Environment.TickCount64 - _addressOpenedAt < 400)
        {
            var session = _addressSession;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (session == _addressSession && AddressBox.Visibility == Visibility.Visible)
                    AddressBox.Focus(FocusState.Programmatic);
            });
            return;
        }

        CloseAddressEditor();
    }

    private void CloseAddressEditor()
    {
        _suggestVersion++;
        AddressBox.ItemsSource = null;
        AddressBox.Visibility = Visibility.Collapsed;
        BreadcrumbHost.Visibility = Visibility.Visible;
    }

    /// <summary>Up to 12 subfolders matching what was typed so far ("C:\Us" → "C:\Users").</summary>
    private static List<string> SuggestFolders(string text, string? baseFolder, ReadOptions options)
    {
        try
        {
            var typed = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
            if (typed.Length == 0) return [];
            if (!Path.IsPathFullyQualified(typed) && !typed.StartsWith(@"\\", StringComparison.Ordinal))
            {
                if (baseFolder is null) return [];
                typed = Path.Combine(baseFolder, typed);
            }

            var endsWithSeparator = typed.EndsWith('\\') || typed.EndsWith('/');
            var folder = endsWithSeparator ? typed : Path.GetDirectoryName(typed);
            var prefix = endsWithSeparator ? "" : Path.GetFileName(typed);
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return [];

            var enumOptions = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = 0 };
            return new DirectoryInfo(folder).EnumerateDirectories(prefix + "*", enumOptions)
                .Where(d => DirectoryReader.IsVisible(d.Attributes, options))
                .Select(d => d.FullName)
                .Take(12)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            return [];
        }
    }

}
