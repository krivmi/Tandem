using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tandem.Core.Diagnostics;
using Tandem.Models;
using Tandem.Shell.Icons;

namespace Tandem.Services;

/// <summary>
/// Thumbnails for the icon views. Only rows on screen ask for them; work for folders the user has
/// left is dropped; memory is bounded (least recently used thumbnails are forgotten). UI thread only.
/// </summary>
public sealed class ThumbnailCache
{
    private const int MaxEntries = 500;

    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<string, LinkedListNode<(string Key, ImageSource Image)>> _cache = [];
    private readonly LinkedList<(string Key, ImageSource Image)> _recent = new();
    private readonly Dictionary<string, List<FileItem>> _waiting = [];
    private volatile int _generation;

    private ThumbnailCache(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

    public static ThumbnailCache Instance { get; private set; } = null!;

    public static void Initialize(DispatcherQueue dispatcher) => Instance = new ThumbnailCache(dispatcher);

    /// <summary>Called when leaving a folder: queued thumbnails for it are skipped.</summary>
    public void CancelPending() => _generation++;

    public void Request(FileItem item, int sizePixels)
    {
        var key = $"{item.FullPath}|{sizePixels}|{item.Entry.LastWriteTimeUtc.Ticks}";
        if (item.ThumbnailKey == key && item.Thumbnail is not null) return;
        item.ThumbnailKey = key;

        if (_cache.TryGetValue(key, out var node))
        {
            _recent.Remove(node);
            _recent.AddFirst(node);
            item.Thumbnail = node.Value.Image;
            return;
        }

        if (_waiting.TryGetValue(key, out var list))
        {
            list.Add(item);
            return;
        }
        _waiting[key] = [item];

        var generation = _generation;
        var path = item.FullPath;
        _ = ThumbnailWorkers.GetAsync(path, sizePixels, () => generation == _generation)
            .ContinueWith(t => _dispatcher.TryEnqueue(() => Complete(key, t)), TaskScheduler.Default);
    }

    private void Complete(string key, Task<IconPixels?> task)
    {
        if (!_waiting.Remove(key, out var items)) return;
        if (task.IsFaulted) Log.Warn($"Thumbnail failed: {task.Exception?.GetBaseException().Message}");
        if (!task.IsCompletedSuccessfully || task.Result is not { } pixels) return;

        var image = ToBitmap(pixels);
        _cache[key] = _recent.AddFirst((key, image));
        while (_cache.Count > MaxEntries && _recent.Last is { } oldest)
        {
            _cache.Remove(oldest.Value.Key);
            _recent.RemoveLast();
        }

        foreach (var item in items)
        {
            if (item.ThumbnailKey == key) item.Thumbnail = image;
        }
    }

    internal static WriteableBitmap ToBitmap(IconPixels pixels)
    {
        var bitmap = new WriteableBitmap(pixels.Width, pixels.Height);
        using (var stream = bitmap.PixelBuffer.AsStream())
        {
            stream.Write(pixels.Bgra);
        }
        bitmap.Invalidate();
        return bitmap;
    }
}
