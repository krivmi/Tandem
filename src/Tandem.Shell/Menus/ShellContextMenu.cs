using System.Runtime.InteropServices;
using Tandem.Core.Diagnostics;
using Tandem.Shell.Interop;

namespace Tandem.Shell.Menus;

/// <summary>An item Tandem adds to Windows' menu. "\t" separates the text from its shortcut.</summary>
public sealed record MenuExtra(string Text, Action Run);

/// <summary>
/// Windows' own right-click menu (the full "Show more options" menu), with every installed
/// extension: 7-Zip, Git, VS Code, "Open with", "Send to", "New", Properties, ... Must run on
/// the UI thread (an STA thread that owns the window passed in).
/// </summary>
public static unsafe partial class ShellContextMenu
{
    private const uint CMF_NORMAL = 0x0;
    private const uint CMF_CANRENAME = 0x10;
    private const uint CMF_EXTENDEDVERBS = 0x100;
    private const uint TPM_RETURNCMD = 0x0100;
    private const uint TPM_RIGHTBUTTON = 0x0002;
    private const uint GCS_VERBW = 0x4;
    private const uint CMIC_MASK_UNICODE = 0x4000;
    private const uint CMIC_MASK_PTINVOKE = 0x20000000;
    private const int SW_SHOWNORMAL = 1;
    private const uint FirstCommand = 1;
    private const uint LastCommand = 0x7FFF;
    private const uint FirstExtra = 0x8000;
    private const uint MF_BYPOSITION = 0x400;
    private const uint MF_STRING = 0x0;
    private const uint MF_SEPARATOR = 0x800;

    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public uint cbSize;
        public uint fMask;
        public nint hwnd;
        public nint lpVerb;
        public nint lpParameters;
        public nint lpDirectory;
        public int nShow;
        public uint dwHotKey;
        public nint hIcon;
        public nint lpTitle;
        public nint lpVerbW;
        public nint lpParametersW;
        public nint lpDirectoryW;
        public nint lpTitleW;
        public int ptX;
        public int ptY;
    }

    /// <summary>
    /// Shows the menu at a screen position for <paramref name="paths"/> (all in one folder), or,
    /// when <paramref name="paths"/> is empty, for the background of <paramref name="folder"/>
    /// (with "New", "Paste", "Properties"). <paramref name="intercept"/> gets the chosen verb
    /// ("open", "rename", "delete", ...) and returns true if Tandem handled it itself.
    /// <paramref name="extended"/>: show extended verbs too (as with Shift in Explorer).
    /// <paramref name="extras"/> go after the first group ("Open", "Open in new window", ...).
    /// </summary>
    public static void Show(nint hwnd, IReadOnlyList<string> paths, string folder, int screenX, int screenY, bool extended,
        Func<string, bool> intercept, IReadOnlyList<MenuExtra>? extras = null)
    {
        using var handle = Create(hwnd, paths, folder);
        if (handle is null) return;

        var hmenu = CreatePopupMenu();
        try
        {
            var flags = CMF_NORMAL | (paths.Count > 0 ? CMF_CANRENAME : 0) | (extended ? CMF_EXTENDEDVERBS : 0);
            var hr = handle.Menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, flags);
            Log.Debug($"Context menu: QueryContextMenu hr=0x{hr:X8}, {GetMenuItemCount(hmenu)} items, showing at {screenX},{screenY}");
            if (hr < 0) return;
            if (extras is { Count: > 0 }) InsertExtras(hmenu, extras);

            WindowHooks.ActiveMenu = handle.Menu;
            uint command;
            try
            {
                command = TrackPopupMenuEx(hmenu, TPM_RETURNCMD | TPM_RIGHTBUTTON, screenX, screenY, hwnd, 0);
            }
            finally
            {
                WindowHooks.ActiveMenu = null;
            }
            if (command == 0)
            {
                Log.Debug($"Context menu: dismissed (last error {Marshal.GetLastPInvokeError()})");
                return;
            }
            if (command >= FirstExtra)
            {
                extras![(int)(command - FirstExtra)].Run();
                return;
            }

            var verb = GetVerb(handle.Menu, command - FirstCommand);
            Log.Debug($"Context menu: chose command {command} verb '{verb}'");
            if (verb is not null && intercept(verb)) return;

            Invoke(handle.Menu, hwnd, (nint)(command - FirstCommand), verbText: null, folder, screenX, screenY);
        }
        finally
        {
            DestroyMenu(hmenu);
        }
    }

    /// <summary>Runs a verb (e.g. "properties") on the items without showing a menu.</summary>
    public static bool InvokeVerb(nint hwnd, IReadOnlyList<string> paths, string folder, string verb)
    {
        using var handle = Create(hwnd, paths, folder);
        if (handle is null) return false;

        var hmenu = CreatePopupMenu();
        try
        {
            // Many handlers only accept InvokeCommand after QueryContextMenu.
            handle.Menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, CMF_NORMAL);
            return Invoke(handle.Menu, hwnd, 0, verb, folder, 0, 0);
        }
        finally
        {
            DestroyMenu(hmenu);
        }
    }

    /// <summary>The verbs a menu would offer (used by tests and diagnostics).</summary>
    public static List<string> ListVerbs(nint hwnd, IReadOnlyList<string> paths, string folder)
    {
        var verbs = new List<string>();
        using var handle = Create(hwnd, paths, folder);
        if (handle is null) return verbs;

        var hmenu = CreatePopupMenu();
        try
        {
            handle.Menu.QueryContextMenu(hmenu, 0, FirstCommand, LastCommand, CMF_NORMAL | CMF_CANRENAME);
            var count = GetMenuItemCount(hmenu);
            for (var i = 0; i < count; i++)
            {
                var id = GetMenuItemID(hmenu, i);
                if (id is 0 or uint.MaxValue) continue; // separator or submenu
                if (GetVerb(handle.Menu, id - FirstCommand) is { } verb) verbs.Add(verb);
            }
        }
        finally
        {
            DestroyMenu(hmenu);
        }
        return verbs;
    }

    // ---------------------------------------------------------------- plumbing

    /// <summary>Inserts the extras as their own group, before the first separator (after "Open").</summary>
    private static void InsertExtras(nint hmenu, IReadOnlyList<MenuExtra> extras)
    {
        var count = GetMenuItemCount(hmenu);
        var position = count;
        for (var i = 0; i < count; i++)
        {
            if ((GetMenuState(hmenu, (uint)i, MF_BYPOSITION) & MF_SEPARATOR) != 0)
            {
                position = i;
                break;
            }
        }

        // Group: separator, extras (a trailing separator follows when the extras land before one).
        var at = (uint)position;
        if (position > 0) InsertMenuW(hmenu, at++, MF_BYPOSITION | MF_SEPARATOR, 0, null);
        for (var i = 0; i < extras.Count; i++)
            InsertMenuW(hmenu, at++, MF_BYPOSITION | MF_STRING, (nuint)(FirstExtra + i), extras[i].Text);
        if (position == 0 && count > 0) InsertMenuW(hmenu, at, MF_BYPOSITION | MF_SEPARATOR, 0, null);
    }

    private sealed class MenuHandle(IContextMenu menu, List<nint> pidls) : IDisposable
    {
        public IContextMenu Menu { get; } = menu;

        public void Dispose()
        {
            foreach (var pidl in pidls) ShellCom.ILFree(pidl);
        }
    }

    private static MenuHandle? Create(nint hwnd, IReadOnlyList<string> paths, string folder)
    {
        var pidls = new List<nint>();
        try
        {
            if (paths.Count == 0)
            {
                // Background of a folder: bind to the folder, ask it for its "view" menu.
                var pidl = Parse(folder, pidls);
                Marshal.ThrowExceptionForHR(ShellCom.SHBindToParent(pidl, ShellCom.IID_IShellFolder, out var parentPtr, out var last));
                var parent = ShellCom.WrapAndRelease<IShellFolder>(parentPtr);
                parent.BindToObject(last, 0, ShellCom.IID_IShellFolder, out var folderPtr);
                var shellFolder = ShellCom.WrapAndRelease<IShellFolder>(folderPtr);
                shellFolder.CreateViewObject(hwnd, ShellCom.IID_IContextMenu, out var menuPtr);
                return new MenuHandle(ShellCom.WrapAndRelease<IContextMenu>(menuPtr), pidls);
            }

            // Items: all share one parent folder; GetUIObjectOf wants their last ID segments.
            var children = new nint[paths.Count];
            IShellFolder? owner = null;
            for (var i = 0; i < paths.Count; i++)
            {
                var pidl = Parse(paths[i], pidls);
                Marshal.ThrowExceptionForHR(ShellCom.SHBindToParent(pidl, ShellCom.IID_IShellFolder, out var parentPtr, out var last));
                var parent = ShellCom.WrapAndRelease<IShellFolder>(parentPtr);
                owner ??= parent;
                children[i] = last;
            }

            fixed (nint* array = children)
            {
                owner!.GetUIObjectOf(hwnd, (uint)children.Length, array, ShellCom.IID_IContextMenu, null, out var menuPtr);
                return new MenuHandle(ShellCom.WrapAndRelease<IContextMenu>(menuPtr), pidls);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Couldn't create the Windows context menu: {ex.Message}");
            foreach (var pidl in pidls) ShellCom.ILFree(pidl);
            return null;
        }
    }

    private static nint Parse(string path, List<nint> pidls)
    {
        Marshal.ThrowExceptionForHR(ShellCom.SHParseDisplayName(path, 0, out var pidl, 0, out _));
        pidls.Add(pidl);
        return pidl;
    }

    private static string? GetVerb(IContextMenu menu, uint offset)
    {
        var buffer = stackalloc char[256];
        buffer[0] = '\0';
        return menu.GetCommandString(offset, GCS_VERBW, null, buffer, 256) >= 0 && buffer[0] != '\0'
            ? new string(buffer)
            : null;
    }

    private static bool Invoke(IContextMenu menu, nint hwnd, nint commandOffset, string? verbText, string folder, int x, int y)
    {
        var verbAnsi = verbText is null ? commandOffset : Marshal.StringToHGlobalAnsi(verbText);
        var verbWide = verbText is null ? commandOffset : Marshal.StringToHGlobalUni(verbText);
        var directoryAnsi = Marshal.StringToHGlobalAnsi(folder);
        var directoryWide = Marshal.StringToHGlobalUni(folder);
        try
        {
            var info = new CMINVOKECOMMANDINFOEX
            {
                cbSize = (uint)sizeof(CMINVOKECOMMANDINFOEX),
                fMask = CMIC_MASK_UNICODE | (x != 0 || y != 0 ? CMIC_MASK_PTINVOKE : 0),
                hwnd = hwnd,
                lpVerb = verbAnsi,
                lpVerbW = verbWide,
                lpDirectory = directoryAnsi,
                lpDirectoryW = directoryWide,
                nShow = SW_SHOWNORMAL,
                ptX = x,
                ptY = y,
            };
            var hr = menu.InvokeCommand(&info);
            if (hr < 0) Log.Warn($"Context menu command failed: 0x{hr:X8}");
            return hr >= 0;
        }
        finally
        {
            if (verbText is not null)
            {
                Marshal.FreeHGlobal(verbAnsi);
                Marshal.FreeHGlobal(verbWide);
            }
            Marshal.FreeHGlobal(directoryAnsi);
            Marshal.FreeHGlobal(directoryWide);
        }
    }

    /// <summary>Converts a point in the window's client area (pixels) to screen pixels.</summary>
    public static (int X, int Y) ClientToScreen(nint hwnd, int x, int y)
    {
        var point = new POINT { X = x, Y = y };
        ClientToScreenNative(hwnd, ref point);
        return (point.X, point.Y);
    }

    [LibraryImport("user32.dll", EntryPoint = "ClientToScreen")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ClientToScreenNative(nint hwnd, ref POINT point);

    /// <summary>The mouse position in screen pixels (where a right-click menu should open).</summary>
    public static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var point);
        return (point.X, point.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [LibraryImport("user32.dll")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint hMenu);

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint TrackPopupMenuEx(nint hMenu, uint uFlags, int x, int y, nint hwnd, nint lptpm);

    [LibraryImport("user32.dll")]
    private static partial int GetMenuItemCount(nint hMenu);

    [LibraryImport("user32.dll")]
    private static partial uint GetMenuState(nint hMenu, uint uId, uint uFlags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool InsertMenuW(nint hMenu, uint uPosition, uint uFlags, nuint uIDNewItem, string? lpNewItem);

    [LibraryImport("user32.dll")]
    private static partial uint GetMenuItemID(nint hMenu, int nPos);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out POINT lpPoint);
}
