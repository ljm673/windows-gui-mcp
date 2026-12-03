#Requires -Version 7.0
<#
.SYNOPSIS
    Renders app.ico for embedding into the executable (Explorer / file icon).

.DESCRIPTION
    The geometry here MUST stay in sync with App/IconFactory.cs -- that file draws
    the same picture at runtime for the title bar and tray. This script exists only
    because the PE resource has to exist at build time, before any code runs.

    Sizes <= 64 are stored as 32bpp DIBs (widest compatibility), 128/256 as PNG
    (a 256px DIB alone would be 270 KB).

.EXAMPLE
    pwsh -File tools/make-icon.ps1
#>
[CmdletBinding()]
param(
    [string]$OutPath = (Join-Path $PSScriptRoot '..\app.ico')
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing.Common

# ---- design constants (mirror IconFactory.cs) -------------------------------
$DesignSize = 64.0
$BodyColor = [System.Drawing.ColorTranslator]::FromHtml('#1c7ed6')
$TitleColor = [System.Drawing.ColorTranslator]::FromHtml('#0b5aa5')
$White = [System.Drawing.Color]::White

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconBitmap([int]$size) {
    $bmp = [System.Drawing.Bitmap]::new($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)

    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $s = $size / $DesignSize
        $compact = $size -lt 24   # keep in sync with IconFactory.cs

        $body = New-RoundedPath (3 * $s) (8 * $s) (58 * $s) (48 * $s) (9 * $s)
        $brush = [System.Drawing.SolidBrush]::new($BodyColor)
        $g.FillPath($brush, $body)
        $brush.Dispose()

        # Title bar clipped to the body so the top corners stay rounded.
        $state = $g.Save()
        $g.SetClip($body)
        $brush = [System.Drawing.SolidBrush]::new($TitleColor)
        $g.FillRectangle($brush, [single](3 * $s), [single](8 * $s), [single](58 * $s), [single](13 * $s))
        $brush.Dispose()
        $g.Restore($state)
        $body.Dispose()

        # Three caption dots -- dropped when they would smear together.
        if (-not $compact) {
            $brush = [System.Drawing.SolidBrush]::new($White)
            for ($i = 0; $i -lt 3; $i++) {
                $g.FillEllipse($brush, [single]((12 + $i * 9) * $s), [single](12 * $s), [single](6 * $s), [single](6 * $s))
            }
            $brush.Dispose()
        }

        # White content frame, with a floor on the stroke so it survives tiny sizes.
        $stroke = [single][Math]::Max(3 * $s, 1.4)
        $frameTop = if ($compact) { 29 * $s } else { 30 * $s }
        $frameH = if ($compact) { 21 * $s } else { 17 * $s }

        $pen = [System.Drawing.Pen]::new($White, $stroke)
        $inner = New-RoundedPath (14 * $s) $frameTop (36 * $s) $frameH (3 * $s)
        $g.DrawPath($pen, $inner)
        $inner.Dispose()
        $pen.Dispose()
    }
    finally {
        $g.Dispose()
    }

    return $bmp
}

# 32bpp DIB: BITMAPINFOHEADER + bottom-up BGRA + 1bpp AND mask.
function Get-DibBytes([System.Drawing.Bitmap]$bmp) {
    $w = $bmp.Width
    $h = $bmp.Height

    $rect = [System.Drawing.Rectangle]::new(0, 0, $w, $h)
    $locked = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $stride = $locked.Stride
        $pixels = [byte[]]::new($stride * $h)
        [System.Runtime.InteropServices.Marshal]::Copy($locked.Scan0, $pixels, 0, $pixels.Length)
    }
    finally {
        $bmp.UnlockBits($locked)
    }

    $ms = [System.IO.MemoryStream]::new()
    $bw = [System.IO.BinaryWriter]::new($ms)
    try {
        $bw.Write([uint32]40)             # biSize
        $bw.Write([int32]$w)              # biWidth
        $bw.Write([int32]($h * 2))        # biHeight = XOR + AND
        $bw.Write([uint16]1)              # biPlanes
        $bw.Write([uint16]32)             # biBitCount
        $bw.Write([uint32]0)              # biCompression = BI_RGB
        $bw.Write([uint32]($w * $h * 4))  # biSizeImage
        $bw.Write([int32]0)               # biXPelsPerMeter
        $bw.Write([int32]0)               # biYPelsPerMeter
        $bw.Write([uint32]0)              # biClrUsed
        $bw.Write([uint32]0)              # biClrImportant

        for ($y = $h - 1; $y -ge 0; $y--) {
            $bw.Write($pixels, $y * $stride, $w * 4)
        }

        $maskStride = [int]([math]::Floor(($w + 31) / 32) * 4)
        $zeroMask = [byte[]]::new($maskStride)
        for ($y = 0; $y -lt $h; $y++) {
            $bw.Write($zeroMask)
        }

        $bw.Flush()
        return $ms.ToArray()
    }
    finally {
        $bw.Dispose()
        $ms.Dispose()
    }
}

function Get-PngBytes([System.Drawing.Bitmap]$bmp) {
    $ms = [System.IO.MemoryStream]::new()
    try {
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return $ms.ToArray()
    }
    finally {
        $ms.Dispose()
    }
}

# ---- build the container ----------------------------------------------------
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$blobs = [System.Collections.Generic.List[byte[]]]::new()

foreach ($size in $sizes) {
    $bmp = New-IconBitmap $size
    try {
        $blobs.Add($(if ($size -ge 128) { Get-PngBytes $bmp } else { Get-DibBytes $bmp }))
    }
    finally {
        $bmp.Dispose()
    }
}

$ms = [System.IO.MemoryStream]::new()
$bw = [System.IO.BinaryWriter]::new($ms)
try {
    $bw.Write([uint16]0)                # reserved
    $bw.Write([uint16]1)                # type = icon
    $bw.Write([uint16]$sizes.Count)

    $offset = 6 + 16 * $sizes.Count

    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $size = $sizes[$i]
        $dim = if ($size -ge 256) { 0 } else { $size }   # 0 means 256

        $bw.Write([byte]$dim)           # bWidth
        $bw.Write([byte]$dim)           # bHeight
        $bw.Write([byte]0)              # bColorCount
        $bw.Write([byte]0)              # bReserved
        $bw.Write([uint16]1)            # wPlanes
        $bw.Write([uint16]32)           # wBitCount
        $bw.Write([uint32]$blobs[$i].Length)
        $bw.Write([uint32]$offset)

        $offset += $blobs[$i].Length
    }

    foreach ($blob in $blobs) {
        $bw.Write($blob)
    }

    $bw.Flush()
    $bytes = $ms.ToArray()
}
finally {
    $bw.Dispose()
    $ms.Dispose()
}

$full = [System.IO.Path]::GetFullPath($OutPath)
[System.IO.File]::WriteAllBytes($full, $bytes)

"wrote {0} ({1:N0} KB, {2} sizes: {3})" -f $full, ($bytes.Length / 1KB), $sizes.Count, ($sizes -join '/')
