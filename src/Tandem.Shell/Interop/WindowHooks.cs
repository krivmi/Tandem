using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Tandem.Core.Diagnostics;

namespace Tandem.Shell.Interop;

/// <summary>
/// Hooks the main window's Win32 message stream for the two things WinUI doesn't surface:
/// forwarding menu messages to an open Windows context menu (its "Open with", "Send to" and "New"
/// submenus fill themselves in, and draw their icons, through these messages) and drive
/// arrival/removal notifications (WM_DEVICECHANGE).
/// </summary>
public static unsafe partial class WindowHooks
{
    private const uint WM_DEVICECHANGE = 0x0219;
    private const uint WM_CLIPBOARDUPDATE = 0x031D;
    private const uint WM_INITMENUPOPUP = 0x0117;
    private const uint WM_DRAWITEM = 0x002B;
    private const uint WM_MEASUREITEM = 0x002C;
    private const uint WM_MENUCHAR = 0x0120;
    private const uint WM_MENUSELECT = 0x011F;

    private static nint _hwnd;

    /// <summary>The context menu currently shown (set by ShellContextMenu while TrackPopupMenu runs).</summary>
    internal static IContextMenu? ActiveMenu { get; set; }

    /// <summary>Raised (on the UI thread) when Windows reports a device change, e.g. a USB drive.</summary>
    public static event Action? DevicesChanged;

    /// <summary>Raised (on the UI thread) after anything changes the clipboard, in any app.</summary>
    public static event Action? ClipboardChanged;

    public static void Install(nint hwnd)
    {
        if (_hwnd != 0) return;
        _hwnd = hwnd;
        if (!SetWindowSubclass(hwnd, &SubclassProc, 1, 0))
            Log.Warn("Could not hook the window's messages: Windows context submenus and device notifications won't work");
        if (!AddClipboardFormatListener(hwnd))
            Log.Warn("Could not listen to clipboard changes: cut files won't be shown faded");
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
    {
        // Called from native code: nothing may throw out of here.
        try
        {
            if (ActiveMenu is { } menu && msg is WM_INITMENUPOPUP or WM_DRAWITEM or WM_MEASUREITEM or WM_MENUCHAR or WM_MENUSELECT)
            {
                if (menu is IContextMenu3 menu3)
                {
                    nint result = 0;
                    if (menu3.HandleMenuMsg2(msg, wParam, lParam, &result) >= 0) return result;
                }
                else if (menu is IContextMenu2 menu2 && msg != WM_MENUCHAR)
                {
                    if (menu2.HandleMenuMsg(msg, wParam, lParam) >= 0) return msg == WM_INITMENUPOPUP ? 0 : 1;
                }
            }
            else if (msg == WM_DEVICECHANGE)
            {
                DevicesChanged?.Invoke();
            }
            else if (msg == WM_CLIPBOARDUPDATE)
            {
                ClipboardChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Window message 0x{msg:X} handler failed", ex);
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(nint hWnd, delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nuint, nuint, nint> pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AddClipboardFormatListener(nint hwnd);

    [LibraryImport("comctl32.dll")]
    private static partial nint DefSubclassProc(nint hWnd, uint uMsg, nint wParam, nint lParam);
}
