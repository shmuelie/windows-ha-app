[CmdletBinding()]
param(
    [string]$RepoRoot,

    [ValidateSet('All', 'Store', 'Msix')]
    [string]$Scope = 'All'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
} else {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
}

Add-Type -AssemblyName System.Drawing

$iconSvgPath = Join-Path $RepoRoot 'assets\icon.svg'
$wideSvgPath = Join-Path $RepoRoot 'assets\icon-wide.svg'
$msixAssetsDir = Join-Path $RepoRoot 'src\HAWindows\Assets'
$storeAssetsDir = Join-Path $RepoRoot 'store\assets'

if (-not (Test-Path -LiteralPath $iconSvgPath)) {
    throw "Missing master icon SVG: $iconSvgPath"
}
if (-not (Test-Path -LiteralPath $wideSvgPath)) {
    throw "Missing wide master SVG: $wideSvgPath"
}

$includeMsix = ($Scope -eq 'All' -or $Scope -eq 'Msix')
$includeStore = ($Scope -eq 'All' -or $Scope -eq 'Store')

function Find-EdgeExecutable {
    $candidates = @(
        'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
        'C:\Program Files\Microsoft\Edge\Application\msedge.exe'
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }
    $cmd = Get-Command msedge -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$edgeExe = Find-EdgeExecutable
if (-not $edgeExe) {
    throw 'Microsoft Edge (msedge.exe) is required to rasterize SVG masters to PNG.'
}

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-store-assets-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

function Render-HtmlToPng {
    param(
        [Parameter(Mandatory)][string]$Html,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$OutputPath,
        [bool]$Transparent = $true
    )

    $id = [Guid]::NewGuid().ToString('N')
    $htmlFile = Join-Path $tempRoot "$id.html"
    $profileDir = Join-Path $tempRoot "prof-$id"
    $outDir = Split-Path -Path $OutputPath -Parent
    if (-not (Test-Path -LiteralPath $outDir)) {
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    }

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($htmlFile, $Html, $utf8NoBom)
    $uri = [System.Uri]::new($htmlFile).AbsoluteUri

    $bgColor = if ($Transparent) { '00000000' } else { 'ff071b2e' }
    $errFile = Join-Path $tempRoot "$id.err"
    $args = @(
        '--headless=new',
        "--user-data-dir=`"$profileDir`"",
        '--no-first-run',
        '--no-default-browser-check',
        '--disable-extensions',
        '--disable-background-networking',
        '--disable-sync',
        '--disable-component-update',
        '--disable-gpu',
        '--hide-scrollbars',
        "--default-background-color=$bgColor",
        "--window-size=$Width,$Height",
        '--force-device-scale-factor=1',
        "--screenshot=`"$OutputPath`"",
        "`"$uri`""
    )

    if (Test-Path -LiteralPath $OutputPath) {
        Remove-Item -LiteralPath $OutputPath -Force
    }

    $proc = Start-Process -FilePath $edgeExe -ArgumentList $args -PassThru -NoNewWindow -RedirectStandardError $errFile
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    $rendered = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($proc.HasExited) {
            $rendered = (Test-Path -LiteralPath $OutputPath) -and ((Get-Item -LiteralPath $OutputPath).Length -gt 0)
            break
        }
        if ((Test-Path -LiteralPath $OutputPath) -and ((Get-Item -LiteralPath $OutputPath).Length -gt 0)) {
            $len1 = (Get-Item -LiteralPath $OutputPath).Length
            Start-Sleep -Milliseconds 300
            if ((Test-Path -LiteralPath $OutputPath) -and ((Get-Item -LiteralPath $OutputPath).Length -eq $len1)) {
                $rendered = $true
                break
            }
        }
        Start-Sleep -Milliseconds 150
    }

    if (-not $proc.HasExited) {
        $null = $proc.WaitForExit(1500)
        if (-not $proc.HasExited) {
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
        }
    }

    if (-not $rendered -or -not (Test-Path -LiteralPath $OutputPath)) {
        $errText = if (Test-Path -LiteralPath $errFile) { Get-Content -LiteralPath $errFile -Raw } else { '' }
        throw "Failed to render $OutputPath (${Width}x${Height}). $errText"
    }
}

function Resize-PngCanvas {
    param(
        [Parameter(Mandatory)][System.Drawing.Image]$Source,
        [Parameter(Mandatory)][int]$Width,
        [Parameter(Mandatory)][int]$Height,
        [Parameter(Mandatory)][string]$OutputPath,
        [double]$IconScale = 1.0,
        $BackgroundColor = $null,
        [switch]$CropCover
    )

    $outDir = Split-Path -Path $OutputPath -Parent
    if (-not (Test-Path -LiteralPath $outDir)) {
        New-Item -ItemType Directory -Path $outDir -Force | Out-Null
    }

    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        if ($null -ne $BackgroundColor) {
            $g.Clear([System.Drawing.Color]$BackgroundColor)
        } else {
            $g.Clear([System.Drawing.Color]::Transparent)
        }

        if ($CropCover) {
            $srcAspect = $Source.Width / [double]$Source.Height
            $dstAspect = $Width / [double]$Height
            if ($srcAspect -gt $dstAspect) {
                $cropH = $Source.Height
                $cropW = [int][Math]::Round($cropH * $dstAspect)
                $cropX = [int][Math]::Floor(($Source.Width - $cropW) / 2.0)
                $cropY = 0
            } else {
                $cropW = $Source.Width
                $cropH = [int][Math]::Round($cropW / $dstAspect)
                $cropX = 0
                $cropY = [int][Math]::Floor(($Source.Height - $cropH) / 2.0)
            }
            $srcRect = New-Object System.Drawing.Rectangle($cropX, $cropY, $cropW, $cropH)
            $dstRect = New-Object System.Drawing.Rectangle(0, 0, $Width, $Height)
            $g.DrawImage($Source, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
        } else {
            $targetSide = [int][Math]::Round([Math]::Min($Width, $Height) * $IconScale)
            $x = [int][Math]::Round(($Width - $targetSide) / 2.0)
            $y = [int][Math]::Round(($Height - $targetSide) / 2.0)
            $dstRect = New-Object System.Drawing.Rectangle($x, $y, $targetSide, $targetSide)
            $g.DrawImage($Source, $dstRect)
        }

        $bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)
    } finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

function New-MultiSizeIco {
    param(
        [Parameter(Mandatory)][string[]]$PngPaths,
        [Parameter(Mandatory)][string]$OutputPath
    )

    $frames = New-Object System.Collections.Generic.List[object]
    foreach ($p in $PngPaths) {
        $bytes = [System.IO.File]::ReadAllBytes($p)
        $img = [System.Drawing.Image]::FromFile($p)
        try {
            $frames.Add([pscustomobject]@{
                Width  = $img.Width
                Height = $img.Height
                Bytes  = $bytes
            })
        } finally {
            $img.Dispose()
        }
    }

    $fs = [System.IO.File]::Create($OutputPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        # ICONDIR header: reserved(0), type(1=ICO), count
        $bw.Write([uint16]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]$frames.Count)

        $offset = 6 + (16 * $frames.Count)
        foreach ($f in $frames) {
            $wByte = if ($f.Width -ge 256) { [byte]0 } else { [byte]$f.Width }
            $hByte = if ($f.Height -ge 256) { [byte]0 } else { [byte]$f.Height }
            $bw.Write($wByte)
            $bw.Write($hByte)
            $bw.Write([byte]0) # color palette
            $bw.Write([byte]0) # reserved
            $bw.Write([uint16]1) # color planes
            $bw.Write([uint16]32) # bits per pixel
            $bw.Write([uint32]$f.Bytes.Length)
            $bw.Write([uint32]$offset)
            $offset += $f.Bytes.Length
        }

        foreach ($f in $frames) {
            $bw.Write($f.Bytes)
        }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

try {
    $iconSvgRaw = Get-Content -LiteralPath $iconSvgPath -Raw
    $wideSvgRaw = Get-Content -LiteralPath $wideSvgPath -Raw

    # Prepare a light-theme high-contrast rim variant of icon.svg for Windows 11 light taskbar
    $iconLightSvgRaw = $iconSvgRaw -replace 'stroke="url\(#ha-highlight\)" stroke-width="1"', 'stroke="#01579B" stroke-opacity="0.45" stroke-width="1.2"'

    # Rasterize high-resolution master PNGs from the SVGs
    $masterIconPath = Join-Path $tempRoot 'master-icon-1080.png'
    $masterIconLightPath = Join-Path $tempRoot 'master-icon-light-1080.png'
    $masterWidePath = Join-Path $tempRoot 'master-wide-1920x1080.png'

    $icon1080Svg = $iconSvgRaw -replace 'width="48"\s+height="48"', 'width="1080" height="1080"'
    $iconLight1080Svg = $iconLightSvgRaw -replace 'width="48"\s+height="48"', 'width="1080" height="1080"'

    $iconHtml = "<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden;width:1080px;height:1080px}svg{display:block;width:1080px;height:1080px}</style></head><body>$icon1080Svg</body></html>"
    $iconLightHtml = "<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:transparent;overflow:hidden;width:1080px;height:1080px}svg{display:block;width:1080px;height:1080px}</style></head><body>$iconLight1080Svg</body></html>"
    $wideHtml = "<!DOCTYPE html><html><head><style>html,body{margin:0;padding:0;background:#071B2E;overflow:hidden;width:1920px;height:1080px}svg{display:block;width:1920px;height:1080px}</style></head><body>$wideSvgRaw</body></html>"

    Write-Host 'Rasterizing master SVGs via Microsoft Edge...'
    Render-HtmlToPng -Html $iconHtml -Width 1080 -Height 1080 -OutputPath $masterIconPath -Transparent $true
    Render-HtmlToPng -Html $iconLightHtml -Width 1080 -Height 1080 -OutputPath $masterIconLightPath -Transparent $true
    Render-HtmlToPng -Html $wideHtml -Width 1920 -Height 1080 -OutputPath $masterWidePath -Transparent $false

    $masterIconImg = [System.Drawing.Image]::FromFile($masterIconPath)
    $masterIconLightImg = [System.Drawing.Image]::FromFile($masterIconLightPath)
    $masterWideImg = [System.Drawing.Image]::FromFile($masterWidePath)

    try {
        if ($includeMsix) {
            Write-Host "Generating MSIX assets in $msixAssetsDir ..."
            New-Item -ItemType Directory -Path $msixAssetsDir -Force | Out-Null

            # Remove legacy duplicate scale-100 file if present (base Square44x44Logo.png is scale-100)
            $dupScale100 = Join-Path $msixAssetsDir 'Square44x44Logo.scale-100.png'
            if (Test-Path -LiteralPath $dupScale100) {
                Remove-Item -LiteralPath $dupScale100 -Force
            }

            # Square44x44Logo base (scale-100) + DPI scales (no duplicate .scale-100.png)
            $sq44Scales = @(
                @{ Suffix = ''; Size = 44 },
                @{ Suffix = '.scale-125'; Size = 55 },
                @{ Suffix = '.scale-150'; Size = 66 },
                @{ Suffix = '.scale-200'; Size = 88 },
                @{ Suffix = '.scale-400'; Size = 176 }
            )
            foreach ($s in $sq44Scales) {
                $out = Join-Path $msixAssetsDir ("Square44x44Logo" + $s.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $s.Size -Height $s.Size -OutputPath $out -IconScale 0.96
            }

            # Square44x44Logo exact-pixel targetsize + unplated + lightunplated
            foreach ($sz in @(16, 24, 32, 48, 256)) {
                $stdPath = Join-Path $msixAssetsDir "Square44x44Logo.targetsize-$sz.png"
                $unplatedPath = Join-Path $msixAssetsDir "Square44x44Logo.targetsize-${sz}_altform-unplated.png"
                $lightPath = Join-Path $msixAssetsDir "Square44x44Logo.targetsize-${sz}_altform-lightunplated.png"

                Resize-PngCanvas -Source $masterIconImg -Width $sz -Height $sz -OutputPath $stdPath -IconScale 0.92
                Resize-PngCanvas -Source $masterIconImg -Width $sz -Height $sz -OutputPath $unplatedPath -IconScale 1.0
                Resize-PngCanvas -Source $masterIconLightImg -Width $sz -Height $sz -OutputPath $lightPath -IconScale 1.0
            }

            # Square150x150Logo (Medium Start tile)
            foreach ($entry in @(
                @{ Suffix = ''; Size = 150 },
                @{ Suffix = '.scale-125'; Size = 188 },
                @{ Suffix = '.scale-150'; Size = 225 },
                @{ Suffix = '.scale-200'; Size = 300 },
                @{ Suffix = '.scale-400'; Size = 600 }
            )) {
                $out = Join-Path $msixAssetsDir ("Square150x150Logo" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.Size -Height $entry.Size -OutputPath $out -IconScale 0.62
            }

            # SmallTile (Square71x71Logo)
            foreach ($entry in @(
                @{ Suffix = ''; Size = 71 },
                @{ Suffix = '.scale-125'; Size = 89 },
                @{ Suffix = '.scale-150'; Size = 107 },
                @{ Suffix = '.scale-200'; Size = 142 },
                @{ Suffix = '.scale-400'; Size = 284 }
            )) {
                $out = Join-Path $msixAssetsDir ("SmallTile" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.Size -Height $entry.Size -OutputPath $out -IconScale 0.72
            }

            # LargeTile (Square310x310Logo)
            foreach ($entry in @(
                @{ Suffix = ''; Size = 310 },
                @{ Suffix = '.scale-125'; Size = 388 },
                @{ Suffix = '.scale-150'; Size = 465 },
                @{ Suffix = '.scale-200'; Size = 620 },
                @{ Suffix = '.scale-400'; Size = 1240 }
            )) {
                $out = Join-Path $msixAssetsDir ("LargeTile" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.Size -Height $entry.Size -OutputPath $out -IconScale 0.56
            }

            # Wide310x150Logo
            foreach ($entry in @(
                @{ Suffix = ''; W = 310; H = 150 },
                @{ Suffix = '.scale-125'; W = 388; H = 188 },
                @{ Suffix = '.scale-150'; W = 465; H = 225 },
                @{ Suffix = '.scale-200'; W = 620; H = 300 },
                @{ Suffix = '.scale-400'; W = 1240; H = 600 }
            )) {
                $out = Join-Path $msixAssetsDir ("Wide310x150Logo" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.W -Height $entry.H -OutputPath $out -IconScale 0.64
            }

            # StoreLogo (50x50 + scales)
            foreach ($entry in @(
                @{ Suffix = ''; Size = 50 },
                @{ Suffix = '.scale-125'; Size = 63 },
                @{ Suffix = '.scale-150'; Size = 75 },
                @{ Suffix = '.scale-200'; Size = 100 },
                @{ Suffix = '.scale-400'; Size = 200 }
            )) {
                $out = Join-Path $msixAssetsDir ("StoreLogo" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.Size -Height $entry.Size -OutputPath $out -IconScale 0.90
            }

            # SplashScreen (620x300 + scales)
            foreach ($entry in @(
                @{ Suffix = ''; W = 620; H = 300 },
                @{ Suffix = '.scale-125'; W = 775; H = 375 },
                @{ Suffix = '.scale-150'; W = 930; H = 450 },
                @{ Suffix = '.scale-200'; W = 1240; H = 600 }
            )) {
                $out = Join-Path $msixAssetsDir ("SplashScreen" + $entry.Suffix + ".png")
                Resize-PngCanvas -Source $masterIconImg -Width $entry.W -Height $entry.H -OutputPath $out -IconScale 0.62
            }

            # LockScreenLogo (24x24 + scale-200)
            Resize-PngCanvas -Source $masterIconImg -Width 24 -Height 24 -OutputPath (Join-Path $msixAssetsDir 'LockScreenLogo.png') -IconScale 0.92
            Resize-PngCanvas -Source $masterIconImg -Width 48 -Height 48 -OutputPath (Join-Path $msixAssetsDir 'LockScreenLogo.scale-200.png') -IconScale 0.92

            # Toast notification logo override (AppLogo.png 96x96)
            Resize-PngCanvas -Source $masterIconImg -Width 96 -Height 96 -OutputPath (Join-Path $msixAssetsDir 'AppLogo.png') -IconScale 0.94

            # Multi-size trayicon.ico (16, 24, 32, 48, 256)
            $icoFrames = @(16, 24, 32, 48, 256) | ForEach-Object {
                Join-Path $msixAssetsDir "Square44x44Logo.targetsize-${_}_altform-unplated.png"
            }
            New-MultiSizeIco -PngPaths $icoFrames -OutputPath (Join-Path $msixAssetsDir 'trayicon.ico')
        }

        if ($includeStore) {
            Write-Host "Generating 7 Partner Center Store artwork PNGs in $storeAssetsDir ..."
            New-Item -ItemType Directory -Path $storeAssetsDir -Force | Out-Null

            # Remove legacy PascalCase filenames if present
            foreach ($legacyName in @('Icon.png', 'StoreLogoSquare.png', 'StoreLogo9x16.png', 'PromotionalArt16x9.png', 'BoxArt.png', 'FeatureBanner.png', 'CompactBanner.png')) {
                $legacyPath = Join-Path $storeAssetsDir $legacyName
                if (Test-Path -LiteralPath $legacyPath) {
                    Remove-Item -LiteralPath $legacyPath -Force
                }
            }

            # 1. Icon (300x300) - full-bleed 1:1 brand mark plate (no text)
            $iconPlateHtml = @"
<!DOCTYPE html><html><head><style>
html,body{margin:0;padding:0;width:300px;height:300px;overflow:hidden;background:radial-gradient(circle at 50% 45%, rgba(41,182,246,0.34) 0%, rgba(2,136,209,0.10) 52%, rgba(7,27,46,0) 76%), linear-gradient(135deg,#061728 0%,#0B2E4E 55%,#051B30 100%);display:flex;align-items:center;justify-content:center}
.icon{width:248px;height:248px;filter:drop-shadow(0 12px 18px rgba(2,16,29,0.52))}
.icon svg{width:248px;height:248px;display:block}
</style></head><body><div class="icon">$icon1080Svg</div></body></html>
"@
            Render-HtmlToPng -Html $iconPlateHtml -Width 300 -Height 300 -OutputPath (Join-Path $storeAssetsDir 'store-logo-300x300.png') -Transparent $false

            # 2. StoreLogo9x16 (1440x2160) - titled brand card in upper two-thirds (0..1440px) + bottom-third fade
            $posterHtml = @"
<!DOCTYPE html><html><head><style>
*{box-sizing:border-box}
html,body{margin:0;padding:0;width:1440px;height:2160px;overflow:hidden;font-family:"Segoe UI Variable","Segoe UI",system-ui,sans-serif;background:radial-gradient(circle at 50% 28%, rgba(41,182,246,0.36) 0%, rgba(2,136,209,0.12) 38%, rgba(6,23,40,0) 64%), linear-gradient(165deg,#061728 0%,#0B2E4E 48%,#051B30 100%);position:relative;color:#FFFFFF}
.ring1{position:absolute;left:50%;top:560px;width:820px;height:820px;transform:translate(-50%,-50%);border-radius:50%;border:2px solid rgba(79,195,247,0.18)}
.ring2{position:absolute;left:50%;top:560px;width:1080px;height:1080px;transform:translate(-50%,-50%);border-radius:50%;border:2px dashed rgba(79,195,247,0.11)}
.safe-zone{position:absolute;left:0;top:0;width:1440px;height:1440px;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:120px 100px 80px;text-align:center}
.icon{width:540px;height:540px;filter:drop-shadow(0 32px 48px rgba(2,16,29,0.58));margin-bottom:68px}
.icon svg{width:540px;height:540px;display:block}
.title{margin:0;font-size:96px;font-weight:700;letter-spacing:-0.025em;line-height:1.08;color:#FFFFFF;text-shadow:0 8px 24px rgba(2,16,29,0.55)}
.subtitle{margin:28px 0 0;font-size:44px;font-weight:450;letter-spacing:0.01em;color:#B3E5FC}
.fade{position:absolute;left:0;bottom:0;width:1440px;height:780px;background:linear-gradient(180deg, rgba(4,16,29,0) 0%, rgba(4,16,29,0.62) 55%, rgba(3,11,20,0.95) 100%)}
</style></head><body><div class="ring1"></div><div class="ring2"></div><div class="safe-zone"><div class="icon">$icon1080Svg</div><h1 class="title">Home Assistant<br/>App for Windows</h1><p class="subtitle">Native Windows 11 Companion</p></div><div class="fade"></div></body></html>
"@
            Render-HtmlToPng -Html $posterHtml -Width 1440 -Height 2160 -OutputPath (Join-Path $storeAssetsDir 'poster-art-1440x2160.png') -Transparent $false

            # 3. StoreLogoSquare (1080x1080) - titled brand card in upper two-thirds (0..720px) + bottom-third fade
            $boxArtHtml = @"
<!DOCTYPE html><html><head><style>
*{box-sizing:border-box}
html,body{margin:0;padding:0;width:1080px;height:1080px;overflow:hidden;font-family:"Segoe UI Variable","Segoe UI",system-ui,sans-serif;background:radial-gradient(circle at 50% 34%, rgba(41,182,246,0.36) 0%, rgba(2,136,209,0.12) 44%, rgba(6,23,40,0) 70%), linear-gradient(145deg,#061728 0%,#0B2E4E 50%,#051B30 100%);position:relative;color:#FFFFFF}
.ring1{position:absolute;left:50%;top:320px;width:540px;height:540px;transform:translate(-50%,-50%);border-radius:50%;border:2px solid rgba(79,195,247,0.18)}
.ring2{position:absolute;left:50%;top:320px;width:740px;height:740px;transform:translate(-50%,-50%);border-radius:50%;border:2px dashed rgba(79,195,247,0.10)}
.safe-zone{position:absolute;left:0;top:0;width:1080px;height:720px;display:flex;flex-direction:column;align-items:center;justify-content:center;padding:56px 72px 24px;text-align:center}
.icon{width:340px;height:340px;filter:drop-shadow(0 24px 36px rgba(2,16,29,0.56));margin-bottom:36px}
.icon svg{width:340px;height:340px;display:block}
.title{margin:0;font-size:66px;font-weight:700;letter-spacing:-0.025em;line-height:1.1;color:#FFFFFF;text-shadow:0 6px 18px rgba(2,16,29,0.55)}
.subtitle{margin:16px 0 0;font-size:30px;font-weight:450;color:#B3E5FC}
.fade{position:absolute;left:0;bottom:0;width:1080px;height:400px;background:linear-gradient(180deg, rgba(4,16,29,0) 0%, rgba(4,16,29,0.62) 56%, rgba(3,11,20,0.95) 100%)}
</style></head><body><div class="ring1"></div><div class="ring2"></div><div class="safe-zone"><div class="icon">$icon1080Svg</div><h1 class="title">Home Assistant</h1><p class="subtitle">Native Windows 11 Companion</p></div><div class="fade"></div></body></html>
"@
            Render-HtmlToPng -Html $boxArtHtml -Width 1080 -Height 1080 -OutputPath (Join-Path $storeAssetsDir 'box-art-1080x1080.png') -Transparent $false

            # 4. PromotionalArt16x9 (1920x1080) - strictly text-free & UI-free hero motif in upper two-thirds + bottom-third fade
            Copy-Item -LiteralPath $masterWidePath -Destination (Join-Path $storeAssetsDir 'super-hero-1920x1080.png') -Force

            # 5. SquareIcon358X358 (358x358) - full-bleed 1:1 brand mark plate (no text)
            $sq358Html = @"
<!DOCTYPE html><html><head><style>
html,body{margin:0;padding:0;width:358px;height:358px;overflow:hidden;background:radial-gradient(circle at 50% 45%, rgba(41,182,246,0.34) 0%, rgba(2,136,209,0.10) 52%, rgba(7,27,46,0) 76%), linear-gradient(135deg,#061728 0%,#0B2E4E 55%,#051B30 100%);display:flex;align-items:center;justify-content:center}
.icon{width:296px;height:296px;filter:drop-shadow(0 14px 22px rgba(2,16,29,0.52))}
.icon svg{width:296px;height:296px;display:block}
</style></head><body><div class="icon">$icon1080Svg</div></body></html>
"@
            Render-HtmlToPng -Html $sq358Html -Width 358 -Height 358 -OutputPath (Join-Path $storeAssetsDir 'square-icon-358x358.png') -Transparent $false

            # 6. BackgroundImage1000X800 (1000x800) - strictly text-free & UI-free ambient canvas in upper two-thirds + bottom-third fade
            $bg1000Html = @"
<!DOCTYPE html><html><head><style>
html,body{margin:0;padding:0;width:1000px;height:800px;overflow:hidden;background:radial-gradient(circle at 50% 35%, rgba(41,182,246,0.36) 0%, rgba(2,136,209,0.12) 44%, rgba(6,23,40,0) 70%), linear-gradient(145deg,#061728 0%,#0B2E4E 50%,#051B30 100%);position:relative}
.ring1{position:absolute;left:50%;top:285px;width:440px;height:440px;transform:translate(-50%,-50%);border-radius:50%;border:2px solid rgba(79,195,247,0.20)}
.ring2{position:absolute;left:50%;top:285px;width:620px;height:620px;transform:translate(-50%,-50%);border-radius:50%;border:2px dashed rgba(79,195,247,0.12)}
.ring3{position:absolute;left:50%;top:285px;width:820px;height:820px;transform:translate(-50%,-50%);border-radius:50%;border:1.5px solid rgba(79,195,247,0.07)}
.icon{position:absolute;left:50%;top:285px;width:300px;height:300px;transform:translate(-50%,-50%);filter:drop-shadow(0 22px 32px rgba(2,16,29,0.56))}
.icon svg{width:300px;height:300px;display:block}
.fade{position:absolute;left:0;bottom:0;width:1000px;height:310px;background:linear-gradient(180deg, rgba(4,16,29,0) 0%, rgba(4,16,29,0.62) 56%, rgba(3,11,20,0.95) 100%)}
</style></head><body><div class="ring1"></div><div class="ring2"></div><div class="ring3"></div><div class="icon">$icon1080Svg</div><div class="fade"></div></body></html>
"@
            Render-HtmlToPng -Html $bg1000Html -Width 1000 -Height 800 -OutputPath (Join-Path $storeAssetsDir 'background-1000x800.png') -Transparent $false

            # 7. PromotionalArtwork414X180 (414x180) - horizontal compact banner (icon on left ~68% height + title & subtitle on right)
            $promo414Html = @"
<!DOCTYPE html><html><head><style>
*{box-sizing:border-box}
html{margin:0;padding:0;width:414px;height:180px;overflow:hidden;background:#061728}
body{margin:0;padding:0 24px;width:414px;height:180px;overflow:hidden;font-family:"Segoe UI Variable","Segoe UI",system-ui,sans-serif;background:radial-gradient(circle at 24% 50%, rgba(41,182,246,0.34) 0%, rgba(2,136,209,0.10) 48%, rgba(6,23,40,0) 76%), linear-gradient(135deg,#061728 0%,#0B2E4E 55%,#051B30 100%);display:flex;align-items:center;gap:20px;color:#FFFFFF}
.icon{width:122px;height:122px;flex:0 0 122px;filter:drop-shadow(0 8px 14px rgba(2,16,29,0.52))}
.icon svg{width:122px;height:122px;display:block}
.copy{display:flex;flex-direction:column;gap:6px;min-width:0}
.title{margin:0;font-size:26px;font-weight:700;letter-spacing:-0.02em;line-height:1.15;color:#FFFFFF}
.subtitle{margin:0;font-size:14.5px;font-weight:450;line-height:1.25;color:#B3E5FC}
</style></head><body><div class="icon">$icon1080Svg</div><div class="copy"><h1 class="title">HA Windows</h1><p class="subtitle">Home Assistant Companion</p></div></body></html>
"@
            Render-HtmlToPng -Html $promo414Html -Width 414 -Height 180 -OutputPath (Join-Path $storeAssetsDir 'promotional-414x180.png') -Transparent $false
        }
    } finally {
        $masterIconImg.Dispose()
        $masterIconLightImg.Dispose()
        $masterWideImg.Dispose()
    }

    Write-Host 'Asset generation complete.'
} finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
