# Generates assets/app.ico (multi-size, PNG frames) and assets/preview.png.
# Usage:  pwsh tools/make-icon.ps1
Add-Type -AssemblyName System.Drawing

$root   = Split-Path $PSScriptRoot -Parent
$assets = Join-Path $root 'assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'

    # Rounded-square background, green gradient
    $pad = [Math]::Max(0.5, $s * 0.03); $w = $s - 2 * $pad; $r = $w * 0.24
    $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
    $bg.AddArc($pad, $pad, 2*$r, 2*$r, 180, 90)
    $bg.AddArc($pad + $w - 2*$r, $pad, 2*$r, 2*$r, 270, 90)
    $bg.AddArc($pad + $w - 2*$r, $pad + $w - 2*$r, 2*$r, 2*$r, 0, 90)
    $bg.AddArc($pad, $pad + $w - 2*$r, 2*$r, 2*$r, 90, 90)
    $bg.CloseFigure()
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(64, 201, 104)), ([System.Drawing.Color]::FromArgb(24, 128, 56))
    $g.FillPath($grad, $bg)

    # Almond-shaped eye
    $cx = $s / 2; $cy = $s / 2
    $ew = $s * ($(if ($s -le 16) { 0.80 } else { 0.70 })); $eh = $s * ($(if ($s -le 16) { 0.50 } else { 0.42 }))
    $x0 = $cx - $ew / 2; $x1 = $cx + $ew / 2; $k = $eh * 0.667
    $eye = New-Object System.Drawing.Drawing2D.GraphicsPath
    $eye.AddBezier($x0, $cy, $x0 + $ew * 0.28, $cy - $k, $x1 - $ew * 0.28, $cy - $k, $x1, $cy)
    $eye.AddBezier($x1, $cy, $x1 - $ew * 0.28, $cy + $k, $x0 + $ew * 0.28, $cy + $k, $x0, $cy)
    $eye.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $eye)

    # Iris, pupil, highlight
    $ir = $eh * 0.40
    $iris = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(24, 128, 56))
    $g.FillEllipse($iris, $cx - $ir, $cy - $ir, 2*$ir, 2*$ir)
    if ($s -ge 24) {
        $pr = $ir * 0.48
        $pupil = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(10, 50, 24))
        $g.FillEllipse($pupil, $cx - $pr, $cy - $pr, 2*$pr, 2*$pr)
        $hr = $ir * 0.22
        $g.FillEllipse([System.Drawing.Brushes]::White, $cx + $ir * 0.10, $cy - $ir * 0.55, 2*$hr, 2*$hr)
    }
    $g.Dispose()
    return $bmp
}

$sizes  = 16, 20, 24, 32, 40, 48, 64, 128, 256
$frames = foreach ($s in $sizes) {
    $bmp = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    [pscustomobject]@{ Size = $s; Data = $ms.ToArray() }
}

# ICO container: header + directory + PNG payloads (supported since Windows Vista)
$out = New-Object System.IO.MemoryStream
$bw  = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $dim = [byte]($(if ($f.Size -ge 256) { 0 } else { $f.Size }))
    $bw.Write($dim); $bw.Write($dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$f.Data.Length); $bw.Write([UInt32]$offset)
    $offset += $f.Data.Length
}
foreach ($f in $frames) { $bw.Write($f.Data) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $assets 'app.ico'), $out.ToArray())

# Preview strip of a few sizes, for eyeballing
$show = 256, 64, 48, 32, 24, 16
$prev = New-Object System.Drawing.Bitmap 480, 270
$pg = [System.Drawing.Graphics]::FromImage($prev); $pg.Clear([System.Drawing.Color]::FromArgb(245, 245, 245))
$x = 8
foreach ($s in $show) { $b = New-IconBitmap $s; $pg.DrawImageUnscaled($b, $x, 8); $x += $s + 12; $b.Dispose() }
$pg.Dispose(); $prev.Save((Join-Path $assets 'preview.png')); $prev.Dispose()

"Wrote $(Join-Path $assets 'app.ico') ($($out.Length) bytes, sizes: $($sizes -join ', '))"
