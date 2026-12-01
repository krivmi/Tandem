using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tandem.Core.Navigation;
using Tandem.Core.Session;
using Tandem.Services;
using Tandem.Views;
using Windows.System;

namespace Tandem;

/// <summary>One or two tabbed panes side by side, which one is active, and the keyboard shortcuts.</summary>
public sealed partial class MainWindow
{
    private readonly List<TabbedPane> _panes = [];
    private TabbedPane? _activePane;
    private double _leftFraction = 0.5;

    private TabbedPane ActivePane => _activePane ?? _panes[0];

    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _locationCheckTimer;

    /// <summary>
    /// Keeps panes from showing folders that no longer exist: all opened tabs are checked right
    /// after any Tandem operation (e.g. deleting a parent folder in the other pane), and the
    /// visible tabs every two seconds (changes made in Explorer, a removed USB drive).
    /// </summary>
    private void StartLocationChecks()
    {
        Shell.Operations.FileOperations.Completed += () => DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var view in _panes.SelectMany(p => p.LoadedViews).ToList()) _ = view.CheckLocationAsync();
        });

        _locationCheckTimer = DispatcherQueue.CreateTimer();
        _locationCheckTimer.Interval = TimeSpan.FromSeconds(2);
        _locationCheckTimer.Tick += (_, _) =>
        {
            foreach (var pane in _panes.ToList()) _ = pane.ActiveView.CheckLocationAsync();
            // Cheap (no disk access): catches drives that come and go without a device message,
            // such as network drives mapped from the command line.
            DriveService.Instance.RefreshIfChanged();
        };
        _locationCheckTimer.Start();
    }

    private PaneView ActiveView => ActivePane.ActiveView;

    private bool IsDualPane => _panes.Count == 2;

    // ---------------------------------------------------------------- panes

    private TabbedPane AddPane(PaneSession session)
    {
        var pane = new TabbedPane(session);
        pane.Activated += SetActivePane;
        pane.ActiveLocationChanged += () =>
        {
            if (pane != ActivePane) return;
            SyncSidebarSelection();
            UpdateStatus();
        };
        pane.ActiveStatusChanged += () =>
        {
            if (pane == ActivePane) UpdateStatus();
        };
        pane.SessionChanged += ScheduleSessionSave;
        pane.LastTabCloseRequested += p =>
        {
            if (IsDualPane) ClosePane(p);
        };
        pane.SwitchPaneRequested = SwitchPane;
        pane.HasOtherPane = () => IsDualPane;
        pane.TransferRequested += (view, paths, move) => _ = TransferToOtherPaneAsync(pane, view, paths, move);

        _panes.Add(pane);
        PanesHost.Children.Add(pane);
        LayoutPanes();
        return pane;
    }

    /// <summary>Ctrl+\ or the title-bar button. The new pane opens where the active pane is.</summary>
    private void ToggleDualPane()
    {
        if (IsDualPane)
        {
            ClosePane(_panes[1]);
        }
        else
        {
            var pane = AddPane(new PaneSession { Tabs = [ActiveView.Location] });
            SetActivePane(pane);
            // After the click (or key press) has been fully handled, or WinUI may keep focus where it was.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, pane.FocusContent);
        }
        ScheduleSessionSave();
    }

    private void ClosePane(TabbedPane pane)
    {
        pane.CloseAll();
        PanesHost.Children.Remove(pane);
        _panes.Remove(pane);
        if (_activePane == pane) _activePane = null;
        LayoutPanes();
        SetActivePane(_panes[0]);
        ActivePane.FocusContent();
        ScheduleSessionSave();
    }

    private void SetActivePane(TabbedPane pane)
    {
        var changed = _activePane != pane;
        _activePane = pane;
        foreach (var p in _panes) p.SetHighlight(IsDualPane && p == pane);
        if (!changed) return;

        SyncSidebarSelection();
        UpdateStatus();
        ScheduleSessionSave();
    }

    /// <summary>Tab in a file list: move to the other pane. Returns false in single-pane mode.</summary>
    private bool SwitchPane()
    {
        if (!IsDualPane) return false;
        var other = _panes[0] == ActivePane ? _panes[1] : _panes[0];
        SetActivePane(other);
        other.FocusContent();
        return true;
    }

    /// <summary>Puts panes in their columns and sizes them; the divider shows only with two panes.</summary>
    private void LayoutPanes()
    {
        for (var i = 0; i < _panes.Count; i++) Grid.SetColumn(_panes[i], i * 2);

        if (IsDualPane)
        {
            LeftColumn.Width = new GridLength(_leftFraction, GridUnitType.Star);
            DividerColumn.Width = new GridLength(8);
            RightColumn.Width = new GridLength(1 - _leftFraction, GridUnitType.Star);
            PaneDivider.Visibility = Visibility.Visible;
        }
        else
        {
            LeftColumn.Width = new GridLength(1, GridUnitType.Star);
            DividerColumn.Width = new GridLength(0);
            RightColumn.Width = new GridLength(0);
            PaneDivider.Visibility = Visibility.Collapsed;
        }

        DualPaneToggle.IsChecked = IsDualPane;
        foreach (var p in _panes) p.SetHighlight(IsDualPane && p == _activePane);
    }

    private void OnPaneDividerDragged(double delta)
    {
        var total = PanesHost.ActualWidth - 8;
        if (total <= 0) return;
        var leftWidth = LeftColumn.ActualWidth + delta;
        _leftFraction = Math.Clamp(leftWidth / total, 0.15, 0.85);
        LayoutPanes();
        ScheduleSessionSave();
    }

    private void OnDualPaneToggleClick(object sender, RoutedEventArgs e) => ToggleDualPane();

    /// <summary>
    /// F5 / F6 (Total Commander style): copy or move the selection into the other pane's folder,
    /// after a quick confirmation. In single-pane mode F5 refreshes, as in Explorer.
    /// </summary>
    private async Task TransferToOtherPaneAsync(TabbedPane from, PaneView source, IReadOnlyList<string> paths, bool move)
    {
        if (!IsDualPane)
        {
            if (!move) await source.RefreshAsync();
            return;
        }
        if (paths.Count == 0) return;

        var target = (_panes[0] == from ? _panes[1] : _panes[0]).ActiveView;
        if (target.IsHome)
        {
            source.ShowInfo("Nowhere to copy to", "Open a folder in the other pane first.");
            return;
        }

        var verb = move ? "Move" : "Copy";
        var what = paths.Count == 1 ? $"\"{Path.GetFileName(paths[0].TrimEnd('\\'))}\"" : $"{paths.Count} items";
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = $"{verb} {what}?",
            Content = $"To: {target.Location}",
            PrimaryButtonText = verb,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        var confirmed = await dialog.ShowAsync() == ContentDialogResult.Primary;
        source.FocusContent();
        if (confirmed) await target.TransferIntoAsync(paths, move);
    }

    // ---------------------------------------------------------------- keyboard shortcuts

    /// <summary>
    /// All shortcuts live here and act on the active pane's active tab, so two panes (and hidden
    /// background tabs) never compete for the same key.
    /// </summary>
    private void RegisterShortcuts()
    {
        Add(VirtualKey.T, VirtualKeyModifiers.Control, () => ActivePane.NewTab(Locations.Home));
        Add((VirtualKey)188, VirtualKeyModifiers.Control, OpenSettings); // Ctrl+, (comma)
        Add(VirtualKey.W, VirtualKeyModifiers.Control, () => ActivePane.CloseActiveTab());
        Add(VirtualKey.F4, VirtualKeyModifiers.Control, () => ActivePane.CloseActiveTab());
        Add(VirtualKey.T, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => ActivePane.ReopenClosedTab());
        Add(VirtualKey.Tab, VirtualKeyModifiers.Control, () => ActivePane.NextTab(backwards: false));
        Add(VirtualKey.Tab, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => ActivePane.NextTab(backwards: true));

        // Ctrl+\ : the backslash key is OEM_5 on US layouts and OEM_102 (next to left Shift) on UK/European ones.
        Add((VirtualKey)220, VirtualKeyModifiers.Control, ToggleDualPane);
        Add((VirtualKey)226, VirtualKeyModifiers.Control, ToggleDualPane);

        Add(VirtualKey.Left, VirtualKeyModifiers.Menu, () => _ = ActiveView.GoBackAsync());
        Add(VirtualKey.Right, VirtualKeyModifiers.Menu, () => _ = ActiveView.GoForwardAsync());
        Add(VirtualKey.Up, VirtualKeyModifiers.Menu, () => _ = ActiveView.GoUpAsync());
        Add(VirtualKey.R, VirtualKeyModifiers.Control, () => _ = ActiveView.RefreshAsync());
        Add(VirtualKey.L, VirtualKeyModifiers.Control, () => ActiveView.EditAddress());
        Add(VirtualKey.D, VirtualKeyModifiers.Menu, () => ActiveView.EditAddress());
        Add(VirtualKey.F, VirtualKeyModifiers.Control, () => ActiveView.ShowFilter());
        Add(VirtualKey.F4, VirtualKeyModifiers.None, () => ActiveView.EditAddress());
        Add(VirtualKey.E, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => ActiveView.OpenInExplorer());
        Add(VirtualKey.F1, VirtualKeyModifiers.None, ShowShortcuts);
        Add(VirtualKey.P, VirtualKeyModifiers.Menu, () => AppSettingsService.Store.Update(s => s.PreviewPane = !s.PreviewPane));

        void Add(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, e) =>
            {
                e.Handled = true;
                action();
            };
            Root.KeyboardAccelerators.Add(accelerator);
        }

        // Shortcuts are documented in tooltips; don't let WinUI add its own hint to the root.
        Root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }
}
