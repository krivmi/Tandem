using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Tandem.Core;
using Tandem.Core.Navigation;
using Tandem.Core.Session;
using Windows.Graphics;

namespace Tandem;

/// <summary>
/// Saves panes, tabs and window placement shortly after every change (so even a crash loses
/// almost nothing) and restores them at startup.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(1);

    private DispatcherQueueTimer? _saveTimer;
    private bool _restoring;
    private bool _sessionWasFresh;
    private WindowPlacement? _normalPlacement;

    /// <summary>
    /// Opens a folder given on the command line. On a first run it becomes the starting tab;
    /// otherwise it opens in a new tab next to the restored ones.
    /// </summary>
    public void OpenLocation(string location)
    {
        if (_sessionWasFresh && ActivePane.TabCount == 1 && ActiveView.IsHome && !ActiveView.CanGoBack)
            _ = OpenAndFocus(ActiveView, location);
        else
            ActivePane.NewTab(location);
    }

    private async Task OpenAndFocus(Views.PaneView view, string location)
    {
        if (await view.OpenAsync(location))
        {
            // The sidebar grabs focus while the window first activates; take it back afterwards.
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, view.FocusContent);
        }
    }

    private void RestoreSession()
    {
        _restoring = true;
        var state = SessionStore.Load(AppPaths.SessionFile);
        _sessionWasFresh = state is null;
        state ??= new SessionState().Sanitize();
        if (Services.AppSettingsService.Current.Startup == StartupMode.Home)
        {
            // Settings: start on Home. Keep the window where it was, but not the tabs.
            state.Panes = [new PaneSession()];
            state.DualPane = false;
            state.ActivePane = 0;
        }

        _leftFraction = state.LeftPaneFraction;
        foreach (var pane in state.Panes) AddPane(pane);
        SetActivePane(_panes[state.ActivePane]);
        RestorePlacement(state.Window);

        _restoring = false;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, ActivePane.FocusContent);
    }

    private void RestorePlacement(WindowPlacement? placement)
    {
        if (placement is null)
        {
            SizeAndCenter();
            return;
        }

        // Only if the window would land on a screen that still exists (monitors get unplugged).
        var rect = new RectInt32(placement.X, placement.Y, placement.Width, placement.Height);
        if (DisplayArea.GetFromRect(rect, DisplayAreaFallback.None) is null)
        {
            SizeAndCenter();
            return;
        }

        AppWindow.MoveAndResize(rect);
        _normalPlacement = placement with { Maximized = false };
        if (placement.Maximized && AppWindow.Presenter is { Kind: AppWindowPresenterKind.Overlapped } presenter)
            WinRT.CastExtensions.As<OverlappedPresenter>(presenter).Maximize();
    }

    /// <summary>Remembers the normal (not maximized) size and position as the user moves the window.</summary>
    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        // This is called from native windowing code: an exception escaping here kills the
        // process instantly (no chance for the app's global handler), so never let one out.
        try
        {
            if (args.DidSizeChange || args.DidPositionChange || args.DidPresenterChange)
            {
                if (WindowState(sender) == OverlappedPresenterState.Restored)
                    _normalPlacement = new WindowPlacement(sender.Position.X, sender.Position.Y, sender.Size.Width, sender.Size.Height, false);
                ScheduleSessionSave();
            }
            if (args.DidSizeChange) UpdateCaptionButtonsInset();
        }
        catch (Exception ex)
        {
            Core.Diagnostics.Log.Error("Window change handler failed", ex);
        }
    }

    /// <summary>
    /// Minimized / maximized / restored. NativeAOT note: the presenter can arrive typed as its base
    /// class, so check its kind and convert with As&lt;T&gt;() instead of using "is OverlappedPresenter".
    /// </summary>
    private static OverlappedPresenterState? WindowState(AppWindow window) =>
        window.Presenter is { Kind: AppWindowPresenterKind.Overlapped } presenter
            ? WinRT.CastExtensions.As<OverlappedPresenter>(presenter).State
            : null;

    private void ScheduleSessionSave()
    {
        if (_restoring) return;
        if (_saveTimer is null)
        {
            _saveTimer = DispatcherQueue.CreateTimer();
            _saveTimer.IsRepeating = false;
            _saveTimer.Tick += (_, _) => SaveSessionNow();
        }
        _saveTimer.Interval = SaveDelay;
        _saveTimer.Start();
    }

    private void SaveSessionNow()
    {
        _saveTimer?.Stop();
        if (_panes.Count == 0) return;

        var maximized = WindowState(AppWindow) == OverlappedPresenterState.Maximized;
        var state = new SessionState
        {
            DualPane = IsDualPane,
            ActivePane = Math.Max(0, _panes.IndexOf(ActivePane)),
            LeftPaneFraction = _leftFraction,
            Panes = _panes.Select(p => p.ToSession()).ToList(),
            Window = _normalPlacement is null ? null : _normalPlacement with { Maximized = maximized },
        };
        SessionStore.Save(AppPaths.SessionFile, state);
    }
}
