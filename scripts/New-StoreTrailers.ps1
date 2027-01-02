[CmdletBinding()]
param(
    [string]$RepoRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $RepoRoot) {
    $RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
} else {
    $RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path
}

$ffmpegCmd = Get-Command ffmpeg -ErrorAction SilentlyContinue
if (-not $ffmpegCmd) {
    throw 'ffmpeg is required on PATH to encode Partner Center compliant trailers.'
}
$ffmpegExe = $ffmpegCmd.Source

$screenshotsDir = Join-Path $RepoRoot 'store\screenshots'
$assetsDir = Join-Path $RepoRoot 'store\assets'
$trailersDir = Join-Path $RepoRoot 'store\trailers'
New-Item -ItemType Directory -Path $trailersDir -Force | Out-Null

$slides = @(
    @{ Path = (Join-Path $assetsDir 'super-hero-1920x1080.png'); Duration = 3.0; Caption = 'Home Assistant App for Windows -- a native Windows 11 companion for your smart home.' },
    @{ Path = (Join-Path $screenshotsDir '01-dashboard.png'); Duration = 4.0; Caption = 'Control lights, climate, energy, and security from an embedded Home Assistant dashboard.' },
    @{ Path = (Join-Path $screenshotsDir '02-dashboard-light.png'); Duration = 3.5; Caption = 'Adapts seamlessly to Windows 11 Fluent dark and light themes.' },
    @{ Path = (Join-Path $screenshotsDir '03-sensors.png'); Duration = 4.0; Caption = 'Expose 40 individually toggleable Windows battery, hardware, network, display, and audio sensors.' },
    @{ Path = (Join-Path $screenshotsDir '04-sensors-privacy-filter.png'); Duration = 3.5; Caption = 'Filter live sensors and report microphone, camera, and active-window state to automations.' },
    @{ Path = (Join-Path $screenshotsDir '05-notifications.png'); Duration = 4.0; Caption = 'Receive real-time actionable Windows toast notifications over Home Assistant WebSocket.' },
    @{ Path = (Join-Path $screenshotsDir '06-system-tray.png'); Duration = 3.0; Caption = 'Keep sensors and alerts running quietly in the Windows system tray.' },
    @{ Path = (Join-Path $screenshotsDir '07-settings-connection.png'); Duration = 3.5; Caption = 'Configure startup tasks, update intervals, and locally encrypted server credentials.' },
    @{ Path = (Join-Path $screenshotsDir '09-setup-connect.png'); Duration = 3.5; Caption = 'Connect directly to your local or remote Home Assistant server with OAuth2 and zero telemetry.' }
)

foreach ($s in $slides) {
    if (-not (Test-Path -LiteralPath $s.Path)) {
        throw "Required slide image not found: $($s.Path). Run New-StoreAssets.ps1 and New-StoreScreenshots.ps1 first."
    }
}

$fadeDuration = 0.5
$videoPath = Join-Path $trailersDir '01-ha-windows-overview.mp4'
$thumbPath = Join-Path $trailersDir '01-ha-windows-overview-thumbnail.png'
$vttPath = Join-Path $trailersDir '01-ha-windows-overview.en-US.vtt'

# Build ffmpeg filter_complex with smooth crossfades across all 1920x1080 slides
$inputArgs = New-Object System.Collections.Generic.List[string]
$filterParts = New-Object System.Collections.Generic.List[string]

$totalDuration = 0.0
for ($i = 0; $i -lt $slides.Count; $i++) {
    $dur = [double]$slides[$i].Duration
    $inputArgs.Add('-loop')
    $inputArgs.Add('1')
    $inputArgs.Add('-t')
    $inputArgs.Add($dur.ToString('0.###', [System.Globalization.CultureInfo]::InvariantCulture))
    $inputArgs.Add('-i')
    $inputArgs.Add($slides[$i].Path)

    $filterParts.Add("[$i`:v]scale=1920:1080:force_original_aspect_ratio=decrease,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30,format=yuv420p[v$i]")

    if ($i -eq 0) {
        $totalDuration = $dur
    } else {
        $totalDuration += ($dur - $fadeDuration)
    }
}

# Add silent stereo 48 kHz AAC audio source (Partner Center requires stereo AAC-LC audio stream)
$audioIndex = $slides.Count
$inputArgs.Add('-f')
$inputArgs.Add('lavfi')
$inputArgs.Add('-t')
$inputArgs.Add($totalDuration.ToString('0.###', [System.Globalization.CultureInfo]::InvariantCulture))
$inputArgs.Add('-i')
$inputArgs.Add('anullsrc=channel_layout=stereo:sample_rate=48000')

