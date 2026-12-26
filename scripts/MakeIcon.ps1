$ErrorActionPreference = "Stop"
Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase
$target = Join-Path $PSScriptRoot "..\src\IronLock.App\Assets"
[void][System.IO.Directory]::CreateDirectory($target)

function New-LogoVisual([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $d = $visual.RenderOpen()
    $small = $size -le 24

    $tile = [Windows.Media.LinearGradientBrush]::new(
        [Windows.Media.ColorConverter]::ConvertFromString('#1C1840'),
        [Windows.Media.ColorConverter]::ConvertFromString('#3A4FE0'),
        135)
    $pad = if ($small) { 4 } else { 8 }
    $radius = if ($small) { 46 } else { 54 }
    $d.DrawRoundedRectangle($tile, $null, [Windows.Rect]::new($pad, $pad, 256 - 2 * $pad, 256 - 2 * $pad), $radius, $radius)

    if (-not $small) {
        $rim = [Windows.Media.Pen]::new(
            [Windows.Media.SolidColorBrush]::new([Windows.Media.Color]::FromArgb(70, 210, 220, 255)), 6)
        $d.DrawRoundedRectangle($null, $rim, [Windows.Rect]::new(14, 14, 228, 228), 48, 48)
    }

    $white = [Windows.Media.Brushes]::White
    $ink = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString('#1C1840'))
    $stroke = if ($small) { 28 } else { 22 }
    $shackle = [Windows.Media.Pen]::new($white, $stroke)
    $shackle.StartLineCap = [Windows.Media.PenLineCap]::Round
    $shackle.EndLineCap = [Windows.Media.PenLineCap]::Round
    $path = if ($small) { 'M78,124 L78,98 A50,50 0 0 1 178,98 L178,124' } else { 'M86,118 L86,96 A42,42 0 0 1 170,96 L170,118' }
    $d.DrawGeometry($null, $shackle, [Windows.Media.Geometry]::Parse($path))

    if ($small) {
        $d.DrawRoundedRectangle($white, $null, [Windows.Rect]::new(54, 116, 148, 100), 20, 20)
        $d.DrawEllipse($ink, $null, [Windows.Point]::new(128, 158), 16, 16)
    } else {
        $d.DrawRoundedRectangle($white, $null, [Windows.Rect]::new(64, 112, 128, 92), 22, 22)
        $d.DrawEllipse($ink, $null, [Windows.Point]::new(128, 150), 13, 13)
        $d.DrawRoundedRectangle($ink, $null, [Windows.Rect]::new(121, 154, 14, 28), 6, 6)
    }

    $d.Close()
    return $visual
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$stream = [System.IO.MemoryStream]::new()
$writer = [System.IO.BinaryWriter]::new($stream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
$images = @()
foreach ($size in $sizes) {
    $visual = New-LogoVisual $size
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size, $size, 96 * $size / 256, 96 * $size / 256, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $png = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $mem = [System.IO.MemoryStream]::new()
    $png.Save($mem)
    $writer.Write([byte]($size % 256))
    $writer.Write([byte]($size % 256))
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$mem.Length)
    $writer.Write([uint32]$offset)
    $images += , $mem.ToArray()
    $offset += $mem.Length
    if ($size -in 16, 32, 256) {
        $preview = Join-Path $PSScriptRoot "..\artifacts\preview"
        [void][System.IO.Directory]::CreateDirectory($preview)
        [System.IO.File]::WriteAllBytes((Join-Path $preview "ironlock-$size.png"), $mem.ToArray())
    }
    $mem.Dispose()
}
foreach ($data in $images) { $writer.Write([byte[]]$data) }
[System.IO.File]::WriteAllBytes((Join-Path $target "ironlock.ico"), $stream.ToArray())
$writer.Dispose()
$stream.Dispose()
