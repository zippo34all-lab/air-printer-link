<#
.SYNOPSIS
  Regenerates all icon assets from a single source PNG (airprinterlink.png):
    - src\AirPrintLink.App\airprinterlink.ico   multi-resolution app icon (16..256)
    - src\AirPrintLink.App\webui\appicon.png     256px icon for the in-app UI (titlebar + About)
    - installer\banner.bmp                       493x58  WiX top banner
    - installer\dialog.bmp                       493x312 WiX welcome/exit side panel
#>
param(
    [string]$Source = "$PSScriptRoot\..\airprinterlink.png"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = (Resolve-Path "$PSScriptRoot\..").Path

function Get-Resized([System.Drawing.Image]$img, [int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($img, 0, 0, $w, $h)
    $g.Dispose()
    return $bmp
}

$src = [System.Drawing.Image]::FromFile((Resolve-Path $Source).Path)

# --- multi-resolution .ico (PNG-compressed entries; read by Windows Vista+) ---
$sizes = 16, 24, 32, 48, 64, 128, 256
$entries = @()
foreach ($s in $sizes) {
    $bmp = Get-Resized $src $s $s
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $entries += [pscustomobject]@{ Size = $s; Data = $ms.ToArray() }
    $bmp.Dispose(); $ms.Dispose()
}
$icoPath = Join-Path $root 'src\AirPrintLink.App\airprinterlink.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($e in $entries) {
    $dim = if ($e.Size -ge 256) { 0 } else { $e.Size }
    $bw.Write([Byte]$dim); $bw.Write([Byte]$dim); $bw.Write([Byte]0); $bw.Write([Byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$e.Data.Length); $bw.Write([UInt32]$offset)
    $offset += $e.Data.Length
}
foreach ($e in $entries) { $bw.Write($e.Data) }
$bw.Flush(); $bw.Close(); $fs.Close()
Write-Host "ico  -> $icoPath ($($entries.Count) sizes)" -ForegroundColor Green

# --- 256px PNG for the web UI ---
$uiPng = Join-Path $root 'src\AirPrintLink.App\webui\appicon.png'
$bmp = Get-Resized $src 256 256
$bmp.Save($uiPng, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "png  -> $uiPng (256x256)" -ForegroundColor Green

# --- installer bitmaps (24-bit BMP on white, flattened) ---
function Save-Bmp([int]$w, [int]$h, [scriptblock]$draw, [string]$path) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.Clear([System.Drawing.Color]::White)
    & $draw $g
    $g.Dispose()
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Bmp)
    $bmp.Dispose()
}

# Top banner 493x58: icon on the right.
Save-Bmp 493 58 {
    param($g)
    $g.DrawImage($src, 493 - 46 - 12, 6, 46, 46)
} (Join-Path $root 'installer\banner.bmp')
Write-Host "bmp  -> installer\banner.bmp (493x58)" -ForegroundColor Green

# Welcome/Exit side panel 493x312: tinted left strip (~164px) with the icon centered.
Save-Bmp 493 312 {
    param($g)
    $panel = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(238, 244, 253))
    $g.FillRectangle($panel, 0, 0, 164, 312)
    $panel.Dispose()
    $g.DrawImage($src, (164 - 96) / 2, (312 - 96) / 2, 96, 96)
} (Join-Path $root 'installer\dialog.bmp')
Write-Host "bmp  -> installer\dialog.bmp (493x312)" -ForegroundColor Green

$src.Dispose()
