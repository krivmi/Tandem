# Tandem

A fast, dual-pane file manager for Windows 10/11, with tabs. Built with C# / .NET 10 + WinUI 3 and compiled with NativeAOT.

See [PLAN.md](PLAN.md) for goals, architecture and roadmap.

## Status

| Milestone | State |
|---|---|
| M0 Skeleton | ✅ Done |
| M1 Browsing | ✅ Done: drives, fast folder listing, details view, navigation, address bar, live updates |
| M2 Tabs + dual pane | ✅ Done: tabs per pane, second pane, session restore |
| M3 File operations | ✅ Done: copy/move/delete/rename, F5/F6, clipboard, drag and drop |
| M4 Shell integration | ✅ Done: Windows context menu, Properties, thumbnails/icon views, USB and network drives, folder shortcuts |
| M5 Home / Quick Access | ✅ Done: pinned folders (sidebar + Home), recent files, PowerShell here |
| M6 Polish | Next |

## Requirements

- Windows 10 2004 (build 19041) or later
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- For NativeAOT publishing only: Visual Studio 2022 (or Build Tools) with **Desktop development with C++**

## Build and run

```powershell
.\build.cmd            # build + run unit tests
.\build.cmd -Run       # build, then start the app
.\build.cmd -Publish   # NativeAOT release build -> publish\win-x64\Tandem.exe
.\build.cmd -Smoke     # publish, then click through the real app (UI test, ~15 s)
```

`build.cmd` runs `build.ps1` with a one-time execution-policy bypass. It works even when the machine's policy is `AllSigned`, and it doesn't change that policy.

`Tandem.exe <folder>` opens that folder (in a new tab when a previous session is restored).

