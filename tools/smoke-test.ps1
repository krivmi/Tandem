<#
.SYNOPSIS
    End-to-end smoke test: starts Tandem on a generated test folder and drives it through
    UI Automation (the accessibility API), checking navigation, sorting, live updates,
    the address bar and error handling.
    It brings Tandem to the front and types into it for a few seconds; it refuses to type
    if another window takes the foreground, so keystrokes never land elsewhere.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1
    powershell -ExecutionPolicy Bypass -File tools\smoke-test.ps1 -Exe src\Tandem.App\bin\x64\Debug\net10.0-windows10.0.26100.0\win-x64\Tandem.exe
#>
param([string]$Exe = "$PSScriptRoot\..\publish\win-x64\Tandem.exe")

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$UIA = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]

# ---------------------------------------------------------------- fixture
$fixture = Join-Path $env:TEMP ("tandem-smoke-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory $fixture | Out-Null
'alpha', 'beta' | ForEach-Object { New-Item -ItemType Directory (Join-Path $fixture $_) | Out-Null }
[IO.File]::WriteAllBytes("$fixture\file2.txt", (New-Object byte[] 10))
[IO.File]::WriteAllBytes("$fixture\file10.txt", (New-Object byte[] 1000))
[IO.File]::WriteAllBytes("$fixture\big.txt", (New-Object byte[] 5000))
[IO.File]::WriteAllBytes("$fixture\hidden.txt", (New-Object byte[] 1))
(Get-Item "$fixture\hidden.txt").Attributes = 'Hidden'

$adv = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced' -ErrorAction SilentlyContinue
$showHidden = $adv.Hidden -eq 1
$hideExt = $adv.HideFileExt -ne 0
function Shown([string]$name) { if ($hideExt -and $name.EndsWith('.txt')) { $name.Substring(0, $name.Length - 4) } else { $name } }

# ---------------------------------------------------------------- helpers
$script:failures = 0
function Check([string]$what, [bool]$ok, [string]$detail = '') {
    if ($ok) { Write-Host "  PASS  $what" -ForegroundColor Green; return }
    $script:failures++
    $shot = Join-Path $env:TEMP "tandem-smoke-fail-$($script:failures).png"
    try { Snap $shot } catch { $shot = '(no screenshot)' }
    Write-Host "  FAIL  $what  $detail  [$shot]" -ForegroundColor Red
}

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Pw {
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
}
"@
# Captures only Tandem's window (PW_RENDERFULLCONTENT), even if other windows cover it.
function Snap([string]$file) {
    $r = New-Object Pw+RECT
    [Pw]::GetWindowRect($proc.MainWindowHandle, [ref]$r) | Out-Null
    $bmp = New-Object Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
    $g = [Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
    [Pw]::PrintWindow($proc.MainWindowHandle, $dc, 2) | Out-Null
    $g.ReleaseHdc($dc); $bmp.Save($file); $bmp.Dispose()
}

function WaitFor([scriptblock]$condition, [int]$timeoutMs = 5000) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt $timeoutMs) {
        try { if (& $condition) { return $true } } catch { }
        Start-Sleep -Milliseconds 100
    }
    return $false
}

function FindById([string]$id) {
    $script:window.FindFirst($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, $id)))
}

function FindByName([string]$name, $type = $null) {
    $cond = New-Object System.Windows.Automation.PropertyCondition($UIA::NameProperty, $name)
    if ($type) { $cond = New-Object System.Windows.Automation.AndCondition($cond, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $type))) }
    $script:window.FindFirst($Scope::Descendants, $cond)
}

