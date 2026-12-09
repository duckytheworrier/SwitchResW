# Generates SwitchResW.ico (16/32/48/256 px, PNG frames). Run once; the .ico is committed.
Add-Type -AssemblyName System.Drawing
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path (Split-Path -Parent $here) 'SwitchResW.ico'

function New-Frame([int]$s) {
    $b = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)
    $r = [math]::Max(3, [int]($s / 5))
    $gp = New-Object System.Drawing.Drawing2D.GraphicsPath
    $gp.AddArc(0, 0, $r * 2, $r * 2, 180, 90); $gp.AddArc($s - 1 - $r * 2, 0, $r * 2, $r * 2, 270, 90)
    $gp.AddArc($s - 1 - $r * 2, $s - 1 - $r * 2, $r * 2, $r * 2, 0, 90); $gp.AddArc(0, $s - 1 - $r * 2, $r * 2, $r * 2, 90, 90)
    $gp.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x1F, 0x6F, 0xEB))), $gp)
    $f = New-Object System.Drawing.Font 'Segoe UI', ([single]($s * 0.42)), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
    $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
    $g.DrawString('SR', $f, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF 0, 0, $s, ($s + 1)), $sf)
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 32, 48, 256
$frames = $sizes | ForEach-Object { , (New-Frame $_) }
$ms = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ms
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $frames[$i].Length
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$len); $w.Write([uint32]$offset)
    $offset += $len
}
foreach ($f in $frames) { $w.Write($f) }
$w.Flush()
[System.IO.File]::WriteAllBytes($out, $ms.ToArray())
Write-Host "Wrote $out"
