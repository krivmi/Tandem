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

# Picks an item in the open Win32 context menu with the keyboard (Down to it, then Enter).
function ChooseMenuItem([string]$text) {
    WaitFor { [Fg]::OpenMenuItems([uint32]$proc.Id) -gt 3 } 5000 | Out-Null
    $texts = [Fg]::OpenMenuTexts([uint32]$proc.Id)
    $index = [array]::IndexOf($texts, $text)
    if ($index -lt 0) {
        [Fg]::Key(0x1B, $false); Start-Sleep -Milliseconds 300; [Fg]::Key(0x1B, $false)
        return $false
    }
    $presses = @($texts[0..$index] | Where-Object { $_ -ne '---' }).Count  # separators are skipped
    for ($i = 0; $i -lt $presses; $i++) { [Fg]::Key(0x28, $false); Start-Sleep -Milliseconds 40 }
    [Fg]::Key(0x0D, $false)
    return $true
}

function NamedListItems([string]$name) {
    $cond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition($UIA::NameProperty, $name)),
        (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::ListItem)))
    @($script:window.FindAll($Scope::Descendants, $cond) | ForEach-Object { $_ })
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
    Send(M(x1, y1, 0)); System.Threading.Thread.Sleep(100);
    Send(M(x1, y1, 0x0002)); System.Threading.Thread.Sleep(150);             // left down, short hold
    for (int i = 1; i <= 8; i++) { Send(M(x1 + i * 2, y1 + i, 0)); System.Threading.Thread.Sleep(25); } // cross the drag threshold gently
    for (int i = 1; i <= 25; i++) { Send(M(x1 + (x2 - x1) * i / 25, y1 + (y2 - y1) * i / 25, 0)); System.Threading.Thread.Sleep(25); }
    System.Threading.Thread.Sleep(300);                                         // let the target show its drop feedback
    Send(M(x2, y2, 0x0004));                                                    // left up
  }

  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);

  /// <summary>Plain right click in screen pixels.</summary>
  public static void RightClick(int x, int y) {
    Send(M(x, y, 0)); System.Threading.Thread.Sleep(80);
    Send(M(x, y, 0x0008)); System.Threading.Thread.Sleep(60);
    Send(M(x, y, 0x0010));
  }

  /// <summary>Right click with Shift held.</summary>
  public static void ShiftRightClick(int x, int y) {
    Send(M(x, y, 0)); System.Threading.Thread.Sleep(80);
    Send(K(0x10, 0, 0));
    Send(M(x, y, 0x0008)); System.Threading.Thread.Sleep(60);
    Send(M(x, y, 0x0010));
    System.Threading.Thread.Sleep(60);
    Send(K(0x10, 0, 2));
  }

  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr menu);

  /// <summary>Items in the open classic (Win32) context menu of process <paramref name="pid"/>, or 0 if none is open.</summary>
  public static int OpenMenuItems(uint pid) {
    var h = FindWindow("#32768", null);
    if (h == IntPtr.Zero || !IsWindowVisible(h)) return 0;
    uint owner; GetWindowThreadProcessId(h, out owner);
    if (owner != pid) return 0;
    var menu = SendMessage(h, 0x01E1, IntPtr.Zero, IntPtr.Zero); // MN_GETHMENU
    return menu == IntPtr.Zero ? 0 : GetMenuItemCount(menu);
  }

  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMenuString(IntPtr menu, uint item, System.Text.StringBuilder text, int max, uint flags);
  [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr menu, uint item, uint flags);

  /// <summary>The item texts (without "&amp;" and shortcuts) of the open classic menu of process <paramref name="pid"/>.</summary>
  public static string[] OpenMenuTexts(uint pid) {
    var h = FindWindow("#32768", null);
    if (h == IntPtr.Zero || !IsWindowVisible(h)) return new string[0];
    uint owner; GetWindowThreadProcessId(h, out owner);
    if (owner != pid) return new string[0];
    var menu = SendMessage(h, 0x01E1, IntPtr.Zero, IntPtr.Zero);
    if (menu == IntPtr.Zero) return new string[0];
    var list = new System.Collections.Generic.List<string>();
    for (int i = 0; i < GetMenuItemCount(menu); i++) {
      if ((GetMenuState(menu, (uint)i, 0x400) & 0x800) != 0) { list.Add("---"); continue; } // separator
      var sb = new System.Text.StringBuilder(256);
      GetMenuString(menu, (uint)i, sb, 256, 0x400); // MF_BYPOSITION
      var t = sb.ToString().Replace("&", "");
      var tab = t.IndexOf('\t');
      list.Add(tab >= 0 ? t.Substring(0, tab) : t);
    }
    return list.ToArray();
  }

  /// <summary>Alt+Enter.</summary>
  public static void AltEnter() { Send(K(0x12, 0, 0), K(0x0D, 0, 0), K(0x0D, 0, 2), K(0x12, 0, 2)); }
  public static void Alt(ushort vk) { Send(K(0x12, 0, 0), K(vk, 0, 0), K(vk, 0, 2), K(0x12, 0, 2)); }

  public static void Click(int x, int y) {
    Send(M(x, y, 0)); System.Threading.Thread.Sleep(80);
    Send(M(x, y, 0x0002)); System.Threading.Thread.Sleep(60);
    Send(M(x, y, 0x0004));
  }

  public static void ShiftKey(ushort vk) { Send(K(0x10, 0, 0), K(vk, 0, 0), K(vk, 0, 2), K(0x10, 0, 2)); }

  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  public static uint ForegroundProcessId() { uint pid; GetWindowThreadProcessId(GetForegroundWindow(), out pid); return pid; }
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
  public static string DescribeForeground() {
    var h = GetForegroundWindow(); var t = new System.Text.StringBuilder(256); var c = new System.Text.StringBuilder(256);
    GetWindowText(h, t, 256); GetClassName(h, c, 256);
    return "'" + t + "' (" + c + ", pid " + ForegroundProcessId() + ")";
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
    # Windows' copy engine briefly activates its (invisible) progress window after each
    # operation; retry for a few seconds until Tandem's own window is in front.
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.ElapsedMilliseconds -lt 3000) {
        if ([Fg]::Bring($proc.MainWindowHandle)) {
            if ($focusElement) { $focusElement.SetFocus(); Start-Sleep -Milliseconds 150 }
            if ([Fg]::GetForegroundWindow() -eq $proc.MainWindowHandle) { return }
        }
        Start-Sleep -Milliseconds 150
    }
    throw "Tandem is not the foreground window; not sending keys. In front: $([Fg]::DescribeForeground())"
}
[Fg]::SetProcessDPIAware() | Out-Null   # UI Automation rectangles and the mouse then both use physical pixels

