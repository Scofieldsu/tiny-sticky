# Redraw the pictures used by README.md from dist\TinySticky.exe. Usage, after build.ps1:
#   powershell -ExecutionPolicy Bypass -File docs\screenshots.ps1
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root "dist\TinySticky.exe"
if (-not (Test-Path $exe)) { throw "$exe not found. Run build.ps1 first." }
$work = Join-Path $root "dist\shots"
New-Item -ItemType Directory -Force -Path $work | Out-Null

function Shot([string]$name, [string[]]$options) {
    $path = Join-Path $work "$name.png"
    & $exe --snapshot $path --scale 2 @options | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "--snapshot $name exited $LASTEXITCODE" }
    return $path
}

# Lays same-sized pictures out in a grid on a transparent page, each with a soft shadow.
function Compose([string[]]$paths, [int]$columns, [string]$target) {
    $images = @($paths | ForEach-Object { [System.Drawing.Image]::FromFile($_) })
    try {
        $margin = 48
        $gap = 40
        $drop = 10
        $w = $images[0].Width
        $h = $images[0].Height
        $rows = [int][Math]::Ceiling($images.Count / $columns)
        $pageW = $margin * 2 + $columns * $w + ($columns - 1) * $gap
        $pageH = $margin * 2 + $rows * $h + ($rows - 1) * $gap
        $spots = for ($i = 0; $i -lt $images.Count; $i++) {
            [pscustomobject]@{
                X = $margin + ($i % $columns) * ($w + $gap)
                Y = $margin + [Math]::Floor($i / $columns) * ($h + $gap)
            }
        }

        # Drawing the shadow small and stretching it up is what blurs its edges.
        $k = 12
        $small = New-Object System.Drawing.Bitmap ([int][Math]::Ceiling($pageW / $k)), ([int][Math]::Ceiling($pageH / $k))
        $sg = [System.Drawing.Graphics]::FromImage($small)
        $sg.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $sg.Clear([System.Drawing.Color]::Transparent)
        $shade = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 48, 32, 0))
        foreach ($spot in $spots) {
            $sg.FillRectangle($shade, [single]($spot.X / $k), [single](($spot.Y + $drop) / $k), [single]($w / $k), [single]($h / $k))
        }
        $shade.Dispose()
        $sg.Dispose()

        $page = New-Object System.Drawing.Bitmap $pageW, $pageH
        $g = [System.Drawing.Graphics]::FromImage($page)
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.DrawImage($small, (New-Object System.Drawing.Rectangle 0, 0, $pageW, $pageH))
        $small.Dispose()
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
        for ($i = 0; $i -lt $images.Count; $i++) {
            $to = New-Object System.Drawing.Rectangle ([int]$spots[$i].X), ([int]$spots[$i].Y), $w, $h
            $from = New-Object System.Drawing.Rectangle 0, 0, $w, $h
            $g.DrawImage($images[$i], $to, $from, [System.Drawing.GraphicsUnit]::Pixel)
        }
        $g.Dispose()
        $page.Save($target, [System.Drawing.Imaging.ImageFormat]::Png)
        $page.Dispose()
    } finally {
        foreach ($image in $images) { $image.Dispose() }
    }
    Write-Host $target
}

Compose @(Shot "board" @()) 1 (Join-Path $PSScriptRoot "screenshot.png")
Compose @(Shot "unregistered" @("--all", "--theme", "sky")) 1 (Join-Path $PSScriptRoot "unregistered.png")
$themes = foreach ($theme in "yellow", "mint", "sky", "lilac", "blush", "sand") {
    Shot "theme-$theme" @("--collapsed", "--theme", $theme)
}
Compose $themes 2 (Join-Path $PSScriptRoot "themes.png")
Compose @(Shot "notify" @("--notify")) 1 (Join-Path $PSScriptRoot "notify.png")
Compose @(Shot "messages" @("--messages")) 1 (Join-Path $PSScriptRoot "messages.png")

& $exe --write-icon (Join-Path $PSScriptRoot "icon.png") | Out-Host
if ($LASTEXITCODE -ne 0) { throw "--write-icon exited $LASTEXITCODE" }
