using Microsoft.UI.Xaml;
using Tandem.Core.Session;
using Tandem.Services;

namespace Tandem.Views;

/// <summary>The preview pane on the right of the file list (Alt+P, or the toolbar button).</summary>
public sealed partial class PaneView
{
    private const double MinPreviewWidth = 200;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _previewWidthSaveTimer;
    private bool _previewShown;

    private void InitializePreview()
    {
        PreviewSplitter.HorizontalAlignment = HorizontalAlignment.Left;
        PreviewSplitter.Margin = new Thickness(-5, 0, 0, 0);
        PreviewSplitter.Dragged += OnPreviewSplitterDragged;
        PreviewButton.Click += (_, _) => AppSettingsService.Store.Update(s => s.PreviewPane = !s.PreviewPane);
        Files.SelectionChanged += UpdatePreview;
        Loaded += (_, _) =>
        {
            AppSettingsService.Store.Changed += ApplyPreview;
            ApplyPreview();
        };
        Unloaded += (_, _) => AppSettingsService.Store.Changed -= ApplyPreview;
    }

    /// <summary>Shows or hides the preview pane per the setting (never on the Home page).</summary>
    private void ApplyPreview()
    {
        var settings = AppSettingsService.Current;
        var show = settings.PreviewPane && _contents is not null; // a folder is shown (Location updates after loading)
        PreviewButton.IsChecked = settings.PreviewPane;
        PreviewColumn.Width = new GridLength(show ? settings.PreviewWidth : 0);
        Preview.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PreviewSplitter.Visibility = Preview.Visibility;
        var wasShown = _previewShown;
        _previewShown = show;
        if (show && !wasShown) UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (!_previewShown || _contents is null) return;
        var selected = Files.SelectedItems;
        Preview.Show(selected.Count == 1 ? selected[0] : null, selected.Count);
    }

    private void OnPreviewSplitterDragged(double delta)
    {
        // The splitter sits on the preview's left edge: dragging left makes the preview wider.
        var max = Math.Max(MinPreviewWidth, ActualWidth - 320);
        var width = Math.Clamp(PreviewColumn.ActualWidth - delta, MinPreviewWidth, max);
        PreviewColumn.Width = new GridLength(width);
        if (_previewWidthSaveTimer is null)
        {
            _previewWidthSaveTimer = DispatcherQueue.CreateTimer();
            _previewWidthSaveTimer.Interval = TimeSpan.FromMilliseconds(500);
            _previewWidthSaveTimer.IsRepeating = false;
            _previewWidthSaveTimer.Tick += (_, _) => AppSettingsService.Store.Update(s => s.PreviewWidth = PreviewColumn.ActualWidth);
        }
        _previewWidthSaveTimer.Start();
    }
}
