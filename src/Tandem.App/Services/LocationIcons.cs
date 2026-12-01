using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Media;
using Tandem.Shell.Icons;

namespace Tandem.Services;

/// <summary>
/// Windows' own icon for a drive or folder, as Explorer's navigation pane shows it: the drive with
/// the Windows logo, a USB stick, OneDrive's cloud, Synology Drive's logo (cloud folders set theirs
/// in desktop.ini). Cached per path; use on the UI thread.
/// </summary>
public static partial class LocationIcons
{
    private const int SizeDips = 16;
    private static readonly Dictionary<string, Task<ImageSource?>> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The icon at the sidebar's size for the window's display scale, or null if Windows has none.</summary>
    public static Task<ImageSource?> GetAsync(string path)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        var task = LoadAsync(path);
        Cache[path] = task;
        return task;
    }

    /// <summary>Forget cached icons (e.g. a USB stick with another label/icon took the same letter).</summary>
    public static void Forget(string path) => Cache.Remove(path);

    private static async Task<ImageSource?> LoadAsync(string path)
    {
        var pixels = Math.Max(SizeDips, (int)Math.Ceiling(SizeDips * GetDpiForWindow(WindowHandle.Value) / 96.0));
        try
        {
            var icon = await ThumbnailWorkers.RunAsync(() => Thumbnails.GetIcon(path, pixels));
            return icon is null ? null : IconCache.ToBitmap(icon);
        }
        catch (Exception ex)
        {
            Tandem.Core.Diagnostics.Log.Debug($"No icon for {path}: {ex.Message}");
            return null;
        }
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
