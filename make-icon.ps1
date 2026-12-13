$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$sizes = @(256, 64, 48, 32, 16)
$pngs = @()

foreach ($s in $sizes) {
    $size = [float]$s
    $bmp = New-Object System.Drawing.Bitmap($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $radius = $size * 0.22
    $w = $size - 0.4
    $rect = [System.Drawing.RectangleF]::new(0.2, 0.2, $w, $w)
    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $d = [float]($radius * 2)
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()

    $c1 = [System.Drawing.ColorTranslator]::FromHtml('#4F46E5')
    $c2 = [System.Drawing.ColorTranslator]::FromHtml('#8B5CF6')
    $brush = [System.Drawing.Drawing2D.LinearGradientBrush]::new($rect, $c1, $c2, 40)
    $g.FillPath($brush, $path)

    $heights = @(0.32, 0.56, 0.78, 0.46)
    $barW = [float]($size * 0.105)
    $gap = [float]($size * 0.058)
    $total = $heights.Count * $barW + ($heights.Count - 1) * $gap
    $startX = ($size - $total) / 2
    $white = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(240, 255, 255, 255))
    for ($i = 0; $i -lt $heights.Count; $i++) {
        $h = [float]($size * 0.52 * $heights[$i])
        $x = $startX + $i * ($barW + $gap)
        $y = ($size - $h) / 2
        $bar = [System.Drawing.RectangleF]::new([float]$x, [float]$y, [float]$barW, [float]$h)
        $barPath = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $bd = [float]([Math]::Min($barW, $h) * 0.9)
        $barPath.AddArc($bar.X, $bar.Y, $bd, $bd, 180, 90)
        $barPath.AddArc($bar.Right - $bd, $bar.Y, $bd, $bd, 270, 90)
        $barPath.AddArc($bar.Right - $bd, $bar.Bottom - $bd, $bd, $bd, 0, 90)
        $barPath.AddArc($bar.X, $bar.Bottom - $bd, $bd, $bd, 90, 90)
        $barPath.CloseFigure()
        $g.FillPath($white, $barPath)
        $barPath.Dispose()
    }

    $ms = [System.IO.MemoryStream]::new()
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $ms.Dispose()
    $white.Dispose()
    $brush.Dispose()
    $path.Dispose()
    $g.Dispose()
    $bmp.Dispose()
}

$icoPath = Join-Path $PSScriptRoot 'app.ico'
$fs = [System.IO.File]::Create($icoPath)
$bw = [System.IO.BinaryWriter]::new($fs)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $dim = $(if ($s -ge 256) { 0 } else { $s })
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length)
    $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $bw.Write($png) }
$bw.Flush()
$bw.Close()
$fs.Close()
Write-Host "icon written: $icoPath ($((Get-Item $icoPath).Length) bytes)"
