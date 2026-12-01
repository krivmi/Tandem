# Tandem

A fast, dual-pane file manager for Windows 10/11, with tabs. Built with C# / .NET 10 + WinUI 3 and compiled with NativeAOT.

See [PLAN.md](PLAN.md) for goals, architecture and roadmap.

## Status

| Milestone | State |
|---|---|
| M0 Skeleton | ✅ Done: Mica window, custom title bar, drive list, NativeAOT build (~350 ms to first frame) |
| M1 Browsing | Next |

## Requirements

- Windows 10 2004 (build 19041) or later
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- For NativeAOT publishing only: Visual Studio 2022 (or Build Tools) with **Desktop development with C++**

## Build and run

```powershell
.\build.cmd            # build + run tests
.\build.cmd -Run       # build, then start the app
.\build.cmd -Publish   # NativeAOT release build -> publish\win-x64\Tandem.exe
```

`build.cmd` runs `build.ps1` with a one-time execution-policy bypass. It works even when the machine's policy is `AllSigned`, and it doesn't change that policy.

Logs: `%LOCALAPPDATA%\Tandem\logs`.

## Layout

```
src/Tandem.App     WinUI 3 user interface
src/Tandem.Core    UI-free logic (paths, navigation, settings)
src/Tandem.Shell   Windows interop via CsWin32 (drives, files, shell)
tests/Tandem.Tests MSTest unit tests
tools/             Helper scripts (icon generator)
```

## Build notes

- With `PublishAot`, runtime code generation is disabled even in Debug builds. Every .NET collection or object passed to WinUI needs interop code generated at compile time. `CsWinRTAotOptimizerEnabled=true` plus `AllowUnsafeBlocks` in `Tandem.App.csproj` handle this. Assign `ItemsSource` from C# code rather than `{x:Bind}` so the generator sees the concrete type.
- `EnableMsixTooling` must stay on. Without it, `Tandem.pri` is not published and XAML fails to load in the published app.
- Avoid `{x:Bind}` on `ToolTipService.ToolTip`. It crashes the XAML compiler in Windows App SDK 2.7 (error WMC9999).
