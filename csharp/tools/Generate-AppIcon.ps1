Add-Type -AssemblyName System.Drawing

$iconPath = Join-Path $PSScriptRoot "..\src\LocalShareBackup\app.ico"
$iconFrames = [System.Collections.Generic.List[byte[]]]::new()
$iconSizes = @(16, 24, 32, 48, 64, 128, 256)

foreach ($iconSize in $iconSizes) {
    $bitmap = [System.Drawing.Bitmap]::new($iconSize, $iconSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $graphics.ScaleTransform($iconSize / 256.0, $iconSize / 256.0)

    $backgroundPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $backgroundPath.AddArc(16, 16, 224, 224, 180, 90)
    $backgroundPath.AddArc(16, 16, 224, 224, 270, 90)
    $backgroundPath.AddArc(16, 16, 224, 224, 0, 90)
    $backgroundPath.AddArc(16, 16, 224, 224, 90, 90)
    $backgroundPath.CloseFigure()
    $backgroundBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(16, 31, 52))
    $graphics.FillPath($backgroundBrush, $backgroundPath)

    $folderPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $folderPath.AddLine(48, 78, 101, 78)
    $folderPath.AddLine(101, 78, 119, 96)
    $folderPath.AddLine(119, 96, 193, 96)
    $folderPath.AddArc(181, 96, 28, 28, 270, 90)
    $folderPath.AddLine(209, 110, 209, 183)
    $folderPath.AddArc(181, 169, 28, 28, 0, 90)
    $folderPath.AddLine(195, 197, 61, 197)
    $folderPath.AddArc(47, 169, 28, 28, 90, 90)
    $folderPath.AddLine(47, 183, 47, 92)
    $folderPath.AddArc(47, 78, 28, 28, 180, 90)
    $folderPath.CloseFigure()
    $folderBrush = [System.Drawing.Drawing2D.LinearGradientBrush]::new(
        [System.Drawing.Point]::new(52, 84), [System.Drawing.Point]::new(202, 192),
        [System.Drawing.Color]::FromArgb(91, 220, 207), [System.Drawing.Color]::FromArgb(62, 148, 245))
    $graphics.FillPath($folderBrush, $folderPath)

    $arrowPen = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(16, 31, 52), 13)
    $arrowPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $arrowPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $graphics.DrawArc($arrowPen, 82, 112, 91, 68, 205, 222)

    $arrowHead = [System.Drawing.Point[]]@(
        [System.Drawing.Point]::new(79, 132),
        [System.Drawing.Point]::new(99, 133),
        [System.Drawing.Point]::new(85, 149))
    $graphics.FillPolygon([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(16, 31, 52)), $arrowHead)

    $badgeBrush = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(115, 224, 148))
    $graphics.FillEllipse($badgeBrush, 158, 151, 67, 67)
    $checkPen = [System.Drawing.Pen]::new([System.Drawing.Color]::White, 9)
    $checkPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $checkPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $graphics.DrawLines($checkPen, [System.Drawing.Point[]]@(
        [System.Drawing.Point]::new(176, 184),
        [System.Drawing.Point]::new(187, 195),
        [System.Drawing.Point]::new(207, 173)))

    $pngStream = [System.IO.MemoryStream]::new()
    $bitmap.Save($pngStream, [System.Drawing.Imaging.ImageFormat]::Png)
    $iconFrames.Add($pngStream.ToArray())

    $pngStream.Dispose()
    $checkPen.Dispose()
    $badgeBrush.Dispose()
    $arrowPen.Dispose()
    $folderBrush.Dispose()
    $folderPath.Dispose()
    $backgroundBrush.Dispose()
    $backgroundPath.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}

$iconStream = [System.IO.File]::Create($iconPath)
$writer = [System.IO.BinaryWriter]::new($iconStream)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$iconFrames.Count)

$dataOffset = 6 + (16 * $iconFrames.Count)
for ($index = 0; $index -lt $iconSizes.Count; $index++) {
    $size = $iconSizes[$index]
    $frame = $iconFrames[$index]
    $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
    $writer.Write([byte]$(if ($size -eq 256) { 0 } else { $size }))
    $writer.Write([byte]0)
    $writer.Write([byte]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]32)
    $writer.Write([uint32]$frame.Length)
    $writer.Write([uint32]$dataOffset)
    $dataOffset += $frame.Length
}

foreach ($frame in $iconFrames) {
    $writer.Write($frame)
}

$writer.Dispose()
$iconStream.Dispose()
Write-Host "Created $iconPath"
