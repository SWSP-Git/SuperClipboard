# Generates app.ico (16/32/48/256 px, PNG-compressed entries) for SuperClipboard
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$Root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $Root 'app.ico'

function New-IconPng([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 32.0
    # background rounded square
    $r = [single](8 * $k)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $x = [single](1 * $k); $y = [single](1 * $k); $w = [single](30 * $k); $h = [single](30 * $k)
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $blue = [System.Drawing.Color]::FromArgb(59, 130, 246)
    $brush = New-Object System.Drawing.SolidBrush $blue
    $g.FillPath($brush, $path)
    # clipboard body
    $white = [System.Drawing.Color]::White
    $wb = New-Object System.Drawing.SolidBrush $white
    $g.FillRectangle($wb, [single](9 * $k), [single](9 * $k), [single](14 * $k), [single](16 * $k))
    $g.FillRectangle($wb, [single](12 * $k), [single](6 * $k), [single](8 * $k), [single](5 * $k))
    $bb = New-Object System.Drawing.SolidBrush $blue
    $g.FillRectangle($bb, [single](13 * $k), [single](7 * $k), [single](6 * $k), [single](3 * $k))
    $g.FillRectangle($bb, [single](12 * $k), [single](13 * $k), [single](8 * $k), [single](2 * $k))
    $g.FillRectangle($bb, [single](12 * $k), [single](17 * $k), [single](8 * $k), [single](2 * $k))
    $g.FillRectangle($bb, [single](12 * $k), [single](21 * $k), [single](5 * $k), [single](2 * $k))
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bytes = $ms.ToArray()
    $ms.Dispose(); $bmp.Dispose()
    return ,$bytes
}

$sizes = @(16, 32, 48, 256)
$pngs = @()
foreach ($s in $sizes) { $pngs += ,(New-IconPng $s) }

$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $b = [byte]($(if ($s -ge 256) { 0 } else { $s }))
    $bw.Write($b); $bw.Write($b)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length)
    $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
for ($i = 0; $i -lt $sizes.Count; $i++) { $bw.Write($pngs[$i]) }
$bw.Close(); $fs.Close()
Write-Host ("icon written: " + $out + "  " + (Get-Item $out).Length + " bytes")
