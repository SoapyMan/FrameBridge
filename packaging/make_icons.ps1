# Draws FrameBridge's icon (the tray icon's keyboard, in its connected blue)
# into framebridge.png (256 px, for the Frame) and framebridge.ico (16-256 px,
# for Windows). Run again after changing the drawing; both files are committed.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

function Draw-Icon([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($size / 32.0, $size / 32.0)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(1, 7, 8, 8, 180, 90)
    $path.AddArc(23, 7, 8, 8, 270, 90)
    $path.AddArc(23, 19, 8, 8, 0, 90)
    $path.AddArc(1, 19, 8, 8, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(40, 120, 220))), $path)
    $white = [System.Drawing.Brushes]::White
    foreach ($row in 0..1) {
        foreach ($column in 0..4) { $g.FillRectangle($white, 4 + $column * 5, 10 + $row * 5, 3, 3) }
    }
    $g.FillRectangle($white, 8, 21, 16, 3)
    $g.Dispose()
    $stream = New-Object System.IO.MemoryStream
    $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    return , $stream.ToArray()
}

[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'framebridge.png'), (Draw-Icon 256))

# An .ico of PNG images: a 6-byte header, a 16-byte entry per image, the images.
$sizes = 16, 24, 32, 48, 64, 256
$images = foreach ($size in $sizes) { , (Draw-Icon $size) }
$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter $out
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; ++$i) {
    $side = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $writer.Write([byte]$side); $writer.Write([byte]$side); $writer.Write([byte]0); $writer.Write([byte]0)
    $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write($image) }
$writer.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'framebridge.ico'), $out.ToArray())
