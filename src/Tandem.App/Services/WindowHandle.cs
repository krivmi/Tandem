namespace Tandem.Services;

/// <summary>The main window's HWND: owner for Windows' progress and confirmation dialogs, and the clipboard.</summary>
public static class WindowHandle
{
    public static nint Value { get; set; }
}
