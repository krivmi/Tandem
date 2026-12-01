namespace Tandem.Models;

/// <summary>Commands on the selected files (or the current folder), from keys, menus or toolbar.</summary>
public enum FileCommand
{
    Open,
    OpenInNewTab,
    Cut,
    Copy,
    Paste,
    Rename,
    Delete,
    DeletePermanently,
    NewFolder,
    CopyPath,
    CopyToOtherPane,
    MoveToOtherPane,
    Properties,

    /// <summary>Windows' full right-click menu ("Show more options").</summary>
    WindowsMenu,
}