Data: `%LOCALAPPDATA%\Tandem` holds `session.json` (open panes, tabs, window position), `folder-views.json` (view and sort per folder), `pinned.json` (pinned folders, in order) and `logs\`.
Folder loads slower than 100 ms are logged with timings. Set `TANDEM_DATA_DIR` to use another folder
(the smoke test does this, so it never touches your real session). `TANDEM_DEBUG=1` adds debug
lines (drag and drop) to the log; `TANDEM_DEBUG_FOCUS=1` logs every keyboard-focus change.

The smoke test types and drags in Tandem for about 30 seconds. It deliberately doesn't use the
clipboard or the Recycle Bin, so it never touches your clipboard and never leaves test files in your
Recycle Bin.

## Using it

| Action | How |
|---|---|
| Open a folder or file | Double-click or Enter |
| Back / Forward / Up | Toolbar, Alt+Left / Alt+Right / Alt+Up, mouse side buttons, Backspace (up) |
| Refresh | Ctrl+R (F5 too, in single-pane mode) |
| Type a path | Ctrl+L, Alt+D or click empty space in the address bar. Accepts `%USERPROFILE%`, relative paths and file paths |
| Select with the mouse | Click, Ctrl+click, Shift+click; drag a rectangle starting on empty space (Ctrl adds to the selection; the list scrolls at its edges); click empty space to deselect |
| Sort | Click a column header (again to reverse) |
| Resize a column | Drag the edge between headers (Name takes the remaining width; narrow panes hide Type) |
| New tab / close tab | Ctrl+T, + button / Ctrl+W, Ctrl+F4, × button, middle-click the tab |
| Reopen closed tab | Ctrl+Shift+T, or right-click a tab |
| Next / previous tab | Ctrl+Tab / Ctrl+Shift+Tab; drag tabs to reorder |
| Open a folder in a new tab | Middle-click it |
| Dual pane on/off | Ctrl+\ or the **Dual pane** button in the title bar (the new pane opens at the current folder) |
| Switch pane | Tab (in the file list), or click the other pane. The active pane has an accent frame; the sidebar and status bar follow it |
| Resize the panes | Drag the divider between them |
| Copy / cut / paste | Ctrl+C / Ctrl+X / Ctrl+V. Works with Explorer and other apps in both directions |
| Copy / move to the other pane | F5 / F6 (asks first). Total Commander style |
| Drag and drop | Between panes, onto a folder row (also in the same pane; the row lights up), and to or from Explorer, the desktop and other apps. Same drive moves, another drive copies; hold Ctrl to copy, Shift to move |
| Rename | F2 (the name is pre-selected without the extension) |
| New folder | Ctrl+Shift+N, then type its name |
| Delete | Del → Recycle Bin (no question, like Explorer); Shift+Del → permanently, after Windows asks. Where there is no Recycle Bin, Windows warns first |
| Copy path | Ctrl+Shift+C |
| Right-click menu | Windows' full menu with extended verbs (as with Shift in Explorer), opened straight away on a file or empty space, or with the Menu key / Shift+F10. All extensions (7-Zip, Git, VS Code, Open with, Send to, New, Copy as path). Tandem adds **Open in new tab** (folders) and **Copy / Move to other pane** (dual pane) |
| More | Toolbar buttons (a "…" menu in narrow panes) |
| Properties | Alt+Enter, or right-click → Properties |
| Views | View button (top right of the toolbar): Details, Medium icons, Large icons with thumbnails, and Sort by. Ctrl+Shift+6 / 3 / 2. Each folder remembers its view and sort |
| Pin folders | Right-click a folder (or empty space for the current folder) → **Pin to sidebar**. Right-click a pinned entry in the sidebar → **Unpin from sidebar**, **Move up**, **Move down**. Desktop, Downloads, Documents, Pictures, Music and Videos start pinned and can be unpinned like any other |
| Home | Pinned folders, drives and the 20 most recently used files (Windows' own recent list, so files opened anywhere appear). Right-click a recent file → **Open file location** |
| PowerShell | The **>_** button in the toolbar, or right-click empty space → **Open PowerShell here**. Opens PowerShell 7 if installed, otherwise Windows PowerShell, in the current folder |
| OneDrive | Each signed-in OneDrive (and synced SharePoint library) is listed under **Drives** in the sidebar, after the drives, together with other synced folders (Synology Drive, Dropbox, ...). In synced folders a **Status** column shows each item's state, as in Explorer: available when online (cloud), available on this device (check), always available (filled check), sync pending, sync problem. Sort by it from the column header or View → Sort by |
| Drives | USB drives appear and disappear by themselves. Right-click a drive for Windows' menu (Eject, Disconnect, Format, Properties). **Connect / Disconnect network drives** in Settings |
| Settings | The gear in the title bar (Ctrl+,): network drives, version and data folder. Esc or Back closes it |
| Type to jump | Type a letter in a folder to select the next item starting with it (press it again for the next one); type quickly to match more letters ("rep" → Report.docx) |
| Cut | Cut files (Ctrl+X, the menu, or Cut in Explorer) show faded icons until they are pasted or the clipboard changes |
| Shortcuts | A shortcut (.lnk) to a folder opens the folder in Tandem |

Copying, moving and deleting use Windows' own copy engine: the same progress window, conflict
dialogs ("Replace or skip"), Recycle Bin and administrator prompts as File Explorer.

Hidden files and file extensions follow your File Explorer settings. Panes, tabs and the window
position are saved as you go and restored at the next start.

## Layout

```
src/Tandem.App     WinUI 3 user interface (window, tabbed panes, views, models, icon cache)
src/Tandem.Core    UI-free logic (paths, history, tabs, session, sorting, formatting)
src/Tandem.Shell   Windows interop via CsWin32 (folder reading, drives, icons, type names, watcher)
tests/Tandem.Tests MSTest unit tests
tools/             smoke-test.ps1 (UI test), make-icon.ps1
```

## Build notes (NativeAOT + WinUI pitfalls)

- **Runtime code generation is off, even in Debug builds** (because of `PublishAot`). Every .NET collection or object passed to WinUI needs interop code generated at compile time. `CsWinRTAotOptimizerEnabled=true` plus `AllowUnsafeBlocks` handle this. Assign `ItemsSource` from C# rather than `{x:Bind}`, so the generator sees the concrete type. Avoid `[...]` collection expressions typed as `IReadOnlyList<T>` (warning CsWinRT1032); use arrays.
- **WinUI objects can arrive typed as a base class.** Trimming removes the type information C#/WinRT uses to recognise many control classes. Under AOT a `ListViewItem` shows up as `SelectorItem`, and an AutoSuggestBox's inner `TextBox` as `Control`, so `is ListViewItem` or `is TextBox` silently fails. Match a base class you are sure of (`ContentControl`, `FrameworkElement`), identify elements by `Name` or `DataContext`, and convert with `obj.As<T>()`, which uses a WinRT interface query. Always test interactive features in the published build: `.\build.cmd -Smoke`.
- **Never let an exception escape a native callback.** Handlers for windowing events such as `AppWindow.Changed` are called from native code; an exception there kills the process instantly and skips the app's global handler (this was the minimize crash). Wrap such handlers in try/catch.
- **Keyboard focus needs care.** Move focus after a shortcut's key event has finished (queue it on the dispatcher); WinUI can otherwise put focus straight back. Never let focus fall onto a random button: an empty folder has its own focusable area, and column headers are not focusable. Otherwise the next Enter or Space "clicks" whatever caught the focus. `TANDEM_DEBUG_FOCUS=1` traces focus changes.
- **COM under AOT:** shell interfaces (`IFileOperation`, `IShellItem`) are declared with `[GeneratedComInterface]`, so .NET generates the COM glue at compile time. Method order must match the Windows SDK header exactly. Everything uses only the reverse-direction (Windows calling .NET) marshalling the generator supports; prefer `nint` for odd return types.
- **Win32 menus and device messages:** Windows' context menu needs window messages forwarded to it while open (its "Open with", "Send to" and "New" submenus fill themselves in that way). `WindowHooks` subclasses the main window (`SetWindowSubclass` with an `[UnmanagedCallersOnly]` callback) for that and for `WM_DEVICECHANGE`. Classic Win32 menus are not reliably visible to UI Automation, so the smoke test finds the menu window (`#32768`) directly.
- `EnableMsixTooling` must stay on. Without it `Tandem.pri` is not published and XAML fails to load in the published app.
- Avoid `{x:Bind}` on `ToolTipService.ToolTip`. It crashes the XAML compiler in Windows App SDK 2.7 (error WMC9999).
