using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Tandem.Core.Diagnostics;
using Tandem.Models;
using Tandem.Shell;
using Tandem.Shell.Icons;

namespace Tandem.Services;

/// <summary>
/// Loads row icons in the background and shares one bitmap per file type.
/// Only rows that are actually on screen ask for icons. UI thread only.
/// </summary>
public sealed class IconCache
{
    private const int MaxPerFileIcons = 4000;

    private readonly DispatcherQueue _dispatcher;
    private readonly Dictionary<string, ImageSource?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<FileItem>> _waiting = new(StringComparer.OrdinalIgnoreCase);
    private int _perFileCount;
    private volatile int _generation;

    private IconCache(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

    public static IconCache Instance { get; private set; } = null!;

    public static void Initialize(DispatcherQueue dispatcher) => Instance = new IconCache(dispatcher);

    public void Request(FileItem item)
    {
        if (item.Icon is not null) return;

        var key = item.IconKey;
        if (_cache.TryGetValue(key, out var cached))
        {
            item.Icon = cached;
            return;
        }

        if (_waiting.TryGetValue(key, out var list))
        {
            list.Add(item);
            return;
        }

        _waiting[key] = [item];
        var entry = item.Entry;
        var perFile = IconExtractor.IsPerFileKey(key);
        var generation = _generation;

        _ = ShellThread.InvokeAsync(() =>
            // Skip work for a folder the user already left.
            perFile && generation != _generation
                ? null
                : IconExtractor.GetSmallIcon(entry.FullPath, entry.Extension, entry.IsDirectory, perFile))
            .ContinueWith(t => _dispatcher.TryEnqueue(() => Complete(key, perFile, t)), TaskScheduler.Default);
    }

    /// <summary>Called when leaving a folder: queued per-file icons (e.g. a folder full of .exe files) are dropped.</summary>
    public void CancelPending() => _generation++;

    private void Complete(string key, bool perFile, Task<IconPixels?> task)
    {
        if (!_waiting.Remove(key, out var items))
            return;

        if (task.IsFaulted)
            Log.Warn($"Icon for {key} failed: {task.Exception?.GetBaseException().Message}");

        var pixels = task.IsCompletedSuccessfully ? task.Result : null;
        var image = pixels is null ? null : ToBitmap(pixels);

        if (!perFile)
        {
            _cache[key] = image;
        }
        else if (image is not null)
        {
            if (_perFileCount >= MaxPerFileIcons)
            {
                // Simple bound: drop all per-file icons; shared type icons stay.
                foreach (var k in _cache.Keys.Where(IconExtractor.IsPerFileKey).ToList()) _cache.Remove(k);
                _perFileCount = 0;
            }
            _cache[key] = image;
            _perFileCount++;
        }

        foreach (var item in items)
        {
            if (item.IconKey == key) item.Icon = image;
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