function Invoke-Named([string]$name) {
    $el = FindByName $name $CT::Button
    if (-not $el) { throw "Button '$name' not found" }
    $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function ListItems {
    $list = FindById 'List'
    $items = $list.FindAll($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::ListItem)))
    @($items | ForEach-Object { $_ })
}
function ListNames { @(ListItems | ForEach-Object { $_.Current.Name }) }
function SelectedNames {
    @(ListItems | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } |
        ForEach-Object { $_.Current.Name })
}
function Crumbs {
    $bar = FindById 'Breadcrumb'
    @($bar.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::Button))) |
        ForEach-Object { $_.Current.Name })
}
function LastCrumb { (Crumbs)[-1] }

Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Fg {
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
  [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public MOUSEINPUT m; [FieldOffset(0)] public KEYBDINPUT k; }
  [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
  [DllImport("user32.dll")] static extern uint SendInput(uint n, INPUT[] inputs, int size);

  static INPUT K(ushort vk, ushort scan, uint flags) {
    var i = new INPUT { type = 1 }; i.u.k.vk = vk; i.u.k.scan = scan; i.u.k.flags = flags; return i;
  }
  static void Send(params INPUT[] inputs) { SendInput((uint)inputs.Length, inputs, Marshal.SizeOf(typeof(INPUT))); }

  /// <summary>Press a virtual key, optionally with Ctrl held.</summary>
  public static void Key(ushort vk, bool ctrl) {
    if (ctrl) Send(K(0x11, 0, 0), K(vk, 0, 0), K(vk, 0, 2), K(0x11, 0, 2));
    else Send(K(vk, 0, 0), K(vk, 0, 2));
  }

  /// <summary>Press a virtual key with Ctrl and Shift held.</summary>
  public static void CtrlShift(ushort vk) {
    Send(K(0x11, 0, 0), K(0x10, 0, 0), K(vk, 0, 0), K(vk, 0, 2), K(0x10, 0, 2), K(0x11, 0, 2));
  }

  /// <summary>Type text as Unicode characters (independent of keyboard layout).</summary>
  public static void Text(string s) {
    foreach (var c in s) Send(K(0, c, 4), K(0, c, 4 | 2));
  }

  [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

  [DllImport("user32.dll")] static extern int GetSystemMetrics(int i);

  // Real mouse input (SendInput, absolute coordinates on the virtual desktop). SetCursorPos alone
  // doesn't produce pointer-move input that WinUI sees as a drag.
  static INPUT M(int x, int y, uint flags) {
    int vx = GetSystemMetrics(76), vy = GetSystemMetrics(77), vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
    var i = new INPUT { type = 0 };
    i.u.m.dx = (int)((x - vx) * 65535L / Math.Max(1, vw - 1));
    i.u.m.dy = (int)((y - vy) * 65535L / Math.Max(1, vh - 1));
    i.u.m.flags = flags | 0x0001 | 0x8000 | 0x4000; // MOVE | ABSOLUTE | VIRTUALDESK
    return i;
  }

  /// <summary>Left-button drag in screen pixels, in small steps so the app sees real movement.</summary>
  public static void Drag(int x1, int y1, int x2, int y2) {
    Send(M(x1, y1, 0)); System.Threading.Thread.Sleep(80);
    Send(M(x1, y1, 0x0002)); System.Threading.Thread.Sleep(80);              // left down
    for (int i = 1; i <= 15; i++) { Send(M(x1 + (x2 - x1) * i / 15, y1 + (y2 - y1) * i / 15, 0)); System.Threading.Thread.Sleep(20); }
    Send(M(x2, y2, 0x0004));                                                    // left up
  }

  // Windows only lets a process take the foreground right after keyboard input; a bare Alt tap counts.
  public static bool Bring(IntPtr h) {
    if (GetForegroundWindow() == h) return true;
    Send(K(0x12, 0, 0), K(0x12, 0, 2));
    SetForegroundWindow(h);
    System.Threading.Thread.Sleep(200);
    return GetForegroundWindow() == h;
  }
}
"@

# Keystrokes go to whatever window is in front, so refuse to type unless Tandem is the foreground window.
function EnsureForeground($focusElement = $null) {
    if (-not [Fg]::Bring($proc.MainWindowHandle)) { throw "Tandem is not the foreground window; not sending keys" }
    if ($focusElement) { $focusElement.SetFocus(); Start-Sleep -Milliseconds 150 }
    if ([Fg]::GetForegroundWindow() -ne $proc.MainWindowHandle) { throw "Focus moved away from Tandem; not sending keys" }
}
[Fg]::SetProcessDPIAware() | Out-Null   # UI Automation rectangles and the mouse then both use physical pixels

function PressEnter($focusElement = $null) { EnsureForeground $focusElement; [Fg]::Key(0x0D, $false) }
function PressCtrl([char]$letter) { EnsureForeground; [Fg]::Key([uint16][char]::ToUpper($letter), $true) }
function PressCtrlShift([char]$letter) { EnsureForeground; [Fg]::CtrlShift([uint16][char]::ToUpper($letter)) }
function TypeAndEnter([string]$text) { EnsureForeground; [Fg]::Text($text); Start-Sleep -Milliseconds 100; [Fg]::Key(0x0D, $false) }

# ---------------------------------------------------------------- run
$exePath = (Resolve-Path $Exe).Path
Write-Host "Tandem: $exePath"
Write-Host "Fixture: $fixture"

# Isolated profile: the test never reads or overwrites the user's real session.
$dataDir = "$fixture-data"
$env:TANDEM_DATA_DIR = $dataDir

function Launch([string]$folder) {
    $script:proc = if ($folder) { Start-Process $exePath -ArgumentList "`"$folder`"" -PassThru } else { Start-Process $exePath -PassThru }
    if (-not (WaitFor { $script:proc.Refresh(); $script:proc.MainWindowHandle -ne 0 } 15000)) { throw "Window did not appear" }
    $script:window = $UIA::FromHandle($script:proc.MainWindowHandle)
}

function TabCount {
    $script:window.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::TabItem))).Count
}
function BreadcrumbBars {
    @($script:window.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, 'Breadcrumb'))) | ForEach-Object { $_ })
}
function LastCrumbOf($bar) {
    @($bar.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::Button))) | ForEach-Object { $_.Current.Name })[-1]
}

Launch $fixture
try {
    $fixtureName = Split-Path $fixture -Leaf

    Write-Host "`nListing and sorting"
    $expected = @('alpha', 'beta', (Shown 'big.txt'), (Shown 'file2.txt'), (Shown 'file10.txt'))
    if ($showHidden) { $expected = @('alpha', 'beta', (Shown 'big.txt'), (Shown 'file2.txt'), (Shown 'file10.txt'), (Shown 'hidden.txt')) }
    $ok = WaitFor { (ListNames) -join '|' -eq ($expected -join '|') }
    Check 'folders first, natural name order, hidden files follow Explorer setting' $ok "got: $((ListNames) -join ', ')"
    Check 'breadcrumb shows the folder' ((LastCrumb) -eq $fixtureName) "got: $(LastCrumb)"

    Invoke-Named 'Size'
    $bySize = @('alpha', 'beta', (Shown 'big.txt'), (Shown 'file10.txt'), (Shown 'file2.txt'))
    $ok = WaitFor { ((ListNames) | Where-Object { $_ -ne (Shown 'hidden.txt') }) -join '|' -eq ($bySize -join '|') }
    Check 'click Size: largest first, folders still first' $ok "got: $((ListNames) -join ', ')"
    Invoke-Named 'Name'
    $ok = WaitFor { (ListNames)[2] -eq (Shown 'big.txt') -and (ListNames)[3] -eq (Shown 'file2.txt') }
    Check 'click Name: back to name order' $ok "got: $((ListNames) -join ', ')"

    Write-Host "`nColumns"
    # Row children: icon image, name text, date text, ... -> the second Text is the date.
    function DateColumnLeft {
        $texts = (ListItems)[0].FindAll($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::Text)))
        $texts[1].Current.BoundingRectangle.Left
    }
    $header = (FindByName 'Name' $CT::Button).Current.BoundingRectangle
    $before = DateColumnLeft
    EnsureForeground
    [Fg]::Drag([int]$header.Right, [int]($header.Top + $header.Height / 2), [int]$header.Right + 60, [int]($header.Top + $header.Height / 2))
    $ok = WaitFor { (DateColumnLeft) - $before -gt 40 } 2000
    Check 'dragging a column edge resizes the visible rows' $ok "date column moved $((DateColumnLeft) - $before) px"
    Check 'dragging a column edge does not sort' ((ListNames)[0] -eq 'alpha') "first row: $((ListNames)[0])"

    Write-Host "`nLive updates"
    [IO.File]::WriteAllText("$fixture\created-later.txt", 'x')
    $ok = WaitFor { (ListNames) -contains (Shown 'created-later.txt') } 3000
    Check 'a file created by another program appears' $ok
    Remove-Item "$fixture\created-later.txt"
    $ok = WaitFor { (ListNames) -notcontains (Shown 'created-later.txt') } 3000
    Check 'a deleted file disappears' $ok

    Write-Host "`nOpening folders, Up, Back, Forward"
    $alpha = ListItems | Where-Object { $_.Current.Name -eq 'alpha' }
    $alpha.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    PressEnter $alpha
    $ok = WaitFor { (LastCrumb) -eq 'alpha' }
    Check 'Enter on a folder opens it' $ok "breadcrumb: $((Crumbs) -join ' > ')"
    $ok = WaitFor { $null -ne (FindByName 'This folder is empty.') }
    Check 'empty folder says so' $ok

    Invoke-Named 'Up'
    $ok = WaitFor { (LastCrumb) -eq $fixtureName -and (SelectedNames) -contains 'alpha' }
    Check 'Up returns to the parent and re-selects the folder you came from' $ok "selected: $((SelectedNames) -join ', ')"

    Invoke-Named 'Back'
    $ok = WaitFor { (LastCrumb) -eq 'alpha' }
    Check 'Back' $ok
    Invoke-Named 'Forward'
    $ok = WaitFor { (LastCrumb) -eq $fixtureName }
    Check 'Forward' $ok

    Write-Host "`nAddress bar"
    PressCtrl 'L'
    Start-Sleep -Milliseconds 300
    TypeAndEnter "$fixture\beta"
    $ok = WaitFor { (LastCrumb) -eq 'beta' }
    Check 'Ctrl+L, type a path, Enter' $ok "breadcrumb: $((Crumbs) -join ' > ')"
    PressCtrl 'L'
    Start-Sleep -Milliseconds 300
    TypeAndEnter "$fixture\does-not-exist"
    $ok = WaitFor { $null -ne (FindByName 'Folder not found') }
    Check 'a wrong path shows "Folder not found" and stays put' ($ok -and (LastCrumb) -eq 'beta')

    Write-Host "`nTabs"
    $tabsBefore = TabCount
    PressCtrl 'T'
    $ok = WaitFor { (TabCount) -eq $tabsBefore + 1 -and $null -ne (FindByName 'Pinned and recent' $CT::Text) }
    Check 'Ctrl+T opens a new tab on the Home page' $ok "tabs: $(TabCount)"
    PressCtrl 'W'
    $ok = WaitFor { (TabCount) -eq $tabsBefore -and (LastCrumb) -eq 'beta' }
    Check 'Ctrl+W closes it and returns to the previous tab' $ok "tabs: $(TabCount), at: $(LastCrumb)"
    PressCtrlShift 'T'
    $ok = WaitFor { (TabCount) -eq $tabsBefore + 1 }
    Check 'Ctrl+Shift+T reopens the closed tab' $ok
    PressCtrl 'W'
    WaitFor { (TabCount) -eq $tabsBefore } | Out-Null

    Write-Host "`nDual pane"
    Invoke-Named 'Up'                                # back to the fixture folder, which has files to focus
    WaitFor { (LastCrumb) -eq $fixtureName } | Out-Null
    $toggle = FindByName 'Dual pane' $CT::Button
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $ok = WaitFor { (BreadcrumbBars).Count -eq 2 -and (LastCrumbOf (BreadcrumbBars)[1]) -eq $fixtureName }
    Check 'the Dual pane button opens a second pane at the same folder' $ok "panes: $((BreadcrumbBars).Count)"

    $leftEdge = (BreadcrumbBars)[0].Current.BoundingRectangle.Right
    $leftRow = (ListItems)[0]                     # first List in the tree = left pane
    EnsureForeground $leftRow
    [Fg]::Key(0x09, $false)                      # Tab
    $ok = WaitFor { [System.Windows.Automation.AutomationElement]::FocusedElement.Current.BoundingRectangle.Left -gt $leftEdge }
    Check 'Tab in the file list moves to the other pane' $ok

    $desktop = FindByName 'Desktop' $CT::ListItem
    $desktop.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $ok = WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq 'Desktop' -and (LastCrumbOf (BreadcrumbBars)[0]) -eq $fixtureName }
    Check 'the sidebar opens folders in the active (right) pane' $ok

    Write-Host "`nSession restore"
    $null = $proc.CloseMainWindow()
    $ok = $proc.WaitForExit(5000)
    Check 'closing the window exits cleanly' $ok
    Check 'the session was saved' (Test-Path "$dataDir\session.json")
    Launch $null
    $ok = WaitFor { (BreadcrumbBars).Count -eq 2 -and (LastCrumbOf (BreadcrumbBars)[0]) -eq $fixtureName -and (LastCrumbOf (BreadcrumbBars)[1]) -eq 'Desktop' } 8000
    Check 'restarting restores both panes and their folders' $ok "panes: $((BreadcrumbBars).Count)"
    $toggle = FindByName 'Dual pane' $CT::Button
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $ok = WaitFor { (BreadcrumbBars).Count -eq 1 }
    Check 'the Dual pane button closes the second pane again' $ok

    Write-Host "`nSidebar"
    $homeItem = FindByName 'Home' $CT::ListItem
    $homeItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $ok = WaitFor { $null -ne (FindByName 'Pinned and recent' $CT::Text) -and -not (FindByName 'Up' $CT::Button).Current.IsEnabled }
    Check 'selecting Home in the sidebar shows the drives page' $ok
}
finally {
    if ($proc -and -not $proc.HasExited) { Stop-Process -Id $proc.Id }
    Start-Sleep -Milliseconds 300
    (Get-Item "$fixture\hidden.txt" -Force).Attributes = 'Normal'
    Remove-Item $fixture -Recurse -Force
    if ($script:failures -gt 0) {
        # Keep Tandem's own log of the failed run for diagnosis.
        Copy-Item "$dataDir\logs" "$env:TEMP\tandem-smoke-logs" -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "Tandem log kept in $env:TEMP\tandem-smoke-logs"
    }
    Remove-Item $dataDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
if ($script:failures -eq 0) { Write-Host "All checks passed." -ForegroundColor Green; exit 0 }
Write-Host "$($script:failures) check(s) failed." -ForegroundColor Red
exit 1
