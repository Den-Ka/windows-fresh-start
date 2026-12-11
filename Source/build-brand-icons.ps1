$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName WindowsBase, PresentationCore, System.Drawing
$source = Join-Path $PSScriptRoot 'BrandIcons'
$dest = Join-Path (Split-Path $PSScriptRoot -Parent) 'Build\Assets\Apps'
New-Item -ItemType Directory -Path $dest -Force | Out-Null
# Only marks that are still drawn from vector sources. Discord, Steam, Telegram, GitHub Desktop, Rider, qBittorrent,
# Chrome, NVIDIA, WinRAR and Spotify use the programs' own icons; Brave, Git and VLC have their white parts filled in;
# Codex and the dark variant of Notepad++ were adjusted by hand. Firefox, VS Code, Syncthing and Radmin VPN are the
# official logos from the projects' sites and repositories (mozilla-firefox/firefox, code.visualstudio.com, syncthing/syncthing, radmin-vpn.com).
# Those PNGs in Build\Assets\Apps are final art: this script does not touch them.
$colors = @{
    '7zip'='#202632'; amd='#D63242'; battledotnet='#177AD3'; claude='#C66542'
    epicgames='#202632'; gogdotcom='#7020A4'; intel='#1577B7'; notepadplusplus='#357954'
    obsstudio='#282431'; opera='#D83047'; rustdesk='#1773BD'; sharex='#2465AE'; unity='#24252C'
}
$lightMarks = '7zip','epicgames','obsstudio','unity'
function ColorBrush([string]$color, [double]$opacity = 1.0) {
    $brush = [Windows.Media.SolidColorBrush]::new([Windows.Media.ColorConverter]::ConvertFromString($color))
    $brush.Opacity = $opacity
    return $brush
}
function Write-Vector($file, [string]$name, [string]$color) {
    [xml]$xml = Get-Content -Raw -LiteralPath $file
    $svg = $xml.DocumentElement
    $view = $svg.GetAttribute('viewBox').Split(' ', [StringSplitOptions]::RemoveEmptyEntries)
    $edge = [double]::Parse($view[2], [Globalization.CultureInfo]::InvariantCulture)
    $drawing = [Windows.Media.DrawingVisual]::new()
    $context = $drawing.RenderOpen()
    $context.PushTransform([Windows.Media.ScaleTransform]::new(56 / $edge, 56 / $edge))
    foreach ($shape in $svg.ChildNodes) {
        if ($shape.LocalName -notin 'path','circle') { continue }
        $fill = $shape.GetAttribute('fill')
        $opacity = 1.0
        if ($shape.HasAttribute('fill-opacity')) { $opacity = [double]::Parse($shape.GetAttribute('fill-opacity'), [Globalization.CultureInfo]::InvariantCulture) }
        if ($fill -match '^url\(#(.+)\)$') {
            $gradientId = $Matches[1]
            $stop = $svg.ChildNodes | Where-Object { $_ -is [Xml.XmlElement] -and $_.GetAttribute('id') -eq $gradientId } | Select-Object -First 1
            if ($stop -and $stop.FirstChild.HasAttribute('stop-color')) { $fill = $stop.FirstChild.GetAttribute('stop-color') }
            else { continue }
        }
        if ($fill -eq 'none') { continue }
        if (-not $fill) { $fill = $color }
        $brush = ColorBrush $fill $opacity
        if ($shape.LocalName -eq 'path') { $context.DrawGeometry($brush, $null, [Windows.Media.Geometry]::Parse('F1 ' + $shape.GetAttribute('d'))) }
        else {
            $x = [double]$shape.GetAttribute('cx'); $y = [double]$shape.GetAttribute('cy'); $r = [double]$shape.GetAttribute('r')
            $context.DrawEllipse($brush, $null, [Windows.Point]::new($x,$y), $r, $r)
        }
    }
    $context.Pop()
    $context.Close()
    $bmp = [Windows.Media.Imaging.RenderTargetBitmap]::new(56,56,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($drawing)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $out = [IO.File]::Create((Join-Path $dest ($name + '.png')))
    try { $encoder.Save($out) } finally { $out.Dispose() }
}
foreach ($entry in $colors.GetEnumerator()) {
    $file = Join-Path $source ($entry.Key + '.svg')
    Write-Vector $file $entry.Key $entry.Value
    if ($entry.Key -in $lightMarks) { Write-Vector $file ($entry.Key + '.dark') '#EAF0F8' }
}
foreach ($name in 'nanazip','microsoftpowertoys') {
    $png = Join-Path $source ($name + '.png')
    $ico = Join-Path $source ($name + '.ico')
    if (Test-Path -LiteralPath $png) {
        $image = [Drawing.Image]::FromFile($png)
        try { $bitmap = [Drawing.Bitmap]::new($image,56,56) } finally { $image.Dispose() }
    } else {
        $icon = [Drawing.Icon]::new($ico,48,48)
        try { $bitmap = $icon.ToBitmap() } finally { $icon.Dispose() }
    }
    try { $bitmap.Save((Join-Path $dest ($name + '.png')), [Drawing.Imaging.ImageFormat]::Png) }
    finally { $bitmap.Dispose() }
}