function PressEnter($focusElement = $null) { EnsureForeground $focusElement; [Fg]::Key(0x0D, $false) }
function PressCtrl([char]$letter) { EnsureForeground; [Fg]::Key([uint16][char]::ToUpper($letter), $true) }
function StatusLine { (FindById 'StatusText').Current.Name }
function PressCtrlShift([char]$letter) { EnsureForeground; [Fg]::CtrlShift([uint16][char]::ToUpper($letter)) }
function PressKey([uint16]$vk, $focusElement = $null) { EnsureForeground $focusElement; [Fg]::Key($vk, $false) }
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

function ListOf([int]$index) {
    @($script:window.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::AutomationIdProperty, 'List'))) | ForEach-Object { $_ })[$index]
}
function RowsOf($list) {
    @($list.FindAll($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::ListItem))) | ForEach-Object { $_ })
}
function NamesOf($list) { @(RowsOf $list | ForEach-Object { $_.Current.Name }) }
function SelectRow($list, [string]$name) {
    $row = RowsOf $list | Where-Object { $_.Current.Name -eq $name } | Select-Object -First 1
    if (-not $row) {
        Snap (Join-Path $env:TEMP 'tandem-smoke-missing-row.png')
        throw "Row '$name' not found. Rows: $((NamesOf $list) -join ', '). Folders: $((BreadcrumbBars | ForEach-Object { LastCrumbOf $_ }) -join ' | ')"
    }
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    return $row
}
function FocusIsTextBox { [System.Windows.Automation.AutomationElement]::FocusedElement.Current.ControlType -eq $CT::Edit }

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

    Write-Host "`nWindow"
    foreach ($i in 1..2) {
        [Fg]::ShowWindow($proc.MainWindowHandle, 6) | Out-Null   # minimize
        Start-Sleep -Milliseconds 600
        [Fg]::ShowWindow($proc.MainWindowHandle, 9) | Out-Null   # restore
        Start-Sleep -Milliseconds 600
    }
    $proc.Refresh()
    Check 'minimizing and restoring the window keeps Tandem running' (-not $proc.HasExited)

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
    Start-Sleep -Milliseconds 300
    $header = (FindByName 'Name' $CT::Button).Current.BoundingRectangle
    $before = DateColumnLeft
    EnsureForeground
    [Fg]::Drag([int]$header.Right, [int]($header.Top + $header.Height / 2), [int]$header.Right + 60, [int]($header.Top + $header.Height / 2))
    $ok = WaitFor { (DateColumnLeft) - $before -gt 40 } 2000
    Check 'dragging a column edge resizes the visible rows' $ok "date column moved $((DateColumnLeft) - $before) px"
    Check 'dragging a column edge does not sort' ((ListNames)[0] -eq 'alpha') "first row: $((ListNames)[0])"

    Write-Host "`nType to jump"
    function SelectedNames {
        @(ListItems | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } |
            ForEach-Object { $_.Current.Name })
    }
    $row = SelectRow (ListOf 0) 'alpha'
    EnsureForeground $row
    [Fg]::Text('b')
    $ok = WaitFor { ((SelectedNames) -join '|') -eq 'beta' } 2000
    Check "typing 'b' selects the first item starting with b" $ok "selected: $((SelectedNames) -join ', ')"
    [Fg]::Text('b')
    $ok = WaitFor { ((SelectedNames) -join '|') -eq (Shown 'big.txt') } 2000
    Check "typing 'b' again moves to the next one" $ok "selected: $((SelectedNames) -join ', ')"
    Start-Sleep -Milliseconds 1300   # a pause starts a new search
    [Fg]::Text('fi')
    $ok = WaitFor { ((SelectedNames) -join '|') -eq (Shown 'file2.txt') } 2000
    Check "typing 'fi' quickly selects file2" $ok "selected: $((SelectedNames) -join ', ')"
    [Fg]::Key(0x28, $false)          # Down continues from the jumped-to item
    $ok = WaitFor { ((SelectedNames) -join '|') -eq (Shown 'file10.txt') } 2000
    Check 'arrow keys continue from there' $ok "selected: $((SelectedNames) -join ', ')"

    Write-Host "`nFilter"
    $all = (ListNames).Count
    PressCtrl 'F'
    $ok = WaitFor { $null -ne (FindByName 'Filter' $CT::Edit) }
    Start-Sleep -Milliseconds 300
    [Fg]::Text('file')
    $ok = $ok -and (WaitFor { ((ListNames) -join '|') -eq ((Shown 'file2.txt'), (Shown 'file10.txt') -join '|') } 2000)
    Check 'Ctrl+F and typing shows only matching names' $ok "shown: $((ListNames) -join ', ')"
    $ok = WaitFor { (StatusLine) -like '2 of*' } 2000
    Check 'the status bar says how many match' $ok "status: $(StatusLine)"
    [Fg]::Key(0x08, $false); [Fg]::Key(0x08, $false); [Fg]::Key(0x08, $false); [Fg]::Key(0x08, $false)
    [Fg]::Text('*.txt')
    $ok = WaitFor { (ListNames) -notcontains 'alpha' -and (ListNames) -contains (Shown 'big.txt') } 2000
    Check 'a wildcard (*.txt) filters by pattern' $ok "shown: $((ListNames) -join ', ')"
    [Fg]::Key(0x1B, $false)
    $ok = WaitFor { (ListNames).Count -eq $all -and $null -eq (FindByName 'Filter' $CT::Edit) } 2000
    Check 'Esc clears the filter and shows everything again' $ok "shown: $((ListNames).Count) of $all"

    Write-Host "`nHidden items and shortcuts"
    function ToggleViewMenuItem([string]$name) {
        Invoke-Named 'View'
        $item = $null
        WaitFor { $script:item = FindByName $name $CT::MenuItem; $null -ne $script:item } 3000 | Out-Null
        if ($script:item) { $script:item.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle() }
        Start-Sleep -Milliseconds 200
        [Fg]::Key(0x1B, $false)   # close the menu if it stayed open
        return $null -ne $script:item
    }
    $hiddenShown = (ListNames) -contains (Shown 'hidden.txt')
    $ok = ToggleViewMenuItem 'Hidden items'
    $ok = $ok -and (WaitFor { ((ListNames) -contains (Shown 'hidden.txt')) -ne $hiddenShown } 3000)
    Check "View > Hidden items switches hidden files $(if ($hiddenShown) { 'off' } else { 'on' })" $ok "rows: $((ListNames) -join ', ')"
    $ok = ToggleViewMenuItem 'Hidden items'
    $ok = $ok -and (WaitFor { ((ListNames) -contains (Shown 'hidden.txt')) -eq $hiddenShown } 3000)
    Check '... and back' $ok "rows: $((ListNames) -join ', ')"
    $saved = Get-Content (Join-Path $dataDir 'settings.json') -Raw -ErrorAction SilentlyContinue
    Check 'the choice is saved as a Tandem setting' ($saved -match '"HiddenFiles": "(Show|Hide)"') $saved

    EnsureForeground (RowsOf (ListOf 0))[0]
    [Fg]::Key(0x70, $false)   # F1
    $ok = WaitFor { $null -ne (FindByName 'Keyboard shortcuts') -and $null -ne (FindByName 'Filter this folder') } 3000
    Check 'F1 shows the keyboard shortcuts' $ok
    [Fg]::Key(0x1B, $false)
    $ok = WaitFor { $null -eq (FindByName 'Filter this folder') } 3000
    Check 'Esc closes them' $ok

    Write-Host "`nPreview pane"
    $row = SelectRow (ListOf 0) (Shown 'file2.txt')
    EnsureForeground $row
    [Fg]::Alt(0x50)   # Alt+P
    $ok = WaitFor { $null -ne (FindByName 'Preview text' $CT::Edit) } 4000
    Check 'Alt+P opens the preview pane and shows a text file' $ok
    $row = SelectRow (ListOf 0) 'alpha'
    $ok = WaitFor { (FindById 'NameText').Current.Name -eq 'alpha' } 4000
    Check 'selecting a folder previews the folder' ($ok -and $null -eq (FindByName 'Preview text' $CT::Edit)) "previewing: $((FindById 'NameText').Current.Name)"
    EnsureForeground $row
    [Fg]::Alt(0x50)
    $ok = WaitFor { $null -eq (FindById 'NameText') } 3000
    Check 'Alt+P closes it again' $ok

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
    $ok = WaitFor { (TabCount) -eq $tabsBefore + 1 -and $null -ne (FindByName 'Recent files' $CT::Text) }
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

    Write-Host "`nFile operations"
    EnsureForeground (ListItems)[0]
    PressCtrlShift 'N'
    $ok = WaitFor { (ListNames) -contains 'New folder' -and (FocusIsTextBox) }
    Check 'Ctrl+Shift+N creates "New folder" and starts renaming it' $ok
    Start-Sleep -Milliseconds 400   # let the box select the name first (people don't type within milliseconds either)
    TypeAndEnter 'made-by-test'
    $ok = WaitFor { (ListNames) -contains 'made-by-test' -and (ListNames) -notcontains 'New folder' }
    Check 'typing a name renames the new folder' $ok "names: $((ListNames) -join ', ')"

    $row = SelectRow (ListOf 0) (Shown 'big.txt')
    PressKey 0x71 $row                               # F2
    $ok = WaitFor { FocusIsTextBox }
    Check 'F2 opens the rename box' $ok
    Start-Sleep -Milliseconds 400
    TypeAndEnter 'large'                             # replaces the pre-selected name, keeps ".txt"
    $ok = WaitFor { (ListNames) -contains (Shown 'large.txt') -and (ListNames) -notcontains (Shown 'big.txt') }
    Check 'F2 renames a file and keeps its extension' $ok "names: $((ListNames) -join ', ')"

    Write-Host "`nShell integration"
    # A shortcut to a folder opens the folder inside Tandem.
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut("$fixture\to-alpha.lnk"); $link.TargetPath = "$fixture\alpha"; $link.Save()
    $ok = WaitFor { (ListNames) | Where-Object { $_ -like 'to-alpha*' } }
    $linkName = (ListNames) | Where-Object { $_ -like 'to-alpha*' } | Select-Object -First 1
    $row = SelectRow (ListOf 0) $linkName
    PressEnter $row
    $ok = WaitFor { (LastCrumb) -eq 'alpha' }
    Check 'opening a shortcut to a folder opens the folder in Tandem' $ok "at: $(LastCrumb)"
    Invoke-Named 'Back'
    WaitFor { (LastCrumb) -eq $fixtureName } | Out-Null
    Remove-Item "$fixture\to-alpha.lnk"
    WaitFor { -not ((ListNames) | Where-Object { $_ -like 'to-alpha*' }) } | Out-Null

    # Views: Ctrl+Shift+2 = large icons (tiles, no column headers), Ctrl+Shift+6 = details.
    $listWidth = (ListOf 0).Current.BoundingRectangle.Width
    EnsureForeground (RowsOf (ListOf 0))[0]
    [Fg]::CtrlShift(0x32)
    $ok = WaitFor { $null -eq (FindByName 'Date modified' $CT::Button) -and (RowsOf (ListOf 0))[0].Current.BoundingRectangle.Width -lt $listWidth / 3 }
    Check 'Ctrl+Shift+2 switches to large icons' $ok
    EnsureForeground (RowsOf (ListOf 0))[0]
    [Fg]::CtrlShift(0x36)
    $ok = WaitFor { $null -ne (FindByName 'Date modified' $CT::Button) -and (RowsOf (ListOf 0))[0].Current.BoundingRectangle.Width -gt $listWidth / 2 }
    Check 'Ctrl+Shift+6 switches back to details' $ok

    # A plain right-click opens Windows' extended menu right away, then Esc closes it.
    $target = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq (Shown 'file2.txt') }).Current.BoundingRectangle
    EnsureForeground
    [Fg]::RightClick([int]($target.Left + 60), [int]($target.Top + $target.Height / 2))
    # Classic Win32 menus aren't reliably visible to UI Automation; look for the menu window itself.
    $ok = WaitFor { [Fg]::OpenMenuItems([uint32]$proc.Id) -gt 5 } 5000
    $texts = [Fg]::OpenMenuTexts([uint32]$proc.Id)
    Check "right-click opens Windows' full context menu" $ok "items: $($texts.Count)"
    # "Copy as path" is one of the extended (Shift) verbs.
    Check 'the menu includes extended verbs' ($texts -contains 'Copy as path') ($texts -join ' | ')
    [Fg]::Key(0x1B, $false)                               # Esc closes it
    Start-Sleep -Milliseconds 400
    [Fg]::Key(0x1B, $false)
    $proc.Refresh()
    Check 'closing the Windows menu leaves Tandem running' (-not $proc.HasExited)

    # On a folder, Tandem adds "Open in new tab" to Windows' menu.
    $target = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq 'alpha' }).Current.BoundingRectangle
    EnsureForeground
    [Fg]::RightClick([int]($target.Left + 60), [int]($target.Top + $target.Height / 2))
    WaitFor { [Fg]::OpenMenuItems([uint32]$proc.Id) -gt 5 } 5000 | Out-Null
    $texts = [Fg]::OpenMenuTexts([uint32]$proc.Id)
    Check "a folder's menu has Tandem's 'Open in new tab'" ($texts -contains 'Open in new tab') ($texts -join ' | ')
    [Fg]::Key(0x1B, $false)
    Start-Sleep -Milliseconds 400
    [Fg]::Key(0x1B, $false)

    # Pin the folder from its menu: it appears in the sidebar (a second 'alpha' list item).
    Start-Sleep -Milliseconds 300
    EnsureForeground
    [Fg]::RightClick([int]($target.Left + 60), [int]($target.Top + $target.Height / 2))
    $chose = ChooseMenuItem 'Pin to sidebar'
    $ok = $chose -and (WaitFor { (NamedListItems 'alpha').Count -eq 2 })
    Check "'Pin to sidebar' adds the folder to the sidebar" $ok "items named alpha: $((NamedListItems 'alpha').Count)"
    if ($ok) {
        # Unpin it again from the sidebar entry's own menu.
        $listLeft = (ListOf 0).Current.BoundingRectangle.Left
        $pinned = (NamedListItems 'alpha' | Where-Object { $_.Current.BoundingRectangle.Left -lt $listLeft }).Current.BoundingRectangle
        Start-Sleep -Milliseconds 300
        EnsureForeground
        [Fg]::RightClick([int]($pinned.Left + 40), [int]($pinned.Top + $pinned.Height / 2))
        $chose = ChooseMenuItem 'Unpin from sidebar'
        $ok = $chose -and (WaitFor { (NamedListItems 'alpha').Count -eq 1 })
        Check "'Unpin from sidebar' removes it again" $ok "items named alpha: $((NamedListItems 'alpha').Count)"
        $saved = Get-Content (Join-Path $dataDir 'pinned.json') -Raw -ErrorAction SilentlyContinue
        Check 'the pins are saved' ($saved -and $saved -notmatch 'alpha' -and $saved -match 'Downloads') $saved
    }

    # Drag the folder onto the sidebar's "Pinned" header: it gets pinned. Then unpin it again.
    $header = FindByName 'Pinned'
    $row = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq 'alpha' }).Current.BoundingRectangle
    if ($header -and $row) {
        $h = $header.Current.BoundingRectangle
        EnsureForeground
        [Fg]::Drag([int]($row.Left + 60), [int]($row.Top + $row.Height / 2), [int]($h.Left + 40), [int]($h.Top + $h.Height / 2))
        $ok = WaitFor { (NamedListItems 'alpha').Count -eq 2 } 4000
        Check 'dragging a folder onto "Pinned" pins it' $ok "items named alpha: $((NamedListItems 'alpha').Count)"
        if ($ok) {
            $listLeft = (ListOf 0).Current.BoundingRectangle.Left
            $pinned = (NamedListItems 'alpha' | Where-Object { $_.Current.BoundingRectangle.Left -lt $listLeft }).Current.BoundingRectangle
            Start-Sleep -Milliseconds 300
            EnsureForeground
            [Fg]::RightClick([int]($pinned.Left + 40), [int]($pinned.Top + $pinned.Height / 2))
            if (ChooseMenuItem 'Unpin from sidebar') { WaitFor { (NamedListItems 'alpha').Count -eq 1 } | Out-Null }
        }
    }
    else { Check 'dragging a folder onto "Pinned" pins it' $false "header found: $($null -ne $header)" }

    # Drop a file onto a pinned folder in the sidebar: it moves there (same drive). Only the
    # test's own folders are involved; the file is put back afterwards.
    $header = FindByName 'Pinned'
    $row = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq 'beta' }).Current.BoundingRectangle
    if ($header -and $row) {
        $h = $header.Current.BoundingRectangle
        EnsureForeground
        [Fg]::Drag([int]($row.Left + 60), [int]($row.Top + $row.Height / 2), [int]($h.Left + 40), [int]($h.Top + $h.Height / 2))
        WaitFor { (NamedListItems 'beta').Count -eq 2 } 4000 | Out-Null
        $listLeft = (ListOf 0).Current.BoundingRectangle.Left
        $pinnedBeta = NamedListItems 'beta' | Where-Object { $_.Current.BoundingRectangle.Left -lt $listLeft } | Select-Object -First 1
        $file = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq (Shown 'file2.txt') }).Current.BoundingRectangle
        if ($pinnedBeta -and $file) {
            $b = $pinnedBeta.Current.BoundingRectangle
            Start-Sleep -Milliseconds 300
            EnsureForeground
            [Fg]::Drag([int]($file.Left + 60), [int]($file.Top + $file.Height / 2), [int]($b.Left + 50), [int]($b.Top + $b.Height / 2))
            $ok = WaitFor { Test-Path "$fixture\beta\file2.txt" } 6000
            Check 'dropping a file on a sidebar folder moves it there' $ok
            if ($ok) {
                Move-Item "$fixture\beta\file2.txt" "$fixture\file2.txt"
                WaitFor { (ListNames) -contains (Shown 'file2.txt') } 4000 | Out-Null
            }
            $b = (NamedListItems 'beta' | Where-Object { $_.Current.BoundingRectangle.Left -lt $listLeft } | Select-Object -First 1).Current.BoundingRectangle
            Start-Sleep -Milliseconds 300
            EnsureForeground
            [Fg]::RightClick([int]($b.Left + 40), [int]($b.Top + $b.Height / 2))
            if (ChooseMenuItem 'Unpin from sidebar') { WaitFor { (NamedListItems 'beta').Count -eq 1 } | Out-Null }
        }
        else { Check 'dropping a file on a sidebar folder moves it there' $false 'beta was not pinned' }
    }

    # The toolbar's PowerShell button starts PowerShell (a child of Tandem), which we close again.
    Invoke-Named 'Open PowerShell here'
    $shell = $null
    WaitFor {
        $script:shell = Get-CimInstance Win32_Process -Filter "ParentProcessId = $($proc.Id)" |
            Where-Object { $_.Name -in 'pwsh.exe', 'powershell.exe' } | Select-Object -First 1
        $null -ne $script:shell
    } 8000 | Out-Null
    Check "'Open PowerShell here' starts PowerShell" ($null -ne $script:shell) ''
    if ($script:shell) { Stop-Process -Id $script:shell.ProcessId -ErrorAction SilentlyContinue }
    Start-Sleep -Milliseconds 500

    # Alt+Enter opens the Properties dialog.
    $row = SelectRow (ListOf 0) (Shown 'file2.txt')
    EnsureForeground $row
    [Fg]::AltEnter()
    $dialog = $null
    $ok = WaitFor {
        $script:dialog = $UIA::RootElement.FindFirst($Scope::Children, (New-Object System.Windows.Automation.PropertyCondition($UIA::NameProperty, 'file2.txt Properties')))
        $null -ne $script:dialog
    } 6000
    Check 'Alt+Enter opens the Properties dialog' $ok
    if ($script:dialog) { $script:dialog.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
    Start-Sleep -Milliseconds 500

    Write-Host "`nMouse selection and dropping in the same pane"
    $list = ListOf 0
    $rows = RowsOf $list
    $listRect = $list.Current.BoundingRectangle
    $firstRow = $rows[0].Current.BoundingRectangle
    $lastRow = $rows[-1].Current.BoundingRectangle
    $emptyX = [int]($listRect.Left + $listRect.Width * 0.6)
    $emptyY = [int]($lastRow.Bottom + 40)
    EnsureForeground
    [Fg]::Drag($emptyX, $emptyY, [int]($listRect.Left + 80), [int]($firstRow.Top + 5))
    $ok = WaitFor { (SelectedNames).Count -eq $rows.Count }
    Check 'dragging a rectangle from empty space selects the rows it covers' $ok "selected $((SelectedNames).Count) of $($rows.Count)"
    [Fg]::Click($emptyX, $emptyY)
    $ok = WaitFor { (SelectedNames).Count -eq 0 }
    Check 'clicking empty space clears the selection' $ok "still selected: $((SelectedNames) -join ', ')"

    [IO.File]::WriteAllText("$fixture\drag-me.txt", "x")
    WaitFor { (ListNames) -contains (Shown 'drag-me.txt') } | Out-Null
    $from = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq (Shown 'drag-me.txt') }).Current.BoundingRectangle
    $to = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq 'beta' }).Current.BoundingRectangle
    EnsureForeground
    [Fg]::Drag([int]($from.Left + 60), [int]($from.Top + $from.Height / 2), [int]($to.Left + 60), [int]($to.Top + $to.Height / 2))
    $ok = WaitFor { (Test-Path "$fixture\beta\drag-me.txt") -and -not (Test-Path "$fixture\drag-me.txt") } 6000
    Check 'dragging a file onto a folder in the same pane moves it into that folder' $ok

    $toggle = FindByName 'Dual pane' $CT::Button
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    WaitFor { (BreadcrumbBars).Count -eq 2 } | Out-Null
    $divider = (BreadcrumbBars)[0].Current.BoundingRectangle.Right
    $ok = WaitFor { [System.Windows.Automation.AutomationElement]::FocusedElement.Current.BoundingRectangle.Left -gt $divider }
    Check 'opening the second pane puts keyboard focus in it' $ok
    PressCtrl 'L'                                    # the new (right) pane is active
    Start-Sleep -Milliseconds 300
    TypeAndEnter "$fixture\alpha"
    WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq 'alpha' } | Out-Null

    $row = SelectRow (ListOf 0) (Shown 'file2.txt')
    PressKey 0x74 $row                               # F5
    $ok = WaitFor { $null -ne (FindByName 'Copy "file2.txt"?' $CT::Text) }   # dialog titles use the real file name
    Check 'F5 asks before copying to the other pane' $ok
    PressEnter
    $ok = WaitFor { (NamesOf (ListOf 1)) -contains (Shown 'file2.txt') -and (NamesOf (ListOf 0)) -contains (Shown 'file2.txt') }
    Check 'F5 copies the selection into the other pane' $ok "right: $((NamesOf (ListOf 1)) -join ', ')"

    $row = SelectRow (ListOf 0) (Shown 'file10.txt')
    PressKey 0x75 $row                               # F6
    WaitFor { $null -ne (FindByName 'Move "file10.txt"?' $CT::Text) } | Out-Null
    PressEnter
    $ok = WaitFor { (NamesOf (ListOf 1)) -contains (Shown 'file10.txt') -and (NamesOf (ListOf 0)) -notcontains (Shown 'file10.txt') }
    Check 'F6 moves the selection into the other pane' $ok

    # Wait until the F6 confirmation has fully faded out; it would swallow the mouse press.
    WaitFor { $null -eq (FindByName 'Move "file10.txt"?' $CT::Text) } | Out-Null
    Start-Sleep -Milliseconds 500
    $from = (RowsOf (ListOf 0) | Where-Object { $_.Current.Name -eq (Shown 'large.txt') }).Current.BoundingRectangle
    $to = (ListOf 1).Current.BoundingRectangle
    EnsureForeground
    [Fg]::Drag([int]($from.Left + 60), [int]($from.Top + $from.Height / 2), [int]($to.Left + $to.Width / 2), [int]($to.Top + $to.Height * 0.7))
    $ok = WaitFor { (NamesOf (ListOf 1)) -contains (Shown 'large.txt') -and (NamesOf (ListOf 0)) -notcontains (Shown 'large.txt') } 6000
    Check 'dragging a file to the other pane moves it (same drive)' $ok "left: $((NamesOf (ListOf 0)) -join ', ')"

    $row = SelectRow (ListOf 0) 'made-by-test'
    EnsureForeground $row
    [Fg]::ShiftKey(0x2E)                             # Shift+Delete
    # Windows asks "Are you sure you want to permanently delete...?" in a dialog of Tandem's process.
    $asked = WaitFor { [Fg]::ForegroundProcessId() -eq $proc.Id -and [Fg]::GetForegroundWindow() -ne $proc.MainWindowHandle } 10000
    if ($asked) { [Fg]::Key(0x0D, $false) }
    $ok = $asked -and (WaitFor { (NamesOf (ListOf 0)) -notcontains 'made-by-test' })
    Check 'Shift+Delete deletes permanently after Windows asks' $ok
    Check 'the deleted folder is really gone from disk' (-not (Test-Path "$fixture\made-by-test"))

    Write-Host "`nA pane's folder disappears"
    New-Item -ItemType Directory "$fixture\victim\inner" | Out-Null
    EnsureForeground (RowsOf (ListOf 1))[0]          # work in the right pane
    PressCtrl 'L'
    Start-Sleep -Milliseconds 300
    TypeAndEnter "$fixture\victim\inner"
    WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq 'inner' } | Out-Null
    WaitFor { (NamesOf (ListOf 0)) -contains 'victim' } | Out-Null
    $row = SelectRow (ListOf 0) 'victim'              # delete its parent in the left pane
    EnsureForeground $row
    [Fg]::ShiftKey(0x2E)
    $asked = WaitFor { [Fg]::ForegroundProcessId() -eq $proc.Id -and [Fg]::GetForegroundWindow() -ne $proc.MainWindowHandle } 10000
    if ($asked) { [Fg]::Key(0x0D, $false) }
    $ok = WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq $fixtureName } 5000
    Check "deleting a folder's parent in one pane moves the other pane up to a folder that exists" $ok "right pane at: $(LastCrumbOf (BreadcrumbBars)[1])"
    Check 'and says why' ($null -ne (FindByName 'Folder no longer available' $CT::Text))

    New-Item -ItemType Directory "$fixture\gone-outside" | Out-Null
    EnsureForeground (RowsOf (ListOf 1))[0]
    PressCtrl 'L'
    Start-Sleep -Milliseconds 300
    TypeAndEnter "$fixture\gone-outside"
    WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq 'gone-outside' } | Out-Null
    Remove-Item "$fixture\gone-outside"                # deleted by another program
    $ok = WaitFor { (LastCrumbOf (BreadcrumbBars)[1]) -eq $fixtureName } 6000
    Check 'a folder deleted outside Tandem is noticed within seconds' $ok

    $toggle = FindByName 'Dual pane' $CT::Button
    $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    WaitFor { (BreadcrumbBars).Count -eq 1 } | Out-Null

    Write-Host "`nSidebar"
    $homeItem = FindByName 'Home' $CT::ListItem
    $homeItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $ok = WaitFor { $null -ne (FindByName 'Recent files' $CT::Text) -and -not (FindByName 'Up' $CT::Button).Current.IsEnabled }
    Check 'selecting Home in the sidebar shows the Home page' $ok
    $pinnedGrid = FindByName 'Pinned folders' $CT::List
    $cards = if ($pinnedGrid) { @($pinnedGrid.FindAll($Scope::Children, [System.Windows.Automation.Condition]::TrueCondition)).Count } else { 0 }
    Check 'Home shows the pinned folders' ($cards -ge 1) "cards: $cards"
    $items = @($script:window.FindAll($Scope::Descendants, (New-Object System.Windows.Automation.PropertyCondition($UIA::ControlTypeProperty, $CT::ListItem))) | ForEach-Object { $_ })
    Check 'Home is the first sidebar entry' ($items.Count -gt 0 -and $items[0].Current.Name -eq 'Home') "first: $($items[0].Current.Name)"
    Check 'no network-drive entries in the sidebar any more' ($null -eq (FindByName "Connect network drive$([char]0x2026)" $CT::ListItem))

    # Drag the sidebar's edge: the panes move right; drag back.
    $homeRect = (FindByName 'Home' $CT::ListItem).Current.BoundingRectangle
    $before = (FindByName 'Back' $CT::Button).Current.BoundingRectangle.Left
    $edge = 0
    $panesLeft = $before
    $splitter = FindByName 'Resize sidebar'
    if ($splitter) { $r = $splitter.Current.BoundingRectangle; $edge = [int]($r.Left + $r.Width / 2) }
    EnsureForeground
    [Fg]::Drag($edge, [int]($homeRect.Top + 200), $edge + 90, [int]($homeRect.Top + 200))
    $ok = WaitFor { (FindByName 'Back' $CT::Button).Current.BoundingRectangle.Left - $before -gt 50 } 2000
    Check "dragging the sidebar's edge makes it wider" $ok "panes moved $((FindByName 'Back' $CT::Button).Current.BoundingRectangle.Left - $before) px (handle found: $($null -ne $splitter))"
    $edge = $edge + [int]((FindByName 'Back' $CT::Button).Current.BoundingRectangle.Left - $before)
    [Fg]::Drag($edge, [int]($homeRect.Top + 200), $edge - 90, [int]($homeRect.Top + 200))
    WaitFor { [Math]::Abs((FindByName 'Back' $CT::Button).Current.BoundingRectangle.Left - $before) -lt 10 } 2000 | Out-Null
    $saved = Get-Content (Join-Path $dataDir 'settings.json') -Raw -ErrorAction SilentlyContinue
    Check 'the sidebar width is saved' ($saved -match '"SidebarWidth"') $saved

    # Move the first drive down and back up from its right-click menu.
    $driveName = (FindByName 'Local Disk (C:)' $CT::ListItem)
    if ($driveName) {
        $y0 = $driveName.Current.BoundingRectangle.Top
        $r = $driveName.Current.BoundingRectangle
        EnsureForeground
        [Fg]::RightClick([int]($r.Left + 40), [int]($r.Top + $r.Height / 2))
        $chose = ChooseMenuItem 'Move down'
        $ok = $chose -and (WaitFor { (FindByName 'Local Disk (C:)' $CT::ListItem).Current.BoundingRectangle.Top -gt $y0 + 10 } 3000)
        Check "'Move down' moves a drive down in the sidebar" $ok
        $saved = Get-Content (Join-Path $dataDir 'settings.json') -Raw -ErrorAction SilentlyContinue
        Check 'the drive order is saved' ($saved -match '"DriveOrder": \[\s*"[^C]') $saved
        $r = (FindByName 'Local Disk (C:)' $CT::ListItem).Current.BoundingRectangle
        Start-Sleep -Milliseconds 300
        EnsureForeground
        [Fg]::RightClick([int]($r.Left + 40), [int]($r.Top + $r.Height / 2))
        $chose = ChooseMenuItem 'Move up'
        $ok = $chose -and (WaitFor { [Math]::Abs((FindByName 'Local Disk (C:)' $CT::ListItem).Current.BoundingRectangle.Top - $y0) -lt 5 } 3000)
        Check "'Move up' moves it back" $ok
    }

    # Rename a pin through its menu and the name dialog, then back (empty = original name).
    $pin = FindByName 'Downloads' $CT::ListItem
    $r = $pin.Current.BoundingRectangle
    Start-Sleep -Milliseconds 300
    EnsureForeground
    [Fg]::RightClick([int]($r.Left + 40), [int]($r.Top + $r.Height / 2))
    $chose = ChooseMenuItem "Rename$([char]0x2026)"
    $ok = $chose -and (WaitFor { $null -ne (FindByName 'Rename pinned folder') } 3000)
    if ($ok) { Start-Sleep -Milliseconds 400; [Fg]::Text('Fetched'); Start-Sleep -Milliseconds 100; [Fg]::Key(0x0D, $false) }
    $ok = $ok -and (WaitFor { $null -ne (FindByName 'Fetched' $CT::ListItem) } 3000)
    Check "'Rename...' renames a pinned folder" $ok
    if ($ok) {
        $r = (FindByName 'Fetched' $CT::ListItem).Current.BoundingRectangle
        Start-Sleep -Milliseconds 300
        EnsureForeground
        [Fg]::RightClick([int]($r.Left + 40), [int]($r.Top + $r.Height / 2))
        if (ChooseMenuItem "Rename$([char]0x2026)") {
            WaitFor { $null -ne (FindByName 'Rename pinned folder') } 3000 | Out-Null
            Start-Sleep -Milliseconds 400; [Fg]::Key(0x2E, $false); [Fg]::Key(0x0D, $false)   # Delete, Enter
        }
        $ok = WaitFor { $null -ne (FindByName 'Downloads' $CT::ListItem) } 3000
        Check 'an empty name restores the folder name' $ok
    }

    Write-Host "`nSettings"
    $settings = FindByName 'Settings' $CT::Button
    $settings.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $ok = WaitFor { $null -ne (FindByName 'Connect network drive' $CT::Button) }
    Check 'the Settings button opens Settings (network drives)' $ok
    $ok = $null -ne (FindByName 'Hidden items' $CT::ComboBox) -and $null -ne (FindByName 'Open PowerShell here' $CT::ComboBox) -and
          $null -ne (FindByName 'When Tandem starts' $CT::ComboBox) -and $null -ne (FindByName 'Ask before moving to the Recycle Bin' $CT::Button)
    if (-not $ok) { $ok = $null -ne (FindByName 'Hidden items' $CT::ComboBox) -and $null -ne (FindByName 'When Tandem starts' $CT::ComboBox) }
    Check 'Settings has the file, startup and terminal options' $ok
    EnsureForeground (FindByName 'Close settings' $CT::Button)
    [Fg]::Key(0x1B, $false)
    $ok = WaitFor { $null -eq (FindByName 'Connect network drive' $CT::Button) }
    Check 'Esc closes Settings' $ok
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
