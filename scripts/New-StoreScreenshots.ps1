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

$iconSvgPath = Join-Path $RepoRoot 'assets\icon.svg'
$outDir = Join-Path $RepoRoot 'store\screenshots'
New-Item -ItemType Directory -Path $outDir -Force | Out-Null

# Remove legacy screenshot filenames so only canonical views remain
foreach ($legacy in @('02-sensors.png', '03-notifications.png', '04-settings.png')) {
    $legacyPath = Join-Path $outDir $legacy
    if (Test-Path -LiteralPath $legacyPath) {
        Remove-Item -LiteralPath $legacyPath -Force
    }
}

function Find-EdgeExecutable {
    $candidates = @(
        'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe',
        'C:\Program Files\Microsoft\Edge\Application\msedge.exe'
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    $cmd = Get-Command msedge -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    return $null
}

$edgeExe = Find-EdgeExecutable
if (-not $edgeExe) {
    throw 'Microsoft Edge (msedge.exe) is required to render Store screenshots.'
}

$iconSvg18 = (Get-Content -LiteralPath $iconSvgPath -Raw) -replace 'width="48"\s+height="48"', 'width="18" height="18"'
$iconSvg24 = (Get-Content -LiteralPath $iconSvgPath -Raw) -replace 'width="48"\s+height="48"', 'width="24" height="24"'
$iconSvg44 = (Get-Content -LiteralPath $iconSvgPath -Raw) -replace 'width="48"\s+height="48"', 'width="44" height="44"'

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-screenshots-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

function Render-HtmlScreenshot {
    param(
        [Parameter(Mandatory)][string]$FileName,
        [Parameter(Mandatory)][string]$Html
    )

    $id = [Guid]::NewGuid().ToString('N')
    $htmlPath = Join-Path $tempRoot "$id.html"
    $profDir = Join-Path $tempRoot "prof-$id"
    $outPath = Join-Path $outDir $FileName
    $errPath = Join-Path $tempRoot "$id.err"
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($htmlPath, $Html, $utf8NoBom)
    $uri = [System.Uri]::new($htmlPath).AbsoluteUri

    $args = @(
        '--headless=new',
        "--user-data-dir=`"$profDir`"",
        '--disable-gpu',
        '--hide-scrollbars',
        '--window-size=1920,1080',
        '--force-device-scale-factor=1',
        "--screenshot=`"$outPath`"",
        "`"$uri`""
    )

    $proc = Start-Process -FilePath $edgeExe -ArgumentList $args -Wait -PassThru -NoNewWindow -RedirectStandardError $errPath
    if ($proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $outPath)) {
        $errText = if (Test-Path -LiteralPath $errPath) { Get-Content -LiteralPath $errPath -Raw } else { '' }
        throw "Failed to render screenshot $FileName. Exit=$($proc.ExitCode). $errText"
    }
    Write-Host "Rendered $outPath"
}

function Build-AppWindowHtml {
    param(
        [Parameter(Mandatory)][string]$ActiveNav,
        [Parameter(Mandatory)][string]$WindowBodyHtml,
        [ValidateSet('Dark', 'Light')][string]$Theme = 'Dark',
        [string]$OverlayHtml = '',
        [switch]$ShowNavExpanded,
        [switch]$HideNav
    )

    $isLight = ($Theme -eq 'Light')
    $bgShell = if ($isLight) { '#F3F3F3' } else { '#202020' }
    $bgContent = if ($isLight) { '#F9F9F9' } else { '#272727' }
    $bgCard = if ($isLight) { '#FFFFFF' } else { '#2E2E2E' }
    $bgCardAlt = if ($isLight) { '#FBFBFB' } else { '#323232' }
    $bgInput = if ($isLight) { '#FFFFFF' } else { '#2B2B2B' }
    $bgBtn = if ($isLight) { '#FFFFFF' } else { '#353535' }
    $border = if ($isLight) { 'rgba(0,0,0,0.08)' } else { 'rgba(255,255,255,0.08)' }
    $borderStrong = if ($isLight) { 'rgba(0,0,0,0.14)' } else { 'rgba(255,255,255,0.14)' }
    $textPrimary = if ($isLight) { '#1A1A1A' } else { '#FFFFFF' }
    $textSecondary = if ($isLight) { '#5E5E5E' } else { '#B4B4B4' }
    $accent = if ($isLight) { '#0067C0' } else { '#4CC2FF' }
    $accentText = if ($isLight) { '#FFFFFF' } else { '#001E2E' }
    $navActiveBg = if ($isLight) { 'rgba(0,0,0,0.05)' } else { 'rgba(255,255,255,0.07)' }
    $navWidth = if ($ShowNavExpanded) { '240px' } else { '56px' }

    $dashActive = if ($ActiveNav -eq 'dashboard') { 'active' } else { '' }
    $sensActive = if ($ActiveNav -eq 'sensors') { 'active' } else { '' }
    $settActive = if ($ActiveNav -eq 'settings') { 'active' } else { '' }

    $navHtml = ''
    if (-not $HideNav) {
        $lblDash = if ($ShowNavExpanded) { '<span>Dashboard</span>' } else { '' }
        $lblSens = if ($ShowNavExpanded) { '<span>Sensors</span>' } else { '' }
        $lblSett = if ($ShowNavExpanded) { '<span>Settings</span>' } else { '' }
        $navHtml = @"
<div class="nav">
  <div class="nav-group">
    <div class="nav-item" title="Navigation">&#9776;</div>
    <div class="nav-item $dashActive"><span class="glyph">&#x2302;</span>$lblDash</div>
    <div class="nav-item $sensActive"><span class="glyph">&#x25CE;</span>$lblSens</div>
  </div>
  <div class="nav-group">
    <div class="nav-item $settActive"><span class="glyph">&#x2699;</span>$lblSett</div>
  </div>
</div>
"@
    }

    return @"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<style>
  * { box-sizing: border-box; }
  html, body {
    margin: 0; padding: 0; width: 1920px; height: 1080px; overflow: hidden;
    font-family: "Segoe UI Variable", "Segoe UI", system-ui, sans-serif;
    color: $textPrimary;
    background: $bgShell;
  }
  .window {
    width: 1920px; height: 1080px;
    display: flex; flex-direction: column;
    background: $bgShell;
    position: relative;
  }
  .titlebar {
    height: 36px; flex: 0 0 36px;
    background: $bgShell;
    border-bottom: 1px solid $border;
    display: flex; align-items: center; justify-content: space-between;
    padding: 0 0 0 16px;
  }
  .titlebar-left {
    display: flex; align-items: center; gap: 10px;
    font-size: 13px; color: $textPrimary; font-weight: 450;
  }
  .win-btns { display: flex; height: 36px; }
  .win-btn {
    width: 46px; height: 36px; display: flex; align-items: center; justify-content: center;
    color: $textPrimary; font-size: 12px; opacity: 0.85;
  }
  .app-shell { flex: 1; display: flex; min-height: 0; }
  .nav {
    width: $navWidth; flex: 0 0 $navWidth;
    background: $bgShell;
    border-right: 1px solid $border;
    padding: 10px 6px;
    display: flex; flex-direction: column; justify-content: space-between;
  }
  .nav-group { display: flex; flex-direction: column; gap: 4px; }
  .nav-item {
    display: flex; align-items: center; gap: 14px;
    height: 40px; padding: 0 12px; border-radius: 6px;
    font-size: 14px; color: $textPrimary; position: relative;
    justify-content: $(if ($ShowNavExpanded) { 'flex-start' } else { 'center' });
  }
  .nav-item.active { background: $navActiveBg; font-weight: 600; }
  .nav-item.active::before {
    content: ""; position: absolute; left: 0; top: 10px; bottom: 10px;
    width: 3px; border-radius: 2px; background: $accent;
  }
  .glyph { font-size: 16px; line-height: 1; }
  .content {
    flex: 1; background: $bgContent;
    padding: 32px 44px; overflow: hidden;
    border-top-left-radius: 8px;
    border-top: 1px solid $border;
    border-left: 1px solid $border;
  }
  .page-title { margin: 0 0 18px; font-size: 32px; font-weight: 600; color: $textPrimary; letter-spacing: -0.015em; }
  .section-hdr { font-size: 15px; font-weight: 600; color: $textPrimary; margin: 22px 0 8px; }
  .muted { color: $textSecondary; font-size: 13.5px; }
  .toolbar { display: flex; gap: 10px; align-items: center; margin-bottom: 18px; }
  .input-box {
    background: $bgInput; border: 1px solid $borderStrong; border-bottom: 2px solid $accent;
    border-radius: 5px; padding: 9px 14px; color: $textPrimary; font-size: 14px; min-width: 320px;
    display: flex; align-items: center; justify-content: space-between;
  }
  .input-placeholder { color: $textSecondary; }
  .btn {
    background: $bgBtn; border: 1px solid $borderStrong;
    border-radius: 5px; padding: 8px 16px; color: $textPrimary; font-size: 14px; font-weight: 450;
  }
  .btn-accent { background: $accent; color: $accentText; border-color: transparent; font-weight: 600; }
  .grid-3 { display: grid; grid-template-columns: repeat(3, 1fr); gap: 20px; }
  .grid-2 { display: grid; grid-template-columns: repeat(2, 1fr); gap: 20px; }
  .card {
    background: $bgCard; border: 1px solid $border;
    border-radius: 8px; padding: 20px 24px;
  }
  .card-title { font-size: 13px; text-transform: uppercase; letter-spacing: 0.06em; color: $accent; margin-bottom: 14px; font-weight: 600; }
  .entity-row {
    display: flex; align-items: center; justify-content: space-between;
    padding: 12px 0; border-bottom: 1px solid $border; font-size: 15px;
  }
  .entity-row:last-child { border-bottom: none; }
  .val { font-size: 15px; color: $accent; font-weight: 600; }
  .pill-on {
    width: 44px; height: 22px; border-radius: 999px; background: $accent;
    display: inline-flex; align-items: center; justify-content: flex-end; padding: 3px;
  }
  .pill-on span { width: 14px; height: 14px; border-radius: 50%; background: $accentText; display: block; }
  .pill-off {
    width: 44px; height: 22px; border-radius: 999px; background: transparent;
    border: 1.5px solid $textSecondary;
    display: inline-flex; align-items: center; justify-content: flex-start; padding: 3px;
  }
  .pill-off span { width: 13px; height: 13px; border-radius: 50%; background: $textSecondary; display: block; }
  .sensor-row {
    display: grid; grid-template-columns: 32px 1fr auto auto; gap: 16px; align-items: center;
    background: $bgCard; border: 1px solid $border;
    border-radius: 6px; padding: 14px 20px; margin-bottom: 8px;
  }
  .sensor-glyph { color: $accent; font-size: 18px; text-align: center; }
  .sensor-name { font-size: 15px; font-weight: 600; color: $textPrimary; }
  .sensor-id { font-size: 12.5px; color: $textSecondary; margin-top: 2px; font-family: Consolas, monospace; }
  .settings-wrap { max-width: 980px; }
  .settings-card {
    display: flex; align-items: center; justify-content: space-between; gap: 18px;
    background: $bgCard; border: 1px solid $border;
    border-radius: 6px; padding: 16px 20px; margin-bottom: 6px;
  }
  .settings-left { display: flex; align-items: center; gap: 16px; }
  .settings-icon { font-size: 18px; width: 24px; text-align: center; color: $textPrimary; opacity: 0.9; }
  .settings-title { font-size: 15px; font-weight: 500; color: $textPrimary; }
  .settings-desc { font-size: 13px; color: $textSecondary; margin-top: 2px; }
  .expander-children {
    background: $bgCardAlt; border: 1px solid $border; border-top: none;
    border-radius: 0 0 6px 6px; margin-top: -6px; margin-bottom: 8px;
  }
  .expander-row {
    display: flex; justify-content: space-between; align-items: center;
    padding: 13px 20px 13px 60px; border-bottom: 1px solid $border; font-size: 14px;
  }
  .expander-row:last-child { border-bottom: none; }
  .ha-topbar {
    display: flex; justify-content: space-between; align-items: center;
    padding: 14px 24px; background: $(if ($isLight) { '#03A9F4' } else { '#101820' });
    color: #FFFFFF; border-radius: 8px; margin-bottom: 22px;
  }
  .ha-tabs { display: flex; gap: 22px; font-size: 14.5px; font-weight: 500; }
  .ha-tab-active { border-bottom: 2px solid $(if ($isLight) { '#FFFFFF' } else { '#4CC2FF' }); padding-bottom: 4px; font-weight: 650; }
</style>
</head>
<body>
  <div class="window">
    <div class="titlebar">
      <div class="titlebar-left">$iconSvg18 <span>HA Windows</span></div>
      <div class="win-btns">
        <div class="win-btn">&minus;</div>
        <div class="win-btn">&#9633;</div>
        <div class="win-btn">&times;</div>
      </div>
    </div>
    <div class="app-shell">
      $navHtml
      <div class="content">
        $WindowBodyHtml
      </div>
    </div>
    $OverlayHtml
  </div>
</body>
</html>
"@
}

try {
    # Shared Home Assistant Lovelace dashboard body
    $dashboardHtml = @"
<div class="ha-topbar">
  <div style="display:flex;align-items:center;gap:14px;">
    $iconSvg24
    <span style="font-size:17px;font-weight:650;">Home Assistant</span>
    <div class="ha-tabs" style="margin-left:20px;">
      <span class="ha-tab-active">Overview</span>
      <span>Energy</span>
      <span>Security</span>
      <span>Office PC</span>
    </div>
  </div>
  <div style="font-size:13px;opacity:0.85;">homeassistant.local:8123 &bull; WebSocket Connected</div>
</div>
<div class="grid-3">
  <div class="card">
    <div class="card-title">Living Room</div>
    <div class="entity-row"><span>Floor Lamp</span><span class="pill-on"><span></span></span></div>
    <div class="entity-row"><span>Ceiling Lights</span><span class="pill-on"><span></span></span></div>
    <div class="entity-row"><span>Media Console</span><span class="pill-off"><span></span></span></div>
    <div class="entity-row"><span>Thermostat</span><span class="val">71 &deg;F</span></div>
    <div class="entity-row"><span>Humidity</span><span class="val">44%</span></div>
  </div>
  <div class="card">
    <div class="card-title">Office PC (Windows Sensors)</div>
    <div class="entity-row"><span>Battery Level</span><span class="val">92% (AC)</span></div>
    <div class="entity-row"><span>CPU Usage</span><span class="val">14%</span></div>
    <div class="entity-row"><span>Memory Usage</span><span class="val">41%</span></div>
    <div class="entity-row"><span>Microphone In Use</span><span class="val">Off</span></div>
    <div class="entity-row"><span>Active Window</span><span class="muted">Code.exe</span></div>
  </div>
  <div class="card">
    <div class="card-title">Security &amp; Presence</div>
    <div class="entity-row"><span>Front Door Lock</span><span class="val">Locked</span></div>
    <div class="entity-row"><span>Garage Door</span><span class="val">Closed</span></div>
    <div class="entity-row"><span>Alarm Panel</span><span class="val">Armed Home</span></div>
    <div class="entity-row"><span>Home Zone</span><span class="val">Home</span></div>
    <div class="entity-row"><span>Last Sensor Sync</span><span class="muted">12s ago</span></div>
  </div>
</div>
<div class="grid-2" style="margin-top:20px;">
  <div class="card">
    <div class="card-title">Energy Today</div>
    <div style="display:flex;justify-content:space-between;align-items:baseline;margin-bottom:14px;">
      <span style="font-size:34px;font-weight:700;">18.4 kWh</span>
      <span class="val">Solar 62% self-consumed</span>
    </div>
    <div style="height:14px;border-radius:7px;background:rgba(128,128,128,0.18);overflow:hidden;">
      <div style="width:62%;height:100%;background:linear-gradient(90deg,#29B6F6,#0288D1);"></div>
    </div>
  </div>
  <div class="card">
    <div class="card-title">Scenes &amp; Quick Controls</div>
    <div style="display:flex;gap:12px;flex-wrap:wrap;margin-top:10px;">
      <div class="btn btn-accent">Focus Mode</div>
      <div class="btn">Meeting Light</div>
      <div class="btn">Movie Time</div>
      <div class="btn">Good Night</div>
    </div>
  </div>
</div>
"@

    # 1. Dashboard (Dark)
    Render-HtmlScreenshot -FileName '01-dashboard.png' -Html (Build-AppWindowHtml -ActiveNav 'dashboard' -Theme 'Dark' -ShowNavExpanded -WindowBodyHtml $dashboardHtml)

    # 2. Dashboard (Light)
    Render-HtmlScreenshot -FileName '02-dashboard-light.png' -Html (Build-AppWindowHtml -ActiveNav 'dashboard' -Theme 'Light' -ShowNavExpanded -WindowBodyHtml $dashboardHtml)

    # 3. Sensors overview (24 Windows sensors)
    $sensorsHtml = @"
<h1 class="page-title">Sensors</h1>
<div class="toolbar">
  <div class="input-box"><span class="input-placeholder">Filter sensors by name or ID...</span><span class="muted">&#x1F50D;</span></div>
  <div class="btn btn-accent">Update All Now</div>
  <div class="btn">Enable All</div>
  <div class="btn">Disable All</div>
</div>
<div class="grid-2">
  <div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Battery Level</div><div class="sensor-id">battery_level</div></div><div class="val">92%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Battery State</div><div class="sensor-id">battery_state</div></div><div class="val">Charging</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">CPU Usage</div><div class="sensor-id">cpu_usage</div></div><div class="val">14.2%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Memory Usage</div><div class="sensor-id">memory_usage</div></div><div class="val">41.8%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Storage Free Space</div><div class="sensor-id">storage_free</div></div><div class="val">318.4 GB</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Network Type</div><div class="sensor-id">network_type</div></div><div class="val">Wi-Fi</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Wi-Fi SSID</div><div class="sensor-id">wifi_ssid</div></div><div class="val">HomeNet-5G</div><span class="pill-on"><span></span></span></div>
  </div>
  <div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">IP Address</div><div class="sensor-id">ip_address</div></div><div class="val">192.168.1.42</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Bluetooth Radio</div><div class="sensor-id">bluetooth_state</div></div><div class="val">On</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Display Count</div><div class="sensor-id">display_count</div></div><div class="val">2</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Audio Output Device</div><div class="sensor-id">audio_device</div></div><div class="val">Studio Speakers</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Audio Volume</div><div class="sensor-id">audio_volume</div></div><div class="val">64%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">System Uptime</div><div class="sensor-id">uptime</div></div><div class="val">3d 14h</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Process Count</div><div class="sensor-id">process_count</div></div><div class="val">168</div><span class="pill-on"><span></span></span></div>
  </div>
</div>
"@
    Render-HtmlScreenshot -FileName '03-sensors.png' -Html (Build-AppWindowHtml -ActiveNav 'sensors' -Theme 'Dark' -ShowNavExpanded -WindowBodyHtml $sensorsHtml)

    # 4. Sensors filtered (Privacy & activity sensors)
    $sensorsFilteredHtml = @"
<h1 class="page-title">Sensors</h1>
<div class="toolbar">
  <div class="input-box"><span>privacy / activity</span><span class="muted">&times;</span></div>
  <div class="btn">Update All Now</div>
  <div class="btn">Enable All</div>
  <div class="btn">Disable All</div>
</div>
<div style="max-width:1100px;">
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Microphone In Use</div><div class="sensor-id">microphone_in_use &bull; Reads Windows CapabilityAccessManager state only</div></div><div class="val">Off</div><span class="pill-on"><span></span></span></div>
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Camera In Use</div><div class="sensor-id">camera_in_use &bull; Reads Windows CapabilityAccessManager state only</div></div><div class="val">Off</div><span class="pill-on"><span></span></span></div>
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Active Window</div><div class="sensor-id">active_window</div></div><div class="val">Code.exe</div><span class="pill-on"><span></span></span></div>
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Screen State</div><div class="sensor-id">screen_state</div></div><div class="val">Unlocked</div><span class="pill-on"><span></span></span></div>
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Windows Theme</div><div class="sensor-id">windows_theme</div></div><div class="val">Dark</div><span class="pill-on"><span></span></span></div>
  <div class="sensor-row"><div class="sensor-glyph">&#x25CE;</div><div><div class="sensor-name">Current User</div><div class="sensor-id">current_user</div></div><div class="val">OFFICE-PC\Alex</div><span class="pill-off"><span></span></span></div>
</div>
"@
    Render-HtmlScreenshot -FileName '04-sensors-privacy-filter.png' -Html (Build-AppWindowHtml -ActiveNav 'sensors' -Theme 'Dark' -ShowNavExpanded -WindowBodyHtml $sensorsFilteredHtml)

    # 5. Real-time WebSocket Windows Toast Notifications
    $toastOverlay = @"
<div style="position:absolute;right:36px;top:72px;width:440px;display:flex;flex-direction:column;gap:16px;">
  <div style="background:rgba(32,32,32,0.97);border:1px solid rgba(255,255,255,0.16);border-radius:10px;padding:18px 20px;box-shadow:0 22px 54px rgba(0,0,0,0.65);">
    <div style="display:flex;align-items:center;justify-content:space-between;margin-bottom:12px;">
      <div style="display:flex;align-items:center;gap:10px;font-size:13px;color:#B4D8F0;">$iconSvg18 <span>HA Windows</span></div>
      <span style="font-size:12px;color:#9E9E9E;">Just now</span>
    </div>
    <div style="font-size:16px;font-weight:650;color:#FFFFFF;margin-bottom:6px;">Front Door Motion Detected</div>
    <div style="font-size:14px;color:#D6D6D6;line-height:1.45;">Person detected at Front Porch camera. Tap an action to respond directly from Windows.</div>
    <div style="display:grid;grid-template-columns:1fr 1fr;gap:10px;margin-top:16px;">
      <div style="background:#383838;border:1px solid rgba(255,255,255,0.12);border-radius:5px;padding:9px;text-align:center;font-size:13.5px;color:#FFFFFF;">Unlock Door</div>
      <div style="background:#383838;border:1px solid rgba(255,255,255,0.12);border-radius:5px;padding:9px;text-align:center;font-size:13.5px;color:#FFFFFF;">View Camera</div>
    </div>
  </div>
  <div style="background:rgba(32,32,32,0.97);border:1px solid rgba(255,255,255,0.14);border-radius:10px;padding:18px 20px;box-shadow:0 18px 46px rgba(0,0,0,0.58);">
    <div style="display:flex;align-items:center;justify-content:space-between;margin-bottom:10px;">
      <div style="display:flex;align-items:center;gap:10px;font-size:13px;color:#B4D8F0;">$iconSvg18 <span>HA Windows</span></div>
      <span style="font-size:12px;color:#9E9E9E;">2m ago</span>
    </div>
    <div style="font-size:15.5px;font-weight:650;color:#FFFFFF;margin-bottom:5px;">Office Focus Automation</div>
    <div style="font-size:14px;color:#D6D6D6;line-height:1.45;">Camera became active on OFFICE-PC -- desk lamp set to neutral white (4000K).</div>
  </div>
</div>
"@
    Render-HtmlScreenshot -FileName '05-notifications.png' -Html (Build-AppWindowHtml -ActiveNav 'dashboard' -Theme 'Dark' -WindowBodyHtml $dashboardHtml -OverlayHtml $toastOverlay)

    # 6. System Tray background mode & authentic MenuFlyout
    $trayHtml = @"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<style>
  * { box-sizing: border-box; }
  html, body {
    margin: 0; padding: 0; width: 1920px; height: 1080px; overflow: hidden;
    font-family: "Segoe UI Variable", "Segoe UI", system-ui, sans-serif;
    color: #FFFFFF;
    background:
      radial-gradient(circle at 26% 32%, rgba(41,182,246,0.30), transparent 46%),
      radial-gradient(circle at 76% 64%, rgba(2,119,189,0.28), transparent 48%),
      linear-gradient(145deg, #061728 0%, #0A2540 52%, #041322 100%);
  }
  .desktop { width: 1920px; height: 1080px; position: relative; }
  .mini-win {
    position: absolute; left: 110px; top: 88px; width: 1120px; height: 610px;
    background: #202020; border: 1px solid rgba(255,255,255,0.14); border-radius: 10px;
    overflow: hidden; box-shadow: 0 28px 72px rgba(0,0,0,0.55); display: flex; flex-direction: column;
  }
  .mini-tb {
    height: 36px; background: #1C1C1C; border-bottom: 1px solid rgba(255,255,255,0.08);
    display: flex; align-items: center; justify-content: space-between; padding: 0 16px; font-size: 13px;
  }
  .mini-body { flex: 1; background: #272727; padding: 26px 32px; }
  .tray-flyout {
    position: absolute; right: 240px; top: 340px; width: 280px;
    background: rgba(40,40,40,0.98); border: 1px solid rgba(255,255,255,0.15);
    border-radius: 10px; padding: 8px; box-shadow: 0 22px 54px rgba(0,0,0,0.65);
  }
  .tray-item { padding: 12px 16px; border-radius: 6px; font-size: 15px; color: #F2F2F2; }
  .tray-item.hl { background: rgba(76,194,255,0.22); color: #FFFFFF; font-weight: 600; }
  .tray-sep { height: 1px; background: rgba(255,255,255,0.10); margin: 6px 10px; }
  .overflow-box {
    position: absolute; right: 240px; top: 615px; width: 280px;
    background: rgba(34,34,34,0.96); border: 1px solid rgba(255,255,255,0.14);
    border-radius: 10px; padding: 16px 20px; display: flex; align-items: center; gap: 14px;
    box-shadow: 0 16px 40px rgba(0,0,0,0.55);
  }
  .taskbar {
    position: absolute; left: 0; right: 0; bottom: 0; height: 52px;
    background: rgba(26,26,26,0.92); border-top: 1px solid rgba(255,255,255,0.10);
    display: flex; align-items: center; justify-content: flex-end; padding: 0 24px; gap: 18px;
    font-size: 13px; color: #E2E2E2;
  }
  .tray-pill {
    display: inline-flex; align-items: center; gap: 8px; padding: 6px 10px;
    border-radius: 6px; background: rgba(255,255,255,0.10); border: 1px solid rgba(76,194,255,0.45);
  }
</style>
</head>
<body>
  <div class="desktop">
    <div class="mini-win">
      <div class="mini-tb">
        <div style="display:flex;align-items:center;gap:10px;">$iconSvg18 <span>HA Windows</span></div>
        <div style="display:flex;gap:18px;opacity:0.8;"><span>&minus;</span><span>&#9633;</span><span>&times;</span></div>
      </div>
      <div class="mini-body">
        <div style="font-size:24px;font-weight:600;margin-bottom:16px;">Background Services Active</div>
        <div style="display:grid;grid-template-columns:repeat(2,1fr);gap:16px;">
          <div style="background:#2F2F2F;border:1px solid rgba(255,255,255,0.08);border-radius:8px;padding:18px;">
            <div style="font-size:12.5px;text-transform:uppercase;color:#4CC2FF;font-weight:600;margin-bottom:10px;">Sensors</div>
            <div style="font-size:15px;margin-bottom:6px;">24 Windows sensors registered</div>
            <div style="font-size:13px;color:#B0B0B0;">Sync interval: 60 seconds &bull; Last push succeeded</div>
          </div>
          <div style="background:#2F2F2F;border:1px solid rgba(255,255,255,0.08);border-radius:8px;padding:18px;">
            <div style="font-size:12.5px;text-transform:uppercase;color:#4CC2FF;font-weight:600;margin-bottom:10px;">Push WebSocket</div>
            <div style="font-size:15px;margin-bottom:6px;">Subscribed to mobile_app notifications</div>
            <div style="font-size:13px;color:#B0B0B0;">Connected directly to homeassistant.local:8123</div>
          </div>
        </div>
        <div style="margin-top:16px;background:#2F2F2F;border:1px solid rgba(255,255,255,0.08);border-radius:8px;padding:18px;">
          <div style="font-size:12.5px;text-transform:uppercase;color:#4CC2FF;font-weight:600;margin-bottom:10px;">System Tray &amp; Startup</div>
          <div style="font-size:14.5px;color:#E0E0E0;line-height:1.5;">Minimize to System Tray is enabled. Closing the window hides HA Windows to the notification area while keeping sensors and real-time notifications active.</div>
        </div>
      </div>
    </div>

    <div class="tray-flyout">
      <div class="tray-item hl">Show</div>
      <div class="tray-item">Dashboard</div>
      <div class="tray-item">Settings</div>
      <div class="tray-sep"></div>
      <div class="tray-item">Exit</div>
    </div>

    <div class="overflow-box">
      $iconSvg24
      <div>
        <div style="font-size:14px;font-weight:600;">HA Windows - Home Assistant</div>
        <div style="font-size:12.5px;color:#A8C8E0;">Running in system tray</div>
      </div>
    </div>

    <div class="taskbar">
      <div class="tray-pill">$iconSvg18 <span>HA Windows</span></div>
      <span>Wi-Fi</span>
      <span>100%</span>
      <span>10:42 AM</span>
    </div>
  </div>
</body>
</html>
"@
    Render-HtmlScreenshot -FileName '06-system-tray.png' -Html $trayHtml

    # 7. Settings (Connection & General)
    $settingsConnHtml = @"
<div class="settings-wrap">
  <h1 class="page-title">Settings</h1>
  <div class="section-hdr" style="margin-top:0;">Connection</div>
  <div class="settings-card" style="border-radius:6px 6px 0 0;margin-bottom:6px;">
    <div class="settings-left">
      <div class="settings-icon">&#x25C9;</div>
      <div>
        <div class="settings-title">Home Assistant Server</div>
        <div class="settings-desc">Connected server, registered device name, and webhook status</div>
      </div>
    </div>
    <div class="btn">Disconnect and Reset</div>
  </div>
  <div class="expander-children">
    <div class="expander-row"><span>Server</span><span class="muted">https://homeassistant.local:8123</span></div>
    <div class="expander-row"><span>Device Name</span><span class="muted">OFFICE-PC</span></div>
    <div class="expander-row"><span>Webhook ID</span><span class="muted">Registered (DPAPI CurrentUser encrypted)</span></div>
  </div>

  <div class="section-hdr">General</div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25D0;</div>
      <div>
        <div class="settings-title">App Theme</div>
        <div class="settings-desc">Choose how HA Windows appears across light and dark modes</div>
      </div>
    </div>
    <div class="btn" style="min-width:190px;display:flex;justify-content:space-between;"><span>Use system setting</span><span>&#9662;</span></div>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25A3;</div>
      <div>
        <div class="settings-title">Minimize to System Tray</div>
        <div class="settings-desc">Keep sensors and notifications running in the tray when closing the window</div>
      </div>
    </div>
    <span class="pill-on"><span></span></span>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25E7;</div>
      <div>
        <div class="settings-title">Start Minimized</div>
        <div class="settings-desc">Start hidden in the system tray when already signed in</div>
      </div>
    </div>
    <span class="pill-on"><span></span></span>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x23FB;</div>
      <div>
        <div class="settings-title">Launch on Windows Startup</div>
        <div class="settings-desc">Automatically start HA Windows when you sign in to Windows</div>
      </div>
    </div>
    <span class="pill-on"><span></span></span>
  </div>
</div>
"@
    Render-HtmlScreenshot -FileName '07-settings-connection.png' -Html (Build-AppWindowHtml -ActiveNav 'settings' -Theme 'Dark' -ShowNavExpanded -WindowBodyHtml $settingsConnHtml)

    # 8. Settings (Sensors, Location, Notifications, About)
    $settingsLocHtml = @"
<div class="settings-wrap">
  <h1 class="page-title">Settings</h1>
  <div class="section-hdr" style="margin-top:0;">Sensors</div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x23F1;</div>
      <div>
        <div class="settings-title">Sensor Update Interval</div>
        <div class="settings-desc">How often enabled Windows sensors push updates to Home Assistant (seconds)</div>
      </div>
    </div>
    <div class="btn" style="min-width:140px;display:flex;justify-content:space-between;"><span>60</span><span class="muted">&#9652;&#9662;</span></div>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25CE;</div>
      <div>
        <div class="settings-title">Manage Sensors</div>
        <div class="settings-desc">Enable, disable, and inspect live readings for all 24 Windows sensors</div>
      </div>
    </div>
    <div class="btn">Open Sensors</div>
  </div>

  <div class="section-hdr">Location</div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25C8;</div>
      <div>
        <div class="settings-title">Enable Location Tracking</div>
        <div class="settings-desc">Periodically send Windows Geolocation updates to Home Assistant (opt-in)</div>
      </div>
    </div>
    <span class="pill-off"><span></span></span>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25C9;</div>
      <div>
        <div class="settings-title">Home Wi-Fi SSID</div>
        <div class="settings-desc">Use local server URL on this network and remote UI URL elsewhere</div>
      </div>
    </div>
    <div class="input-box" style="min-width:220px;border-bottom-width:1px;"><span>HomeNet-5G</span></div>
  </div>

  <div class="section-hdr">Notifications &amp; About</div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x25D5;</div>
      <div>
        <div class="settings-title">Enable Push Notifications</div>
        <div class="settings-desc">Receive real-time Home Assistant alerts as Windows toast notifications</div>
      </div>
    </div>
    <div style="display:flex;align-items:center;gap:14px;">
      <div class="btn">Send Test</div>
      <span class="pill-on"><span></span></span>
    </div>
  </div>
  <div class="settings-card">
    <div class="settings-left">
      <div class="settings-icon">&#x24D8;</div>
      <div>
        <div class="settings-title">HA Windows 1.0.0</div>
        <div class="settings-desc">Home Assistant Companion for Windows &bull; Zero telemetry &bull; MIT License</div>
      </div>
    </div>
    <div style="display:flex;gap:16px;font-size:14px;color:#4CC2FF;">
      <span>GitHub Repository</span>
      <span>Privacy Policy</span>
    </div>
  </div>
</div>
"@
    Render-HtmlScreenshot -FileName '08-settings-location-notifications.png' -Html (Build-AppWindowHtml -ActiveNav 'settings' -Theme 'Dark' -ShowNavExpanded -WindowBodyHtml $settingsLocHtml)

    # 9. Setup Page (Server URL & OAuth2 onboarding)
    $setupHtml = @"
<div style="display:flex;justify-content:center;padding-top:96px;">
  <div style="width:540px;background:#2E2E2E;border:1px solid rgba(255,255,255,0.09);border-radius:12px;padding:42px 44px;display:flex;flex-direction:column;gap:18px;box-shadow:0 20px 56px rgba(0,0,0,0.40);">
    <div style="display:flex;justify-content:center;margin-bottom:4px;">$iconSvg44</div>
    <h1 style="margin:0;font-size:30px;font-weight:650;text-align:center;">Welcome to HA Windows</h1>
    <div style="font-size:17px;color:#B4B4B4;text-align:center;margin-bottom:8px;">Connect to your Home Assistant instance</div>
    <div>
      <div style="font-size:14px;font-weight:500;margin-bottom:8px;">Server URL</div>
      <div class="input-box" style="width:100%;min-width:0;"><span>http://homeassistant.local:8123</span></div>
    </div>
    <div class="btn btn-accent" style="text-align:center;padding:11px 18px;font-size:15px;">Connect</div>
    <div style="font-size:13px;color:#9E9E9E;text-align:center;line-height:1.45;">Authenticates directly with your Home Assistant server using OAuth2. Credentials are encrypted locally with Windows DPAPI.</div>
  </div>
</div>
"@
    Render-HtmlScreenshot -FileName '09-setup-connect.png' -Html (Build-AppWindowHtml -ActiveNav 'dashboard' -Theme 'Dark' -HideNav -WindowBodyHtml $setupHtml)

    Write-Host 'All 9 Store screenshots generated.'
} finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
