using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tandem.Core.Diagnostics;
using Tandem.Core.Formatting;
using Tandem.Models;
using Tandem.Services;
using Tandem.Shell.Icons;
using Tandem.Shell.Preview;

namespace Tandem.Views;

/// <summary>The preview pane for the selected item. Loads lazily, a moment after the selection settles.</summary>
public sealed partial class PreviewView : UserControl
{
    private const long MaxTextBytes = 256 * 1024;

    private static readonly HashSet<string> PictureTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".bmp", ".ico", ".tif", ".tiff", ".webp", ".heic",
    };

    private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".markdown", ".log", ".csv", ".tsv", ".json", ".jsonc", ".xml", ".xaml", ".yml", ".yaml", ".toml",
        ".ini", ".cfg", ".conf", ".config", ".props", ".targets", ".csproj", ".vbproj", ".fsproj", ".sln", ".slnx",
        ".cs", ".vb", ".fs", ".c", ".h", ".cpp", ".hpp", ".cc", ".java", ".kt", ".go", ".rs", ".py", ".rb", ".php",
        ".js", ".mjs", ".cjs", ".ts", ".tsx", ".jsx", ".css", ".scss", ".less", ".sql", ".ps1", ".psm1", ".psd1",
        ".bat", ".cmd", ".sh", ".bash", ".zsh", ".gitignore", ".gitattributes", ".editorconfig", ".env", ".gradle",
        ".swift", ".lua", ".pl", ".r", ".tex", ".srt", ".vtt", ".reg", ".nfo", ".diff", ".patch", ".dockerfile",
    };

    /// <summary>True while something drawn in XAML (Settings, a dialog) covers the panes: handler windows hide.</summary>
    public static bool Suppressed { get; private set; }

    private static event Action? SuppressedChanged;

    public static void SetSuppressed(bool suppressed)
    {
        if (Suppressed == suppressed) return;
        Suppressed = suppressed;
        SuppressedChanged?.Invoke();
    }

    private readonly DispatcherQueueTimer _debounce;
    private PreviewHandlerHost? _host;
    private bool _handlerMode;
    private int _version;
    private FileItem? _item;
    private int _selectedCount;

    public PreviewView()
    {
        InitializeComponent();
        _debounce = DispatcherQueue.CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(150);
        _debounce.IsRepeating = false;
        _debounce.Tick += (_, _) => _ = LoadAsync();

        Loaded += (_, _) =>
        {
            SuppressedChanged += UpdatePlacement;
            LayoutUpdated += OnLayoutUpdated;
        };
        Unloaded += (_, _) =>
        {
            SuppressedChanged -= UpdatePlacement;
            LayoutUpdated -= OnLayoutUpdated;
            _host?.Place(0, 0, 1, 1, visible: false);
        };
    }

    /// <summary>Shows <paramref name="item"/> (null: nothing, or "<paramref name="selectedCount"/> items selected").</summary>
    public void Show(FileItem? item, int selectedCount)
    {
        if (ReferenceEquals(item, _item) && item is not null) return;
        _item = item;
        _selectedCount = selectedCount;
        _debounce.Stop();
        _debounce.Start();
    }

    /// <summary>Releases the preview handler and its window (the tab is closing).</summary>
    public void Close()
    {
        _version++;
        _host?.Dispose();
        _host = null;
    }

    private async Task LoadAsync()
    {
        var version = ++_version;
        var item = _item;
        Reset();

        if (item is null)
        {
            Placeholder.Text = _selectedCount > 1 ? $"{_selectedCount:N0} items selected" : "Select a file to preview.";
            Placeholder.Visibility = Visibility.Visible;
            return;
        }

        NameText.Text = item.Name;
        DetailsText.Text = Describe(item);
        var path = item.FullPath;
        var extension = Path.GetExtension(path);
        Busy.IsActive = true;
        try
        {
            if (item.IsDirectory)
            {
                await ShowIconAsync(path, version);
                var count = await Task.Run(() => CountItems(path));
                if (version == _version && count is { } n)
                    DetailsText.Text = $"Folder  ·  {(n > 10_000 ? "more than 10,000" : n.ToString("N0"))} {(n == 1 ? "item" : "items")}  ·  {item.DateText}";
                return;
            }
            if (PictureTypes.Contains(extension) && await ShowPictureAsync(path, version)) return;
            if (extension.Equals(".svg", StringComparison.OrdinalIgnoreCase) && ShowSvg(path)) return;
            if (extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) && await ShowPdfAsync(path, version)) return;
            if (TextTypes.Contains(extension) && await ShowTextAsync(path, version)) return;
            if (PreviewHandlerHost.FindHandler(path) is { } clsid)
            {
                // A type with a preview handler is never shown as raw text, even if the handler fails.
                if (!ShowWithHandler(path, clsid)) await ShowIconAsync(path, version);
                return;
            }
            if (await LooksLikeTextAsync(path) && await ShowTextAsync(path, version)) return;
            await ShowIconAsync(path, version);
        }
        catch (Exception ex)
        {
            Log.Debug($"Preview of {path} failed: {ex.Message}");
            if (version == _version) await ShowIconAsync(path, version);
        }
        finally
        {
            if (version == _version) Busy.IsActive = false;
        }
    }

    private void Reset()
    {
        _host?.Unload();
        _handlerMode = false;
        UpdatePlacement();
        Placeholder.Visibility = Visibility.Collapsed;
        PictureView.Visibility = Visibility.Collapsed;
        PictureView.Source = null;
        TextView.Visibility = Visibility.Collapsed;
        TextView.Text = "";
        BigIcon.Visibility = Visibility.Collapsed;
        BigIcon.Source = null;
        PdfView.Visibility = Visibility.Collapsed;
        PdfPages.Children.Clear();
        NameText.Text = "";
        DetailsText.Text = "";
    }

    private static string Describe(FileItem item) =>
        item.IsDirectory
            ? $"Folder  ·  {item.DateText}"
            : string.Join("  ·  ", new[] { item.TypeText, SizeFormatter.Format(item.Entry.Size), item.DateText }.Where(s => s.Length > 0));

    private static int? CountItems(string folder)
    {
        try { return Directory.EnumerateFileSystemEntries(folder).Take(10_001).Count(); }
        catch (Exception) { return null; }
    }

    // ---------------------------------------------------------------- pictures and text

    private async Task<bool> ShowPictureAsync(string path, int version)
    {
        var bytes = await Task.Run(() => File.ReadAllBytes(path));
        if (version != _version) return true;
        var bitmap = new BitmapImage();
        // Decode no bigger than the pane needs (a 50 MP photo would otherwise take 200 MB).
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        bitmap.DecodePixelWidth = (int)Math.Clamp(ActualWidth * scale, 200, 2400);
        using var stream = new MemoryStream(bytes);
        await bitmap.SetSourceAsync(stream.AsRandomAccessStream());
        if (version != _version) return true;
        PictureView.Source = bitmap;
        PictureView.Visibility = Visibility.Visible;
        if (bitmap.PixelWidth > 0 && _item is { } item)
            DetailsText.Text = $"{Describe(item)}  ·  {bitmap.PixelWidth:N0} × {bitmap.PixelHeight:N0}";
        return true;
    }

    private const int MaxPdfPages = 20;

    /// <summary>Renders the first pages with Windows.Data.Pdf (no Adobe or Edge needed). False if it can't.</summary>
    private async Task<bool> ShowPdfAsync(string path, int version)
    {
        Windows.Data.Pdf.PdfDocument document;
        try
        {
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            document = await Windows.Data.Pdf.PdfDocument.LoadFromFileAsync(file);
        }
        catch (Exception ex)
        {
            Log.Debug($"Preview: can't open PDF {path}: {ex.Message}"); // e.g. password-protected
            return false;
        }
        if (version != _version) return true;

        if (_item is { } item) DetailsText.Text = $"{Describe(item)}  ·  {document.PageCount:N0} {(document.PageCount == 1 ? "page" : "pages")}";
        PdfView.Visibility = Visibility.Visible;
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var width = (uint)Math.Clamp((ActualWidth - 40) * scale, 200, 2400);
        for (uint i = 0; i < Math.Min(document.PageCount, MaxPdfPages); i++)
        {
            using var page = document.GetPage(i);
            using var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(stream, new Windows.Data.Pdf.PdfPageRenderOptions { DestinationWidth = width });
            if (version != _version) return true;
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (version != _version) return true;
            PdfPages.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
            if (i == 0) Busy.IsActive = false; // the first page is up; the rest follow
        }
        if (document.PageCount > MaxPdfPages)
            PdfPages.Children.Add(new TextBlock { Text = $"Only the first {MaxPdfPages} pages are shown.", Margin = new Thickness(0, 4, 0, 8) });
        return true;
    }

    private bool ShowSvg(string path)
    {
        PictureView.Source = new SvgImageSource(new Uri(path));
        PictureView.Visibility = Visibility.Visible;
        return true;
    }

    private async Task<bool> ShowTextAsync(string path, int version)
    {
        var (text, truncated) = await Task.Run(() => ReadText(path));
        if (version != _version) return true;
        TextView.Text = truncated ? text + "\n\n… (only the beginning is shown)" : text;
        TextView.Visibility = Visibility.Visible;
        return true;
    }

    private static (string Text, bool Truncated) ReadText(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var buffer = new byte[Math.Min(stream.Length, MaxTextBytes)];
        var read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        using var reader = new StreamReader(new MemoryStream(buffer, 0, read), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return (reader.ReadToEnd(), stream.Length > MaxTextBytes);
    }

    /// <summary>Unknown types: text if the start has no NUL bytes (binary files nearly always do).</summary>
    private static Task<bool> LooksLikeTextAsync(string path) => Task.Run(() =>
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0 || stream.Length > 8 * 1024 * 1024) return false;
            var buffer = new byte[4096];
            var read = stream.Read(buffer, 0, buffer.Length);
            var start = read >= 2 && ((buffer[0] == 0xFF && buffer[1] == 0xFE) || (buffer[0] == 0xFE && buffer[1] == 0xFF)) ? read : 0; // UTF-16 BOM: text
            return start > 0 || Array.IndexOf(buffer, (byte)0, 0, read) < 0;
        }
        catch (Exception)
        {
            return false;
        }
    });

    private async Task ShowIconAsync(string path, int version)
    {
        var scale = XamlRoot?.RasterizationScale ?? 1.0;
        var pixels = await ThumbnailWorkers.GetAsync(path, (int)(256 * scale), () => version == _version);
        if (version != _version || pixels is null) return;
        BigIcon.Source = IconCache.ToBitmap(pixels);
        BigIcon.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------- Windows preview handlers

    private bool ShowWithHandler(string path, Guid clsid)
    {
        _host ??= new PreviewHandlerHost(WindowHandle.Value);
        _handlerMode = true;
        UpdatePlacement(); // size the window before the handler draws into it
        // Some handlers take keyboard focus when they load; give it back to whatever had it.
        var focused = XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as Control : null;
        var loaded = _host.Load(path, clsid);
        if (!loaded) _handlerMode = false;
        UpdatePlacement();
        if (focused is not null) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => focused.Focus(FocusState.Programmatic));
        return loaded;
    }

    private void OnLayoutUpdated(object? sender, object e) => UpdatePlacement();

    /// <summary>Keeps the handler's window exactly over HandlerArea, and hidden whenever the pane isn't on screen.</summary>
    private void UpdatePlacement()
    {
        if (_host is null || XamlRoot is null) return;
        var visible = _handlerMode && !Suppressed && IsShown(this) && HandlerArea.ActualWidth > 0;
        if (!visible)
        {
            _host.Place(0, 0, 1, 1, visible: false);
            return;
        }
        var scale = XamlRoot.RasterizationScale;
        var bounds = HandlerArea.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, HandlerArea.ActualWidth, HandlerArea.ActualHeight));
        _host.Place((int)Math.Round(bounds.X * scale), (int)Math.Round(bounds.Y * scale),
            (int)Math.Round(bounds.Width * scale), (int)Math.Round(bounds.Height * scale), visible: true);
    }

    /// <summary>Whether this element and every parent are visible (a background tab's pane is collapsed).</summary>
    private static bool IsShown(DependencyObject element)
    {
        for (var e = element; e is not null; e = VisualTreeHelper.GetParent(e))
        {
            if (e is UIElement { Visibility: Visibility.Collapsed }) return false;
        }
        return true;
    }
}
