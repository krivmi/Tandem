using System.Runtime.InteropServices;
using System.Text;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Operations;

/// <summary>
/// Files on the Windows clipboard in File Explorer's own format (CF_HDROP plus the "Preferred
/// DropEffect" that marks Cut), so copy and paste work between Tandem and Explorer, the desktop
/// and other apps, in both directions.
/// </summary>
public static partial class FileClipboard
{
    private const uint CF_UNICODETEXT = 13;
    private const uint CF_HDROP = 15;
    private const uint GMEM_MOVEABLE = 0x0002;
    private const uint DROPEFFECT_COPY = 1;
    private const uint DROPEFFECT_MOVE = 2;

    private static readonly uint PreferredDropEffect = RegisterClipboardFormatW("Preferred DropEffect");

    /// <summary>Puts files on the clipboard. <paramref name="cut"/> = they should be moved when pasted.</summary>
    public static bool SetFiles(nint owner, IReadOnlyList<string> paths, bool cut)
    {
        if (paths.Count == 0) return false;
        return WithClipboard(owner, () =>
        {
            EmptyClipboard();
            var ok = SetData(CF_HDROP, DropFiles.Encode(paths));
            ok &= SetData(PreferredDropEffect, BitConverter.GetBytes(cut ? DROPEFFECT_MOVE : DROPEFFECT_COPY));
            return ok;
        });
    }

    /// <summary>The files on the clipboard (from Tandem, Explorer or any app), or null.</summary>
    public static (IReadOnlyList<string> Paths, bool Cut)? GetFiles(nint owner)
    {
        if (!IsClipboardFormatAvailable(CF_HDROP)) return null;
        (IReadOnlyList<string>, bool)? result = null;
        WithClipboard(owner, () =>
        {
            var drop = GetData(CF_HDROP);
            if (drop is null) return false;
            var effect = GetData(PreferredDropEffect);
            var cut = effect is { Length: >= 4 } && (BitConverter.ToUInt32(effect) & DROPEFFECT_MOVE) != 0;
            result = (DropFiles.Decode(drop), cut);
            return true;
        });
        return result is { Item1.Count: > 0 } r ? r : null;
    }

    public static bool HasFiles() => IsClipboardFormatAvailable(CF_HDROP);

    public static bool SetText(nint owner, string text) => WithClipboard(owner, () =>
    {
        EmptyClipboard();
        return SetData(CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0"));
    });

    /// <summary>Empties the clipboard (after a Cut has been pasted, so it can't be pasted twice).</summary>
    public static void Clear(nint owner) => WithClipboard(owner, () => EmptyClipboard());

    // ---------------------------------------------------------------- plumbing

    /// <summary>Another app may hold the clipboard for a moment; retry briefly before giving up.</summary>
    private static bool WithClipboard(nint owner, Func<bool> action)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (OpenClipboard(owner))
            {
                try { return action(); }
                finally { CloseClipboard(); }
            }
            Thread.Sleep(20);
        }
        Log.Warn("Clipboard is busy (another app holds it)");
        return false;
    }

    private static unsafe bool SetData(uint format, byte[] data)
    {
        var handle = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
        if (handle == 0) return false;
        var target = GlobalLock(handle);
        if (target == 0)
        {
            GlobalFree(handle);
            return false;
        }
        Marshal.Copy(data, 0, target, data.Length);
        GlobalUnlock(handle);

        if (SetClipboardData(format, handle) != 0) return true; // the clipboard owns the memory now
        GlobalFree(handle);
        return false;
    }

    private static byte[]? GetData(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == 0) return null;
        var source = GlobalLock(handle);
        if (source == 0) return null;
        try
        {
            var data = new byte[(int)GlobalSize(handle)];
            Marshal.Copy(source, data, 0, data.Length);
            return data;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint hWndNewOwner);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll")]
    private static partial nint SetClipboardData(uint uFormat, nint hMem);

    [LibraryImport("user32.dll")]
    private static partial nint GetClipboardData(uint uFormat);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterClipboardFormatW(string lpszFormat);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalLock(nint hMem);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint hMem);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(nint hMem);

    [LibraryImport("kernel32.dll")]
    private static partial nint GlobalFree(nint hMem);
}

/// <summary>The DROPFILES structure behind CF_HDROP: a 20-byte header, then double-null-terminated paths.</summary>
public static class DropFiles
{
    private const int HeaderSize = 20; // DWORD pFiles; POINT pt; BOOL fNC; BOOL fWide

    public static byte[] Encode(IReadOnlyList<string> paths)
    {
        var text = string.Join('\0', paths) + "\0\0";
        var body = Encoding.Unicode.GetBytes(text);
        var data = new byte[HeaderSize + body.Length];
        BitConverter.TryWriteBytes(data.AsSpan(0), HeaderSize); // pFiles: offset of the file list
        BitConverter.TryWriteBytes(data.AsSpan(16), 1);         // fWide: UTF-16 names
        body.CopyTo(data, HeaderSize);
        return data;
    }

    public static List<string> Decode(ReadOnlySpan<byte> data)
    {
        var result = new List<string>();
        if (data.Length < HeaderSize) return result;
        var offset = BitConverter.ToInt32(data);
        var wide = BitConverter.ToInt32(data[16..]) != 0;
        if (offset < HeaderSize || offset >= data.Length) return result;

        var text = wide ? Encoding.Unicode.GetString(data[offset..]) : Encoding.Default.GetString(data[offset..]);
        foreach (var part in text.Split('\0'))
        {
            if (part.Length == 0) break; // double null = end of list
            result.Add(part);
        }
        return result;
    }
}
