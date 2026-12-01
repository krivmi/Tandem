# Tandem

A fast, dual-pane file manager for Windows 10/11, with tabs. Built with C# / .NET 10 + WinUI 3 and compiled with NativeAOT.

See [PLAN.md](PLAN.md) for goals, architecture and roadmap.

## Status

| Milestone | State |
|---|---|
| M0 Skeleton | ✅ Done |
| M1 Browsing | ✅ Done: drives, fast folder listing, details view, navigation, address bar, live updates |
| M2 Tabs + dual pane | Next |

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

`Tandem.exe <folder>` opens straight into that folder.

Logs: `%LOCALAPPDATA%\Tandem\logs`. Folder loads slower than 100 ms are logged with timings.

## Using it (M1)

| Action | How |
|---|---|
| Open a folder or file | Double-click or Enter |
| Back / Forward / Up | Toolbar, Alt+Left / Alt+Right / Alt+Up, mouse side buttons, Backspace (up) |
| Refresh | Ctrl+R (F5 is reserved for "copy to other pane" in M3) |
| Type a path | Ctrl+L, Alt+D or click empty space in the address bar. Accepts `%USERPROFILE%`, relative paths and file paths |
| Sort | Click a column header (again to reverse) |
| Resize a column | Drag the edge between headers |

Hidden files and file extensions follow your File Explorer settings.

## Layout

```
src/Tandem.App     WinUI 3 user interface (views, models, icon cache)
src/Tandem.Core    UI-free logic (paths, navigation history, sorting, formatting)
src/Tandem.Shell   Windows interop via CsWin32 (folder reading, drives, icons, type names, watcher)
tests/Tandem.Tests MSTest unit tests
tools/             smoke-test.ps1 (UI test), make-icon.ps1
```

## Build notes (NativeAOT + WinUI pitfalls)

- **Runtime code generation is off, even in Debug builds** (because of `PublishAot`). Every .NET collection or object passed to WinUI needs interop code generated at compile time. `CsWinRTAotOptimizerEnabled=true` plus `AllowUnsafeBlocks` handle this. Assign `ItemsSource` from C# rather than `{x:Bind}`, so the generator sees the concrete type. Avoid `[...]` collection expressions typed as `IReadOnlyList<T>` (warning CsWinRT1032); use arrays.
- **WinUI objects can arrive typed as a base class.** Trimming removes the type information C#/WinRT uses to recognise many control classes. Under AOT a `ListViewItem` shows up as `SelectorItem`, and an AutoSuggestBox's inner `TextBox` as `Control`, so `is ListViewItem` or `is TextBox` silently fails. Match a base class you are sure of (`ContentControl`, `FrameworkElement`), identify elements by `Name` or `DataContext`, and convert with `obj.As<T>()`, which uses a WinRT interface query. Always test interactive features in the published build: `.\build.cmd -Smoke`.
- `EnableMsixTooling` must stay on. Without it `Tandem.pri` is not published and XAML fails to load in the published app.
- Avoid `{x:Bind}` on `ToolTipService.ToolTip`. It crashes the XAML compiler in Windows App SDK 2.7 (error WMC9999).
