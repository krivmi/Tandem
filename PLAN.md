# Tandem — a fast, dual-pane file manager for Windows

> Status: **approved, in development**.
> Name: **Tandem** · Stack: C# / .NET 10 + WinUI 3 + NativeAOT · Starts in single-pane mode.

---

## 1. Goals

| Must have | Means |
|---|---|
| **Fast** | Window visible in < 0.5 s; a folder with 10,000 items shows in < 100 ms; 100,000 items scroll smoothly; the UI never freezes on slow or network drives. |
| **Dual pane + tabs** | Two panes side by side in one window, each with its own tabs. Drag files from one side to the other. The app starts in single-pane mode; `Ctrl+\` opens the second pane. |
| **Drives** | Local, USB, network and mapped drives, with free-space bars. Updates live when a USB stick is plugged in or removed. Connect or disconnect network drives. |
| **Quick Access** | Home page with pinned folders, frequently used folders and recently used files. |
| **Fresh look** | Windows 11 style (Fluent): Mica background, rounded corners, light and dark themes, follows your accent color. |
| **Robust** | Uses the same Windows APIs as Explorer for copy, move, delete, Recycle Bin and elevation, so nothing behaves in a strange way. Restores your tabs after a crash. Handles long paths, access-denied folders and disconnected drives without errors. |

Not in version 1: FTP/SFTP/cloud connectors, built-in archive browsing, or replacing Explorer as the system default. Each of these is an optional later phase.

---

## 2. Name

**Tandem**: two panes that work together. Executable `Tandem.exe`, namespace `Tandem.*`.
Before any public release, check trademark and Microsoft Store name availability.

---

## 3. Technology choice

### Comparison

| | **C# / .NET 10 + WinUI 3** | **Rust** | **C++ (WinUI 3 / Win32)** |
|---|---|---|---|
| Native Windows 11 look | ✅ Built in (Mica, Fluent controls) | ❌ No mature native Fluent UI toolkit | ✅ Same as C#, but C++/WinRT is verbose and in maintenance mode |
| Shell integration (context menus, drag-and-drop, thumbnails, IFileOperation) | ✅ Generated P/Invoke via **CsWin32** | ⚠️ Possible through `windows-rs`, but every COM interface is manual work | ✅ Most direct |
| Raw speed | Very good. **NativeAOT** gives native startup and no JIT. | Excellent | Excellent |
| Development speed and maintainability | ✅ Fastest | Slow for UI-heavy apps | Slowest |
| Crash safety | Managed memory | Memory safe | Manual memory |

### Chosen: **C# on .NET 10 (LTS) + WinUI 3 (Windows App SDK), compiled with NativeAOT**

- A file manager spends its time waiting on the disk and drawing the UI, not doing heavy computation. Rust or C++ would barely help with speed, but they would make the UI and shell work several times harder.
- The parts where speed matters are written close to the metal: directory listing calls `FindFirstFileExW` directly (large-fetch mode), loads results in batches, and fetches icons lazily in the background.
- **Dependencies are Microsoft-only and MIT-licensed:** Windows App SDK, CommunityToolkit.Mvvm, Microsoft.Windows.CsWin32 and Microsoft.Data.Sqlite.

**Escape hatch:** if one hot path is ever too slow (for example, indexing for search), we can move that piece into a small Rust or C++ DLL without rewriting the app.

---

## 4. UI concept

```
┌───────────────────────────────────────────────────────────────────────────┐
│  ◧ Tandem                                                 ─   ☐   ✕       │  ← Mica title bar
├────────────┬──────────────────────────────┬───────────────────────────────┤
│ ⌂ Home     │ [Docs ✕][Downloads ✕][＋]      │ [D:\Backup ✕][＋]              │  ← tabs per pane
│            │ ← → ↑ ⟳  C: › Users › Me › Docs │ ← → ↑ ⟳  D: › Backup          │  ← breadcrumb (click to type)
│ PINNED     │ ┌──────────────────────────┐ │ ┌───────────────────────────┐ │
│ ★ Projects │ │ Name        Date    Size │ │ │ Name        Date    Size  │ │
│ ★ Photos   │ │ 📁 Reports   ...         │ │ │ 📁 2025      ...          │ │
│            │ │ 📄 cv.pdf    ...   210KB │ │ │ 📁 2026      ...          │ │
│ DRIVES     │ │ ...                       │ │ │ ...                       │ │
│ 💽 C: ▓▓▓░ │ └──────────────────────────┘ │ └───────────────────────────┘ │
│ 💽 D: ▓░░░ │  ▌active pane = accent edge   │   (second pane: Ctrl+\)       │
│ 🔌 E: USB  │                              │                               │
│ 🌐 Z: NAS  │                              │                               │
│ + Connect… │                              │                               │
├────────────┴──────────────────────────────┴───────────────────────────────┤
│ 3 of 128 selected · 4.2 MB          C: 112 GB free     ⇅ 1 operation       │  ← status bar
└───────────────────────────────────────────────────────────────────────────┘
```

- **Sidebar:** Home, Pinned, Drives (with usage bars), Network, Recycle Bin and "+ Connect network drive…".
- **Panes:** single pane at startup; `Ctrl+\` toggles the second pane (side by side or stacked). The active pane gets an accent border.
- **Views:** Details (default), List and Tiles/Thumbnails. Each folder remembers its own view and sort order.
- **Home page:** Pinned folders, Frequent folders and Recent files.
- **Operations flyout:** running copies and moves with progress, pause and cancel.
- **Optional preview pane:** images, text and code, plus PDF and Office files through the built-in Windows preview handlers.

### Keyboard (Explorer and Total Commander habits)
| Key | Action |
|---|---|
| `Ctrl+T` / `Ctrl+W` / `Ctrl+Tab` | New, close and switch tab |
| `Ctrl+\` | Toggle dual pane |
| `Tab` | Switch active pane |
| `F5` / `F6` | Copy / move the selection to the other pane |
| `F2` | Rename |
| `Ctrl+L` or `Alt+D` | Edit the path |
| `Alt+←/→/↑`, `Backspace` | Back, forward, up |
| Type letters | Instant filter for the current folder |
| `Ctrl+Shift+N` | New folder |
| `Delete` / `Shift+Delete` | Recycle Bin / permanent delete (with confirmation) |

---

## 5. Architecture

```
Tandem.slnx
├─ src/Tandem.App        WinUI 3 UI: windows, panes, tabs, views (MVVM)
├─ src/Tandem.Core       Plain .NET with no UI: navigation, tabs/session model,
│                        history, quick access, settings, sorting and filtering
├─ src/Tandem.Shell      Windows interop (CsWin32): fast enumeration, icons and
│                        thumbnails, context menu, IFileOperation, drag/drop,
│                        drives and device notifications, network drive mapping
└─ tests/Tandem.Tests    xUnit tests for Core and Shell (temp-folder based)
```

### Key technical decisions
| Area | Approach | Why |
|---|---|---|
| Listing folders | `FindFirstFileExW` (basic info, large fetch) on a background thread. Results stream to the UI in batches. | 5–10× faster than going through the shell namespace. The first rows appear immediately. |
| Virtual folders (This PC, Recycle Bin, Network) | Shell namespace (`IShellFolder`), used only for these folders | Correct behavior where it matters |
| Big folders | Virtualized list. Only visible rows are created. | 100k items stay smooth. |
| Icons and thumbnails | `IShellItemImageFactory` / `SHGetFileInfo` on background threads, with caching per extension | No UI stalls, and the same icons Explorer shows |
| Live updates | `ReadDirectoryChangesW` with debounce of about 100 ms | Changes made by other apps appear instantly. |
| Copy, move, delete, rename | Windows `IFileOperation` with a progress sink. Our own operations queue shows progress. | Recycle Bin, UAC elevation, conflict handling and long paths all work the way they do in Explorer. |
| Drag and drop | OLE `IDataObject` (CF_HDROP and shell IDList) | Works between our panes and with Explorer, the desktop, email and browsers. |
| Right-click menu | The real shell context menu (`IContextMenu`), with our own items on top | 7-Zip, Git, VS Code and other extensions all show up. |
| Drives | `GetLogicalDrives` and `GetDiskFreeSpaceEx`, plus device-change notifications. `WNetAddConnection2` / `WNetCancelConnection2` for network drives. | Live drive list and a "Connect…" button |
| Slow or offline drives | Every disk call is async with a timeout. A dead network share shows "unavailable" and never freezes the window. | Fixes Explorer's biggest annoyance |
| Recent files | Our own open history in SQLite, merged with the Windows Recent folder | Also shows files you opened outside Tandem |
| Settings and session | JSON settings. Tabs and panes are autosaved and restored at startup or after a crash. | Robustness |
| Crash safety | Global exception handler and logging to `%LOCALAPPDATA%\Tandem\logs`. | Robustness |
| Distribution | Self-contained, NativeAOT, unpackaged `.exe`. MSIX is optional later. | Fast startup, no runtime install |

---

## 6. Roadmap (milestones)

Each milestone ends with a working, runnable app and a git commit.

| # | Milestone | Contents |
|---|---|---|
| **M0** | Skeleton | Solution, WinUI 3 window with Mica and custom title bar, NativeAOT build confirmed, startup time measured |
| **M1** | Browsing | Sidebar with drives, fast folder listing, Details view (sort and resize columns), back/forward/up, breadcrumb and editable path, async icons, open files, live folder updates |
| **M2** | Tabs + dual pane | Tabs per pane (reorder, close, middle-click, duplicate), split view toggle, active pane, session restore |
| **M3** | File operations | Copy/cut/paste, F5/F6 to the other pane, drag and drop (internal and external), rename, new folder, delete to Recycle Bin, operations queue with progress |
| **M4** | Shell integration | Native context menu, Properties dialog, thumbnails/grid view, USB plug-in and removal detection, map/disconnect network drives |
| **M5** | Home / Quick Access | Pinned folders (drag to pin), frequent folders, recent files, clear history |
| **M6** | Polish | Type-to-filter, search (Windows Search index), preview pane, settings page, shortcuts, hidden-files toggle, installer |
| Later | Optional | Make default (Win+E / folder open), archive browsing, SFTP, instant search index, tab tear-off into a new window |

**M0–M3 is the "usable every day" point.**

### Progress log
- **M0 done (2026-12-01).** Windows App SDK 2.7 (WinUI + Foundation + DWrite packages only), .NET 10.0.404, Windows SDK projection 10.0.26100.87. The NativeAOT `Tandem.exe` is 4.6 MB; the publish folder is about 66 MB without debug symbols. Time to first frame: about 345 ms on a warm start and 630 ms on a cold one (debug JIT build: 540–860 ms). 12 unit tests pass.
- **M1 done (2026-12-01).** Home page with drive usage tiles, sidebar (Home, known folders, drives), details view (sort, resize, natural order, real shell icons and type names), back/forward/up with re-selection, breadcrumb plus typed paths with autocomplete, live updates, Explorer's hidden-file and extension settings respected. Measured on this PC (AOT build): System32 (4,690 items) 2 ms to read; 100,000 files 340 ms from click to fully shown (read about 120 ms, sort about 165 ms using cached culture sort keys); 187 MB memory with 100k files open; startup to first frame about 470 ms. 51 unit tests, plus a 16-check UI smoke test (`build.cmd -Smoke`) that drives the published app.
  - Deviation: folders are read with .NET's `FileSystemEnumerable` (NtQueryDirectoryFile with large buffers, the same mechanism as `FindFirstFileEx`) rather than hand-written `FindFirstFileExW` calls. It's just as fast and handles long paths.
  - Deviation: refresh is **Ctrl+R**, because F5 is reserved for "copy to other pane" (M3).
  - Not yet: shortcuts (.lnk) to folders open in Explorer (resolving them comes with shell integration in M4); USB, network and mapped drives untested here (none attached).

### Quality gates
- Unit tests for Core (navigation, history, sorting, session) and Shell (enumeration and file operations in temp folders).
- Performance check each milestone: startup time, a 10k/100k-file folder, and memory use.
- Manual checklist: USB plug/unplug, disconnected network drive, access-denied folder, 260+ character paths, Unicode names, drag to and from Explorer.

---

## 7. Risks and mitigations

| Risk | Mitigation |
|---|---|
| WinUI 3 drag-and-drop with external apps has rough edges | Use OLE drag/drop directly through interop where WinUI falls short. Test early, in M3. |
| Third-party shell extensions (context menu or thumbnails) can crash the process | Session autosave and crash restore. Out-of-process thumbnail host later if needed. |
| NativeAOT and WinUI trimming warnings | Confirm the AOT build in M0, before any feature work. |
| Scope creep | Strict milestones. The "Later" list stays later. |

---

## 8. Decisions

| Question | Decision |
|---|---|
| Name | **Tandem** |
| Stack | .NET 10 + WinUI 3 + NativeAOT |
| Startup layout | **Single pane**; dual pane via `Ctrl+\` |
| Version control | Git, one commit per milestone |
- **M2 done (2026-12-01).** Tabs per pane using WinUI's `TabView` (only the strip; each tab has its own view, created the first time it is shown, so restoring many tabs costs nothing until they are opened). Ctrl+T/W/F4/Tab/Shift+Tab/Shift+T, middle-click a folder to open it in a new tab, middle-click a tab to close it, tab context menu (duplicate, close others, reopen). Second pane via Ctrl+\ (US and UK/EU backslash keys) or a title-bar toggle; it opens at the active folder. Draggable divider, accent frame on the active pane, Tab switches panes, sidebar and status bar follow the active pane. All shortcuts live in the window and act on the active pane. Session (panes, tabs, active tab, divider, window position and maximized state) is saved one second after a change and on close, written atomically, and restored at startup (falling back to centred if the saved monitor is gone). The Name column fills the remaining width and narrow panes hide the Type column. 75 unit tests; smoke test extended to 27 checks, including a full close-and-restart restore.
  - Startup to first frame: about 490 ms single pane, 540 ms dual pane (was 470 ms in M1). To trim later: create the file list and Home page only when first needed.
  - Fixed along the way: focus could fall onto a column header or the title-bar button and a stray Enter then "clicked" it; WinUI could pull focus back out of the address editor right after Ctrl+L.
- **M3 done (2026-12-01).** Copy, move, delete (Recycle Bin, or permanently with Windows' confirmation), rename and new folder all go through Windows' copy engine (`IFileOperation`, declared with .NET's COM source generator so it works under NativeAOT), each on its own background thread with Windows' progress, conflict and administrator dialogs. Clipboard in Explorer's own format (CF_HDROP plus "Preferred DropEffect"), so cut/copy/paste works with Explorer and other apps. F5/F6 copy/move to the other pane with a confirmation (F5 refreshes in single-pane mode). Drag and drop between panes, onto folder rows and to/from other apps, with Explorer's same-drive-moves rule, Ctrl/Shift overrides and a "Move to X" caption. Right-click menu, toolbar buttons (a "…" menu in narrow panes), F2 rename with the stem pre-selected, Ctrl+Shift+N new folder straight into rename, Ctrl+Shift+C copy path. Results get selected once they appear; after a delete the selection moves to the next file. A "N operations running" status. 105 unit tests (including the real copy engine on temp folders); smoke test at 36 checks, including F5/F6, a real mouse drag between panes, rename, new folder and Shift+Delete through Windows' dialog.
  - Deviation: progress uses Windows' own progress window rather than a Tandem panel. It's robust and familiar (pause, speed graph, conflict choices); a Tandem operations panel can come later.
  - Not yet: Undo (Ctrl+Z); paths over 260 characters in the copy engine; dropping onto sidebar entries or tabs. Clipboard exchange with Explorer is built to Explorer's format and unit-tested, but has not been tried live here (the smoke test leaves the clipboard alone).
  - Fixed along the way: WinUI moved the caret in the rename box right after opening (typing was inserted instead of replacing). Windows' copy engine briefly takes the foreground with an invisible window after each operation (same as in Explorer; the test now allows for it).
- **Fixes after M3 (2026-12-01), reported by the user:**
  - Crash when restoring after minimize: Windows reports a meaningless caption-button inset while minimized, which became an invalid column width inside a native windowing callback (which kills the process). Guarded the value, wrapped the handler, and made the maximized/restored checks AOT-safe.
  - Dropping onto a folder in the same pane: the list marks its own drag events handled, and during such a drag the reported source element is the list itself. Now drag events are handled even when marked handled, and the target row is found from the pointer position; the target folder row is highlighted.
  - Rubber-band selection (WinUI's ListView has none): drag a rectangle from empty space, Ctrl adds to the selection, works across scrolled-out rows, auto-scrolls at the edges.
  - Clicking empty space clears the selection.
  - Found by the new tests: opening the second pane didn't move keyboard focus into it; results of an operation could pull focus to another pane; a very fast first keystroke could beat the rename/address "select all".
  - Smoke test: 41 checks (minimize/restore, rubber band, deselect, same-pane drop, focus after opening a pane).
- **Fix (2026-12-01, reported by the user):** a pane kept showing a folder after it (or a parent) was deleted, and only failed on the next action. The folder watcher sees changes *inside* a folder, not the folder itself disappearing (and after a Recycle Bin delete it silently follows the folder there). Now every opened tab checks that its folder still exists right after any Tandem operation, visible tabs check every 2 seconds (catching Explorer, other apps, removed drives), and a tab checks when shown. A gone folder moves the tab to the nearest existing parent with a "Folder no longer available" note, without pulling focus. Checks never overlap and never wait on an unresponsive network drive. Smoke test: 44 checks.
- **M4 done (2026-12-01).** Windows' full context menu (`IShellFolder.GetUIObjectOf` / `CreateViewObject` → `IContextMenu`/`2`/`3`, `TrackPopupMenuEx`, menu messages forwarded through a window subclass) behind "More options" and Shift+right-click, with Tandem handling open (navigates instead of launching Explorer), rename, delete, paste and new folder. Properties via Alt+Enter. Details / Medium icons / Large icons views sharing one ListView (panel, template and style swap); thumbnails from `IShellItemImageFactory` on three background STA threads, newest first, bounded cache; view and sort remembered per folder (`folder-views.json`, 2000 most recent). USB drives appear and disappear on `WM_DEVICECHANGE` (plus a cheap 2-second check); right-click a drive or folder in the sidebar for Windows' menu (Eject, Disconnect, Format, Properties); Connect / Disconnect network drive (Windows' dialogs). Folder shortcuts (.lnk, via `IShellLinkW`) open inside Tandem. 117 unit tests (including real shell COM calls on STA threads); smoke test at 50 checks.
  - Not tested on this PC: plugging in or removing a USB drive, and connecting a network drive (no USB stick or network share here); the code paths are in place and the 2-second check backs up the device messages.
- **After M4 (2026-12-01): OneDrive, Status column, direct Windows menu.** Signed-in OneDrive folders (registry `HKCU\Software\Microsoft\OneDrive\Accounts`, plus synced SharePoint libraries) are listed under Home. A Status column appears in folders under any registered cloud sync root (`SyncRootManager`: OneDrive, Synology Drive, ...): an instant guess from the file attributes (online-only / pinned), then the provider's own answer (`System.StorageProviderState` via `SHGetPropertyStoreFromParsingName`) for the visible rows on the background STA threads. Attributes alone can't do it: Windows disguises cloud placeholders as plain files for ordinary apps, and a folder's state sums up its contents. Right-click now opens Windows' extended menu directly (Tandem's own menu is gone); Tandem inserts "Open in new tab" and "Copy / Move to other pane" into it (`InsertMenuW`, ids above the shell's range). 127 unit tests; smoke test checks the extended verbs and the inserted item.
- **M5 done (2026-12-01).** Pinned folders replace the fixed "Folders" list: `PinnedFolderStore` (`pinned.json`, saved on every change) starts with the standard folders and keeps the user's order. Pin from the right-click menu of a folder or of the folder background; unpin and reorder from the sidebar entry's menu (Tandem items inserted into Windows' menu); the Home page shows the same pins. Home is simple: pinned folders, drives, and the 20 newest files from Windows' Recent list (shortcuts resolved on the STA shell thread). "Open PowerShell here" in the toolbar, the sidebar footer and the background menu (pwsh if installed, else Windows PowerShell). 134 unit tests; smoke test pins and unpins a folder through the real menus and starts PowerShell.
  - Not done: drag a folder onto the sidebar to pin it, renaming pins.
- **Sidebar and Settings rework (2026-12-01).** Sidebar is Home, Pinned, Drives; cloud folders (OneDrive accounts and libraries, then every other sync root registered for the user, by its registered name) are listed after the drives. The footer entries are gone: network drives moved to a Settings page (title bar gear, Ctrl+,), PowerShell stays in the toolbar and background menu. Cut files show faded icons: Tandem listens for clipboard changes (`AddClipboardFormatListener` → `WM_CLIPBOARDUPDATE` in the window subclass) and reads the file list and "Preferred DropEffect", so cuts from Explorer fade too. Smoke test checks the sidebar order and Settings; the fade was checked by hand (the smoke test leaves the user's clipboard alone).
- **Drive icons and type to jump (2026-12-01).** Drives and cloud folders in the sidebar show Windows' own icons (`IShellItemImageFactory` with `SIIGBF_ICONONLY`, sized for the display scale): the system drive's Windows logo, USB sticks, Google Drive, OneDrive's cloud, Synology Drive (cloud folders set theirs in desktop.ini). The shell answers E_PENDING while it is still extracting an icon into its cache, so image requests retry briefly (this also helps thumbnails). Typing in the file list jumps to the next item starting with the typed letters (`TypeAhead`, 1 s pause resets, repeating a letter cycles), as in Explorer. 142 unit tests; smoke test types "b", "b", "fi" and checks arrow keys continue from there.
- **M6 done (2026-12-01).** Search was dropped at the user's request (in favour of the filter box). Done instead and in addition: sidebar drag-to-resize (saved), drives and cloud folders reorder / rename from their menu (`settings.json` via `SettingsStore`), pins rename, drag folders onto "Pinned" to pin, drop files on a sidebar entry to move/copy, cloud folders named like Explorer ("Synology Drive - DS923 (My Drive)"). Filter box (Ctrl+F, wildcards). Settings page: hidden items / extensions (follow Explorer, show, hide; also View menu toggles), ask before recycling, startup (Home or last tabs), PowerShell 7 / Windows PowerShell, reset sidebar. F1 shortcut sheet; F4 address bar; Ctrl+Shift+E opens Explorer. Preview pane (Alt+P): pictures, SVG, text/code, PDFs with Windows.Data.Pdf (Adobe's handler refuses to draw outside Explorer), Office/HTML/etc. through IPreviewHandler in a child HWND kept over the pane. Installer: IExpress setup.exe running install.ps1 (per-user, Start menu, Installed apps entry, uninstall.ps1) and a portable zip (`portable` marker → data next to the exe); verified install → run → uninstall on this PC. Version 0.6.0. 161 unit tests; smoke test extended for every feature above.
  - Gotchas found: IExpress can't take a quoted .sed path (use the 8.3 path) and needs CRLF; cmd won't find `setup.cmd` in the current folder when `NoDefaultCurrentDirectoryInExePath` is set, so IExpress runs `.\setup.cmd`.
