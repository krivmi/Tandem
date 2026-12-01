# Generates src/Tandem.App/Assets/Tandem.ico: two rounded "panes" side by side with a
# chevron pointing from left to right. Run with Windows PowerShell (uses System.Drawing).
param([string]$Out = "$PSScriptRoot\..\src\Tandem.App\Assets\Tandem.ico")

Add-Type -AssemblyName System.Drawing

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $m = $s * 0.06; $gap = [Math]::Max(1, $s * 0.07)
    $w = ($s - 2 * $m - $gap) / 2; $h = $s - 2 * $m; $r = [Math]::Max(1, $s * 0.12)

    $left = New-RoundedRect $m $m $w $h $r
    $right = New-RoundedRect ($m + $w + $gap) $m $w $h $r

    $b1 = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(255, 0x3A, 0x96, 0xDD)), ([System.Drawing.Color]::FromArgb(255, 0x00, 0x5F, 0xB8))
    $b2 = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(255, 0x8C, 0xDB, 0xFF)), ([System.Drawing.Color]::FromArgb(255, 0x4C, 0xB4, 0xEA))
    $g.FillPath($b1, $left)
    $g.FillPath($b2, $right)

    # Chevron crossing from the left pane into the right one.
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([Math]::Max(1.5, $s * 0.09))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $cx = $s / 2; $cy = $s / 2; $a = $s * 0.16
    $g.DrawLines($pen, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($cx - $a * 0.6), ($cy - $a)),
        (New-Object System.Drawing.PointF ($cx + $a * 0.6), $cy),
        (New-Object System.Drawing.PointF ($cx - $a * 0.6), ($cy + $a))))

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($s in $sizes) { ,(New-IconPng $s) }

# ICO container with PNG-compressed entries (supported since Windows Vista).
$fs = [System.IO.File]::Create((Resolve-Path -LiteralPath (Split-Path $Out) | ForEach-Object { Join-Path $_ (Split-Path $Out -Leaf) }))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$len); $bw.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Dispose()
Write-Output "Wrote $Out"

# PNG copies for use inside the UI (title bar and placeholders).
$assets = Split-Path (Resolve-Path -LiteralPath $Out)
foreach ($s in 32, 256) {
    [System.IO.File]::WriteAllBytes((Join-Path $assets "Tandem-$s.png"), $pngs[[Array]::IndexOf($sizes, $s)])
}
Write-Output "Wrote Tandem-32.png and Tandem-256.png"
