using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Preview;

// Windows preview handlers: the components behind Explorer's preview pane (Adobe/Edge PDF,
// Word, Excel, PowerPoint, Outlook, ...). Vtable order as in ShObjIdl_core.h / PropSys.h.

[GeneratedComInterface]
[Guid("8895b1c6-b41f-4c1c-a562-0d564250836f")]
internal unsafe partial interface IPreviewHandler
{
    [PreserveSig] int SetWindow(nint hwnd, PreviewRect* rect);
    [PreserveSig] int SetRect(PreviewRect* rect);
    [PreserveSig] int DoPreview();
    [PreserveSig] int Unload();
    [PreserveSig] int SetFocus();
    [PreserveSig] int QueryFocus(out nint hwnd);
    [PreserveSig] int TranslateAccelerator(nint msg);
}

[GeneratedComInterface]
[Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f")]
internal partial interface IInitializeWithStream
{
    [PreserveSig] int Initialize(nint stream, uint mode);
}

[GeneratedComInterface]
[Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841")]
internal partial interface IInitializeWithItem
{
    [PreserveSig] int Initialize(nint shellItem, uint mode);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("b7d14566-0509-4cce-a71f-0a554233bd9b")]
internal partial interface IInitializeWithFile
{
    [PreserveSig] int Initialize(string path, uint mode);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PreviewRect
{
    public int Left, Top, Right, Bottom;
}

/// <summary>
/// Shows a file through its Windows preview handler inside a child window of Tandem's window,
/// placed over the preview pane. Use on the UI thread (it owns the window). Handlers mostly run
/// out of process (prevhost.exe), so a crashing one can't take Tandem down.
/// </summary>
public sealed unsafe partial class PreviewHandlerHost : IDisposable
{
    private const string PreviewHandlerIid = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    private static readonly Guid IID_IPreviewHandler = new("8895b1c6-b41f-4c1c-a562-0d564250836f");
    private static readonly Guid IID_IShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private const uint CLSCTX_INPROC_SERVER = 0x1;
    private const uint CLSCTX_LOCAL_SERVER = 0x4;
    private const uint STGM_READ = 0x0;
    private const uint STGM_SHARE_DENY_NONE = 0x40;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_CLIPCHILDREN = 0x02000000;
    private const uint WS_CLIPSIBLINGS = 0x04000000;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNA = 8;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_HIDEWINDOW = 0x0080;

    private readonly nint _window;
    private IPreviewHandler? _handler;
    private PreviewRect _bounds;
    private bool _visible;

    /// <param name="parent">Tandem's main window.</param>
    public PreviewHandlerHost(nint parent)
    {
        _window = CreateWindowExW(0, "STATIC", null, WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS, 0, 0, 1, 1, parent, 0, 0, 0);
        if (_window == 0) Log.Warn($"Preview: couldn't create the host window ({Marshal.GetLastPInvokeError()})");
    }

    /// <summary>Whether a preview handler is showing.</summary>
    public bool IsLoaded => _handler is not null;

    /// <summary>The preview handler registered for a file's type, or null (Explorer's own lookup, incl. perceived types).</summary>
    public static Guid? FindHandler(string path)
    {
        var extension = Path.GetExtension(path);
        if (string.IsNullOrEmpty(extension)) return null;
        var buffer = stackalloc char[64];
        uint length = 64;
        const uint ASSOCF_INIT_DEFAULTTOSTAR = 0x4;
        const int ASSOCSTR_SHELLEXTENSION = 16;
        if (AssocQueryStringW(ASSOCF_INIT_DEFAULTTOSTAR, ASSOCSTR_SHELLEXTENSION, extension, PreviewHandlerIid, buffer, ref length) != 0)
            return null;
        return Guid.TryParse(new string(buffer), out var clsid) ? clsid : null;
    }

    /// <summary>Loads a file with its handler and shows it. Returns false (and shows nothing) if that fails.</summary>
    public bool Load(string path, Guid clsid)
    {
        Unload();
        if (_window == 0) return false;
        try
        {
            // Out of process first, as Explorer does; some handlers only register in-process.
            var hr = CoCreateInstance(clsid, 0, CLSCTX_LOCAL_SERVER, IID_IPreviewHandler, out var pointer);
            if (hr < 0) hr = CoCreateInstance(clsid, 0, CLSCTX_INPROC_SERVER | CLSCTX_LOCAL_SERVER, IID_IPreviewHandler, out pointer);
            if (hr < 0 || pointer == 0)
            {
                Log.Debug($"Preview: no handler object for {path}: 0x{hr:X8}");
                return false;
            }
            var handler = Interop.ShellCom.WrapAndRelease<IPreviewHandler>(pointer);
            if (!Initialize(handler, path))
            {
                Log.Debug($"Preview: the handler for {path} couldn't open it");
                return false;
            }

            _handler = handler;
            var bounds = new PreviewRect { Right = _bounds.Right - _bounds.Left, Bottom = _bounds.Bottom - _bounds.Top };
            handler.SetWindow(_window, &bounds);
            if (_visible) ShowWindow(_window, SW_SHOWNA);
            hr = handler.DoPreview();
            if (hr < 0)
            {
                Log.Debug($"Preview: DoPreview failed for {path}: 0x{hr:X8}");
                Unload();
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Log.Debug($"Preview: {path}: {ex.Message}");
            Unload();
            return false;
        }
    }

    /// <summary>Hands the file over the way the handler wants it: as a stream, a shell item or a path.</summary>
    private static bool Initialize(IPreviewHandler handler, string path)
    {
        const uint mode = STGM_READ | STGM_SHARE_DENY_NONE;
        if (handler is IInitializeWithStream withStream &&
            SHCreateStreamOnFileEx(path, mode, 0, false, 0, out var stream) >= 0)
        {
            try
            {
                if (withStream.Initialize(stream, STGM_READ) >= 0) return true;
            }
            finally
            {
                Marshal.Release(stream);
            }
        }
        if (handler is IInitializeWithItem withItem &&
            SHCreateItemFromParsingName(path, 0, IID_IShellItem, out var item) >= 0)
        {
            try
            {
                if (withItem.Initialize(item, STGM_READ) >= 0) return true;
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        return handler is IInitializeWithFile withFile && withFile.Initialize(path, STGM_READ) >= 0;
    }

    /// <summary>Where the preview goes, in the parent window's client pixels; and whether it may show at all.</summary>
    public void Place(int x, int y, int width, int height, bool visible)
    {
        if (_window == 0) return;
        var bounds = new PreviewRect { Left = x, Top = y, Right = x + Math.Max(1, width), Bottom = y + Math.Max(1, height) };
        visible &= width > 4 && height > 4;
        var moved = !bounds.Equals(_bounds);
        _bounds = bounds;
        if (moved)
        {
            SetWindowPos(_window, 0, x, y, Math.Max(1, width), Math.Max(1, height), SWP_NOACTIVATE);
            if (_handler is not null)
            {
                var inner = new PreviewRect { Right = width, Bottom = height };
                _handler.SetRect(&inner);
            }
        }
        if (visible != _visible)
        {
            _visible = visible;
            ShowWindow(_window, visible && _handler is not null ? SW_SHOWNA : SW_HIDE);
        }
        else if (visible && _handler is not null && moved)
        {
            // Stay above the XAML content after layout changes.
            SetWindowPos(_window, 0, 0, 0, 0, 0, SWP_NOACTIVATE | 0x0001 | 0x0002); // NOSIZE | NOMOVE, HWND_TOP
        }
    }

    public void Unload()
    {
        if (_handler is null) return;
        try { _handler.Unload(); }
        catch (Exception ex) { Log.Debug($"Preview: unload failed: {ex.Message}"); }
        _handler = null;
        if (_window != 0) ShowWindow(_window, SW_HIDE);
    }

    public void Dispose()
    {
        Unload();
        if (_window != 0) DestroyWindow(_window);
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(uint exStyle, string className, string? windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hwnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint pointer);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryStringW(uint flags, int str, string assoc, string extra, char* output, ref uint length);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateStreamOnFileEx(string file, uint mode, uint attributes, [MarshalAs(UnmanagedType.Bool)] bool create, nint template, out nint stream);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid iid, out nint item);
}