$prevLabel = 'v0'
$offset = [double]$slides[0].Duration - $fadeDuration
for ($i = 1; $i -lt $slides.Count; $i++) {
    $nextLabel = if ($i -eq ($slides.Count - 1)) { 'vout' } else { "xf$i" }
    $offsetStr = $offset.ToString('0.###', [System.Globalization.CultureInfo]::InvariantCulture)
    $fadeStr = $fadeDuration.ToString('0.###', [System.Globalization.CultureInfo]::InvariantCulture)
    $filterParts.Add("[$prevLabel][v$i]xfade=transition=fade:duration=${fadeStr}:offset=${offsetStr}[$nextLabel]")
    $prevLabel = $nextLabel
    $offset += ([double]$slides[$i].Duration - $fadeDuration)
}

$filterComplex = ($filterParts -join ';')

$ffArgs = New-Object System.Collections.Generic.List[string]
$ffArgs.Add('-y')
$ffArgs.Add('-hide_banner')
$ffArgs.Add('-loglevel')
$ffArgs.Add('error')
foreach ($a in $inputArgs) { $ffArgs.Add($a) }
$ffArgs.Add('-filter_complex')
$ffArgs.Add($filterComplex)
$ffArgs.Add('-map')
$ffArgs.Add('[vout]')
$ffArgs.Add('-map')
$ffArgs.Add("${audioIndex}:a")
# Exact Partner Center H.264 High L4.1 + closed GOP 15 + 2 B-frames + CABAC
$ffArgs.Add('-c:v')
$ffArgs.Add('libx264')
$ffArgs.Add('-profile:v')
$ffArgs.Add('high')
$ffArgs.Add('-level:v')
$ffArgs.Add('4.1')
$ffArgs.Add('-pix_fmt')
$ffArgs.Add('yuv420p')
$ffArgs.Add('-r')
$ffArgs.Add('30')
$ffArgs.Add('-g')
$ffArgs.Add('15')
$ffArgs.Add('-keyint_min')
$ffArgs.Add('15')
$ffArgs.Add('-sc_threshold')
$ffArgs.Add('0')
$ffArgs.Add('-bf')
$ffArgs.Add('2')
$ffArgs.Add('-flags')
$ffArgs.Add('+cgop')
$ffArgs.Add('-coder')
$ffArgs.Add('1')
$ffArgs.Add('-crf')
$ffArgs.Add('23')
$ffArgs.Add('-x264-params')
$ffArgs.Add('b-pyramid=none:b-adapt=0:closed-gop=1:cabac=1')
# Exact Partner Center AAC-LC stereo 48 kHz 384 kbps
$ffArgs.Add('-c:a')
$ffArgs.Add('aac')
$ffArgs.Add('-profile:a')
$ffArgs.Add('aac_low')
$ffArgs.Add('-ac')
$ffArgs.Add('2')
$ffArgs.Add('-ar')
$ffArgs.Add('48000')
$ffArgs.Add('-b:a')
$ffArgs.Add('384k')
# Fast Start (moov before mdat) and no edit lists
$ffArgs.Add('-movflags')
$ffArgs.Add('+faststart')
$ffArgs.Add('-use_editlist')
$ffArgs.Add('0')
$ffArgs.Add('-shortest')
$ffArgs.Add($videoPath)

Write-Host "Encoding Partner Center compliant trailer: $videoPath ..."
& $ffmpegExe @ffArgs
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $videoPath)) {
    throw "ffmpeg failed encoding $videoPath with exit code $LASTEXITCODE"
}

# Extract a distinct 1920x1080 PNG thumbnail from the encoded video (mid-first dashboard frame, guaranteed unique from source PNGs)
Write-Host "Extracting trailer thumbnail: $thumbPath ..."
& $ffmpegExe -y -hide_banner -loglevel error -ss 4.5 -i $videoPath -frames:v 1 -vf 'scale=1920:1080' $thumbPath
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $thumbPath)) {
    throw "ffmpeg failed extracting thumbnail $thumbPath with exit code $LASTEXITCODE"
}

function Format-VttTimestamp {
    param([double]$Seconds)
    $ts = [TimeSpan]::FromSeconds($Seconds)
    return ('{0:00}:{1:00}:{2:00}.{3:000}' -f [int]$ts.TotalHours, $ts.Minutes, $ts.Seconds, $ts.Milliseconds)
}

# Write synchronized WebVTT closed captions
$vttLines = New-Object System.Collections.Generic.List[string]
$vttLines.Add('WEBVTT')
$vttLines.Add('')

$cursor = 0.0
for ($i = 0; $i -lt $slides.Count; $i++) {
    $dur = [double]$slides[$i].Duration
    $start = $cursor
    $end = if ($i -eq ($slides.Count - 1)) { $totalDuration } else { $cursor + $dur - $fadeDuration }
    $vttLines.Add("$(Format-VttTimestamp -Seconds $start) --> $(Format-VttTimestamp -Seconds $end)")
    $vttLines.Add($slides[$i].Caption)
    $vttLines.Add('')
    $cursor = $end
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($vttPath, (($vttLines -join "`n").TrimEnd() + "`n"), $utf8NoBom)

Write-Host "Trailer generation complete: $videoPath ($([Math]::Round((Get-Item -LiteralPath $videoPath).Length / 1KB, 1)) KB)"
