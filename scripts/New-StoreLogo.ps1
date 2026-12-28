param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][int]$Size)

# Draw at 4x resolution, then downsample the calendar mark for small shell icons.
Add-Type -AssemblyName System.Drawing
$canvas = [Drawing.Bitmap]::new(4*$Size, 4*$Size)
$g = [Drawing.Graphics]::FromImage($canvas)
$ink = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(24, 35, 44))
$mint = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(44, 244, 211))
$paper = [Drawing.Brushes]::White
$outline = [Drawing.Drawing2D.GraphicsPath]::new()
try {
    $g.SmoothingMode = 'AntiAlias'
    $g.ScaleTransform($Size/25.0, $Size/25.0)
    $outline.AddArc(6, 12, 24, 24, 180, 90)
    $outline.AddArc(70, 12, 24, 24, 270, 90)
    $outline.AddArc(70, 70, 24, 24, 0, 90)
    $outline.AddArc(6, 70, 24, 24, 90, 90)
    $outline.CloseFigure()
    $g.FillPath($ink, $outline)
    $g.SetClip($outline)
    $g.FillRectangle($mint, 6, 12, 88, 23)
    $g.ResetClip()
    foreach ($x in 28, 72) {
        $g.FillRectangle($ink, $x-4, 8, 8, 14)
        $g.FillEllipse($ink, $x-4, 4, 8, 8)
        $g.FillEllipse($ink, $x-4, 18, 8, 8)
    }
    foreach ($y in 51, 74) {
        foreach ($x in 27, 50, 73) {
            if ($x -eq 50 -and $y -eq 74) { $g.FillEllipse($mint, $x-9, $y-9, 18, 18) }
            else { $g.FillRectangle($paper, $x-6, $y-6, 12, 12) }
        }
    }
    $icon = [Drawing.Bitmap]::new($canvas, $Size, $Size)
    try { $icon.Save($Path, [Drawing.Imaging.ImageFormat]::Png) }
    finally { $icon.Dispose() }
} finally {
    $outline.Dispose()
    $mint.Dispose()
    $ink.Dispose()
    $g.Dispose()
    $canvas.Dispose()
}
