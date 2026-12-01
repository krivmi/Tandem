using Tandem.Shell.Interop;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Tandem.Shell.Icons;

/// <summary>Icon pixels as premultiplied BGRA, ready to copy into a WinUI WriteableBitmap.</summary>
public sealed record IconPixels(int Width, int Height, byte[] Bgra);

/// <summary>
/// Gets the same icons File Explorer shows, as raw pixels. Must run on <see cref="ShellThread"/>.
/// </summary>
public static class IconExtractor
{
    /// <summary>Extensions whose icon is stored in each file itself rather than shared per type.</summary>
    private static readonly HashSet<string> PerFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".ico", ".lnk", ".url", ".cur", ".ani", ".msc", ".appref-ms", ".scr", ".cpl",
    };

    /// <summary>
    /// Cache key: icons are shared per extension, except for files that carry their own icon and
    /// folders customised with desktop.ini (those have the ReadOnly or System attribute).
    /// </summary>
    public static string GetCacheKey(string path, string extension, bool isDirectory, FileAttributes attributes)
    {
        if (isDirectory)
            return (attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0 ? path : "<folder>";
        return PerFileExtensions.Contains(extension) ? path : extension;
    }

    public static bool IsPerFileKey(string key) => key.Length > 0 && key[0] != '.' && key[0] != '<';

    /// <summary>Small (row-size) icon. For shared keys only the extension is used and the disk is never touched.</summary>
    public static unsafe IconPixels? GetSmallIcon(string path, string extension, bool isDirectory, bool perFile)
    {
        var info = default(Shell32.SHFILEINFOW);
        uint flags = Shell32.SHGFI_ICON | Shell32.SHGFI_SMALLICON;
        string query;
        uint attributes;

        if (perFile)
        {
            query = path;
            attributes = 0;
            flags |= Shell32.SHGFI_ADDOVERLAYS;
        }
        else
        {
            query = isDirectory ? "folder" : "file" + extension;
            attributes = isDirectory ? Shell32.FILE_ATTRIBUTE_DIRECTORY : Shell32.FILE_ATTRIBUTE_NORMAL;
            flags |= Shell32.SHGFI_USEFILEATTRIBUTES;
        }

        if (Shell32.SHGetFileInfo(query, attributes, &info, (uint)sizeof(Shell32.SHFILEINFOW), flags) == 0 || info.hIcon == 0)
            return null;

        var hIcon = new HICON(info.hIcon);
        try
        {
            return ToPixels(hIcon);
        }
        finally
        {
            PInvoke.DestroyIcon(hIcon);
        }
    }

    private static unsafe IconPixels? ToPixels(HICON hIcon)
    {
        ICONINFO ii;
        if (!PInvoke.GetIconInfo(hIcon, &ii))
            return null;

        try
        {
            var color = ii.hbmColor;
            if (color.IsNull)
                return null; // monochrome icon; not worth supporting

            BITMAP bm;
            if (PInvoke.GetObject((HGDIOBJ)(nint)color, sizeof(BITMAP), &bm) == 0)
                return null;

            int w = bm.bmWidth, h = bm.bmHeight;
            var pixels = ReadBits(color, w, h);
            if (pixels is null)
                return null;

            // Old-style icons have no alpha channel: take transparency from the AND mask instead.
            var hasAlpha = false;
            for (var i = 3; i < pixels.Length; i += 4)
            {
                if (pixels[i] != 0) { hasAlpha = true; break; }
            }

            if (!hasAlpha)
            {
                var mask = ii.hbmMask.IsNull ? null : ReadBits(ii.hbmMask, w, h);
                for (var i = 0; i < pixels.Length; i += 4)
                {
                    // Mask pixel black (0) = opaque.
                    pixels[i + 3] = mask is null || mask[i] == 0 ? (byte)255 : (byte)0;
                }
            }

            // WinUI's WriteableBitmap expects premultiplied alpha.
            for (var i = 0; i < pixels.Length; i += 4)
            {
                var a = pixels[i + 3];
                if (a == 255) continue;
                pixels[i] = (byte)(pixels[i] * a / 255);
                pixels[i + 1] = (byte)(pixels[i + 1] * a / 255);
                pixels[i + 2] = (byte)(pixels[i + 2] * a / 255);
            }

            return new IconPixels(w, h, pixels);
        }
        finally
        {
            if (!ii.hbmColor.IsNull) PInvoke.DeleteObject((HGDIOBJ)(nint)ii.hbmColor);
            if (!ii.hbmMask.IsNull) PInvoke.DeleteObject((HGDIOBJ)(nint)ii.hbmMask);
        }
    }

    private static unsafe byte[]? ReadBits(HBITMAP bitmap, int w, int h)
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
            {
                return PInvoke.GetDIBits(dc, bitmap, 0, (uint)h, p, &bmi, DIB_USAGE.DIB_RGB_COLORS) == 0 ? null : pixels;
            }
        }
        finally
        {
            PInvoke.DeleteDC(dc);
        }
    }
}
