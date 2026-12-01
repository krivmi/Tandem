using Tandem.Shell.Interop;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;

namespace Tandem.Shell.Icons;

/// <summary>
/// Thumbnails exactly as Explorer shows them (photos, videos, PDFs, Office files, ...), falling
/// back to a large icon for files without one. Slow for some files, so call it on a background
/// STA thread (see <see cref="ThumbnailWorkers"/>).
/// </summary>
public static unsafe class Thumbnails
{
    private const uint SIIGBF_RESIZETOFIT = 0x0;
    private const uint SIIGBF_ICONONLY = 0x4;

    public static IconPixels? Get(string path, int sizePixels) => Get(path, sizePixels, SIIGBF_RESIZETOFIT);

    /// <summary>The item's icon (never a content thumbnail), at any size: drives, folders with custom icons, ...</summary>
    public static IconPixels? GetIcon(string path, int sizePixels) => Get(path, sizePixels, SIIGBF_ICONONLY);

    private static IconPixels? Get(string path, int sizePixels, uint flags)
    {
        IShellItemImageFactory factory;
        try
        {
            factory = ShellCom.CreateImageFactory(path);
        }
        catch (Exception ex)
        {
            Tandem.Core.Diagnostics.Log.Debug($"No image factory for {path}: {ex.Message}");
            return null; // file vanished or isn't reachable
        }

        // E_PENDING: Windows is still extracting the image into its cache (common for the first
        // request of a drive or custom folder icon); it is ready a moment later.
        const int E_PENDING = unchecked((int)0x8000000A);
        var hr = factory.GetImage(new NativeSize(sizePixels, sizePixels), flags, out var hbitmap);
        for (var attempt = 0; hr == E_PENDING && attempt < 10; attempt++)
        {
            Thread.Sleep(50);
            hr = factory.GetImage(new NativeSize(sizePixels, sizePixels), flags, out hbitmap);
        }
        if (hr < 0 || hbitmap == 0)
        {
            Tandem.Core.Diagnostics.Log.Debug($"No image for {path} (flags {flags}): 0x{hr:X8}");
            return null;
        }

        var bitmap = new HBITMAP(hbitmap);
        try
        {
            BITMAP bm;
            if (PInvoke.GetObject((HGDIOBJ)hbitmap, sizeof(BITMAP), &bm) == 0) return null;
            var w = bm.bmWidth;
            var h = Math.Abs(bm.bmHeight);
            var pixels = ReadBits(bitmap, w, h);
            if (pixels is null) return null;

            // The shell's bitmaps are already premultiplied. Opaque thumbnails (JPEG photos)
            // sometimes come with alpha = 0 everywhere: treat those as fully opaque.
            var anyAlpha = false;
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0) { anyAlpha = true; break; }
            }
            if (!anyAlpha)
            {
                for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            }

            return new IconPixels(w, h, pixels);
        }
        finally
        {
            PInvoke.DeleteObject((HGDIOBJ)hbitmap);
        }
    }

    private static byte[]? ReadBits(HBITMAP bitmap, int w, int h)
    {
        var bmi = default(BITMAPINFO);
        bmi.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        bmi.bmiHeader.biWidth = w;
        bmi.bmiHeader.biHeight = -h; // top-down
        bmi.bmiHeader.biPlanes = 1;
        bmi.bmiHeader.biBitCount = 32;
        bmi.bmiHeader.biCompression = 0; // BI_RGB

        var pixels = new byte[w * h * 4];
        var dc = PInvoke.CreateCompatibleDC(HDC.Null);
        try
        {
            fixed (byte* p = pixels)
                return PInvoke.GetDIBits(dc, bitmap, 0, (uint)h, p, &bmi, DIB_USAGE.DIB_RGB_COLORS) == 0 ? null : pixels;
        }
        finally
        {
            PInvoke.DeleteDC(dc);
        }
    }
}

/// <summary>
/// A few background STA threads for thumbnails. Newest requests run first (the rows just
/// scrolled into view), and a generation number drops work for folders the user has left.
/// </summary>
public static class ThumbnailWorkers
{
    private static readonly Stack<Action> Work = new();
    private static readonly SemaphoreSlim Signal = new(0);
    private static readonly Lock Gate = new();

    static ThumbnailWorkers()
    {
        for (var i = 0; i < 3; i++)
        {
            var thread = new Thread(Run) { IsBackground = true, Name = $"Tandem thumbnails {i + 1}" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    public static Task<IconPixels?> GetAsync(string path, int sizePixels, Func<bool> stillWanted)
    {
        var tcs = new TaskCompletionSource<IconPixels?>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Gate)
        {
            Work.Push(() =>
            {
                try { tcs.SetResult(stillWanted() ? Thumbnails.Get(path, sizePixels) : null); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
        }
        Signal.Release();
        return tcs.Task;
    }

    /// <summary>Runs other shell queries (e.g. a folder's sync state) on the same STA threads, newest first.</summary>
    public static Task<T> RunAsync<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Gate)
        {
            Work.Push(() =>
            {
                try { tcs.SetResult(work()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
        }
        Signal.Release();
        return tcs.Task;
    }

    private static void Run()
    {
        while (true)
        {
            Signal.Wait();
            Action? work;
            lock (Gate) Work.TryPop(out work);
            try { work?.Invoke(); }
            catch { /* reported through the task */ }
        }
    }
}
