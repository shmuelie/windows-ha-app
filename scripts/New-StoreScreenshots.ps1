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

$iconSvg = (Get-Content -LiteralPath $iconSvgPath -Raw) -replace 'width="48"\s+height="48"', 'width="22" height="22"'
$iconSvgLarge = (Get-Content -LiteralPath $iconSvgPath -Raw) -replace 'width="48"\s+height="48"', 'width="44" height="44"'

$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("ha-screenshots-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

function Render-Screenshot {
    param(
        [Parameter(Mandatory)][string]$FileName,
        [Parameter(Mandatory)][string]$Headline,
        [Parameter(Mandatory)][string]$Subline,
        [Parameter(Mandatory)][string]$ActiveNav,
        [Parameter(Mandatory)][string]$WindowBodyHtml,
        [string]$OverlayHtml = ''
    )

    $dashActive = if ($ActiveNav -eq 'dashboard') { 'active' } else { '' }
    $sensActive = if ($ActiveNav -eq 'sensors') { 'active' } else { '' }
    $settActive = if ($ActiveNav -eq 'settings') { 'active' } else { '' }

    $html = @"
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<style>
  * { box-sizing: border-box; }
  html, body {
    margin: 0; padding: 0; width: 1920px; height: 1080px; overflow: hidden;
    font-family: "Segoe UI Variable", "Segoe UI", system-ui, sans-serif;
    color: #F3F6FA;
    background:
      radial-gradient(circle at 18% 15%, rgba(41,182,246,0.28), transparent 42%),
      radial-gradient(circle at 85% 85%, rgba(2,136,209,0.26), transparent 46%),
      linear-gradient(135deg, #061626 0%, #0A2540 52%, #051A2E 100%);
  }
  .canvas {
    width: 1920px; height: 1080px; padding: 48px 72px 44px;
    display: flex; flex-direction: column; gap: 26px; position: relative;
  }
  .hero { display: flex; justify-content: space-between; align-items: flex-end; }
  .hero h1 { margin: 0; font-size: 40px; font-weight: 650; letter-spacing: -0.02em; color: #FFFFFF; }
  .hero p { margin: 8px 0 0; font-size: 20px; color: #A9C6DF; }
  .badge {
    display: inline-flex; align-items: center; gap: 10px;
    background: rgba(255,255,255,0.08); border: 1px solid rgba(255,255,255,0.16);
    padding: 10px 18px; border-radius: 999px; font-size: 16px; color: #CFE8FA;
  }
  .window {
    flex: 1; display: flex; flex-direction: column;
    background: #202020; border: 1px solid rgba(255,255,255,0.14);
    border-radius: 14px; overflow: hidden;
    box-shadow: 0 30px 80px rgba(0,0,0,0.55);
  }
  .titlebar {
    height: 40px; background: #1C1C1C; border-bottom: 1px solid rgba(255,255,255,0.07);
    display: flex; align-items: center; justify-content: space-between; padding: 0 16px;
  }
  .titlebar-left { display: flex; align-items: center; gap: 10px; font-size: 13px; color: #E4E4E4; }
  .win-btns { display: flex; gap: 20px; color: #B8B8B8; font-size: 13px; }
  .app-shell { flex: 1; display: flex; min-height: 0; }
  .nav {
    width: 220px; background: #1F1F1F; border-right: 1px solid rgba(255,255,255,0.07);
    padding: 14px 10px; display: flex; flex-direction: column; justify-content: space-between;
  }
  .nav-group { display: flex; flex-direction: column; gap: 4px; }
  .nav-item {
    display: flex; align-items: center; gap: 12px; padding: 11px 14px;
    border-radius: 8px; font-size: 14px; color: #D5D5D5; position: relative;
  }
  .nav-item.active { background: rgba(255,255,255,0.08); color: #FFFFFF; font-weight: 600; }
  .nav-item.active::before {
    content: ""; position: absolute; left: 2px; top: 10px; bottom: 10px;
    width: 3px; border-radius: 2px; background: #29B6F6;
  }
  .content { flex: 1; background: #272727; padding: 28px 34px; overflow: hidden; }
  .page-title { margin: 0 0 18px; font-size: 28px; font-weight: 600; color: #FFFFFF; }
  .toolbar { display: flex; gap: 10px; align-items: center; margin-bottom: 18px; }
  .input-box {
    background: #2E2E2E; border: 1px solid rgba(255,255,255,0.14); border-bottom-color: #29B6F6;
    border-radius: 6px; padding: 8px 14px; color: #B8B8B8; font-size: 14px; min-width: 280px;
  }
  .btn {
    background: #333333; border: 1px solid rgba(255,255,255,0.12);
    border-radius: 6px; padding: 8px 14px; color: #F0F0F0; font-size: 13.5px;
  }
  .btn-accent { background: #29B6F6; color: #061826; border-color: transparent; font-weight: 600; }
  .grid-3 { display: grid; grid-template-columns: repeat(3, 1fr); gap: 18px; }
  .grid-2 { display: grid; grid-template-columns: repeat(2, 1fr); gap: 16px; }
  .card {
    background: #2F2F2F; border: 1px solid rgba(255,255,255,0.08);
    border-radius: 10px; padding: 18px 20px;
  }
  .card-title { font-size: 13px; text-transform: uppercase; letter-spacing: 0.06em; color: #9CC8E8; margin-bottom: 12px; font-weight: 600; }
  .entity-row {
    display: flex; align-items: center; justify-content: space-between;
    padding: 10px 0; border-bottom: 1px solid rgba(255,255,255,0.06); font-size: 14.5px;
  }
  .entity-row:last-child { border-bottom: none; }
  .muted { color: #A6A6A6; font-size: 13px; }
  .pill-on {
    width: 44px; height: 22px; border-radius: 999px; background: #29B6F6;
    display: inline-flex; align-items: center; justify-content: flex-end; padding: 3px;
  }
  .pill-on span { width: 16px; height: 16px; border-radius: 50%; background: #071928; display: block; }
  .pill-off {
    width: 44px; height: 22px; border-radius: 999px; background: #444444;
    border: 1px solid rgba(255,255,255,0.25);
    display: inline-flex; align-items: center; justify-content: flex-start; padding: 3px;
  }
  .pill-off span { width: 14px; height: 14px; border-radius: 50%; background: #D0D0D0; display: block; }
  .sensor-row {
    display: grid; grid-template-columns: 1fr auto auto; gap: 16px; align-items: center;
    background: #303030; border: 1px solid rgba(255,255,255,0.07);
    border-radius: 8px; padding: 13px 18px; margin-bottom: 8px;
  }
  .sensor-name { font-size: 14.5px; font-weight: 600; color: #FFFFFF; }
  .sensor-id { font-size: 12px; color: #9E9E9E; margin-top: 2px; font-family: Consolas, monospace; }
  .sensor-val { font-size: 14px; color: #81D4FA; font-weight: 600; }
  .section-hdr { font-size: 14px; font-weight: 600; color: #E4E4E4; margin: 16px 0 8px; }
  .settings-card {
    display: flex; align-items: center; justify-content: space-between;
    background: #303030; border: 1px solid rgba(255,255,255,0.08);
    border-radius: 8px; padding: 14px 18px; margin-bottom: 8px;
  }
  .settings-title { font-size: 14.5px; font-weight: 500; color: #FFFFFF; }
  .settings-desc { font-size: 12.5px; color: #A6A6A6; margin-top: 2px; }
  .toast-stack {
    position: absolute; right: 98px; bottom: 72px; width: 420px;
    display: flex; flex-direction: column; gap: 14px;
  }
  .toast {
    background: rgba(34,34,34,0.96); border: 1px solid rgba(255,255,255,0.16);
    border-radius: 12px; padding: 16px 18px; box-shadow: 0 18px 46px rgba(0,0,0,0.6);
  }
  .toast-hdr { display: flex; align-items: center; gap: 10px; font-size: 12.5px; color: #A9C6DF; margin-bottom: 10px; }
  .toast-title { font-size: 15.5px; font-weight: 650; color: #FFFFFF; margin-bottom: 4px; }
  .toast-msg { font-size: 13.5px; color: #D2D2D2; line-height: 1.4; }
  .toast-actions { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; margin-top: 14px; }
  .toast-btn {
    background: #383838; border: 1px solid rgba(255,255,255,0.12);
    border-radius: 6px; padding: 8px 10px; text-align: center; font-size: 13px; color: #FFFFFF;
  }
  .tray-menu {
    position: absolute; right: 544px; bottom: 72px; width: 220px;
    background: rgba(38,38,38,0.98); border: 1px solid rgba(255,255,255,0.16);
    border-radius: 10px; padding: 6px; box-shadow: 0 18px 46px rgba(0,0,0,0.55);
  }
  .tray-item { padding: 9px 14px; border-radius: 6px; font-size: 13.5px; color: #ECECEC; }
  .tray-item.hl { background: rgba(41,182,246,0.2); color: #FFFFFF; }
  .tray-sep { height: 1px; background: rgba(255,255,255,0.1); margin: 5px 8px; }
</style>
</head>
<body>
  <div class="canvas">
    <div class="hero">
      <div>
        <h1>$Headline</h1>
        <p>$Subline</p>
      </div>
      <div class="badge">$iconSvg <span>Home Assistant App for Windows</span></div>
    </div>
    <div class="window">
      <div class="titlebar">
        <div class="titlebar-left">$iconSvg <span>Home Assistant App for Windows</span></div>
        <div class="win-btns"><span>&minus;</span><span>&#9633;</span><span>&times;</span></div>
      </div>
      <div class="app-shell">
        <div class="nav">
          <div class="nav-group">
            <div class="nav-item $dashActive">Dashboard</div>
            <div class="nav-item $sensActive">Sensors</div>
          </div>
          <div class="nav-group">
            <div class="nav-item $settActive">Settings</div>
          </div>
        </div>
        <div class="content">
          $WindowBodyHtml
        </div>
      </div>
    </div>
    $OverlayHtml
  </div>
</body>
</html>
"@

    $id = [Guid]::NewGuid().ToString('N')
    $htmlPath = Join-Path $tempRoot "$id.html"
    $profDir = Join-Path $tempRoot "prof-$id"
    $outPath = Join-Path $outDir $FileName
    $errPath = Join-Path $tempRoot "$id.err"
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($htmlPath, $html, $utf8NoBom)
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

try {
    # 1. Dashboard screenshot
    $dashBody = @"
<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:20px;">
  <div>
    <h2 class="page-title" style="margin-bottom:4px;">Overview</h2>
    <div class="muted">Connected to https://homeassistant.local:8123 &bull; Native OAuth2 + WebView2</div>
  </div>
  <div class="toolbar" style="margin-bottom:0;">
    <div class="btn">Back</div>
    <div class="btn">Refresh</div>
    <div class="btn btn-accent">All Entities Online</div>
  </div>
</div>
<div class="grid-3">
  <div class="card">
    <div class="card-title">Living Room</div>
    <div class="entity-row"><span>Floor Lamp</span><span class="pill-on"><span></span></span></div>
    <div class="entity-row"><span>Ceiling Lights</span><span class="pill-on"><span></span></span></div>
    <div class="entity-row"><span>Media Console</span><span class="pill-off"><span></span></span></div>
    <div class="entity-row"><span>Thermostat</span><span class="sensor-val">71 &deg;F</span></div>
    <div class="entity-row"><span>Humidity</span><span class="sensor-val">44%</span></div>
  </div>
  <div class="card">
    <div class="card-title">Office PC (This Device)</div>
    <div class="entity-row"><span>Battery Level</span><span class="sensor-val">92% (AC)</span></div>
    <div class="entity-row"><span>CPU Usage</span><span class="sensor-val">14%</span></div>
    <div class="entity-row"><span>Memory Usage</span><span class="sensor-val">41%</span></div>
    <div class="entity-row"><span>Microphone In Use</span><span class="sensor-val">Off</span></div>
    <div class="entity-row"><span>Active Window</span><span class="muted">Visual Studio</span></div>
  </div>
  <div class="card">
    <div class="card-title">Security &amp; Presence</div>
    <div class="entity-row"><span>Front Door Lock</span><span class="sensor-val">Locked</span></div>
    <div class="entity-row"><span>Garage Door</span><span class="sensor-val">Closed</span></div>
    <div class="entity-row"><span>Alarm Panel</span><span class="sensor-val">Armed Home</span></div>
    <div class="entity-row"><span>Zone Tracker</span><span class="sensor-val">Home</span></div>
    <div class="entity-row"><span>Push WebSocket</span><span class="sensor-val">Connected</span></div>
  </div>
</div>
<div class="grid-2" style="margin-top:18px;">
  <div class="card">
    <div class="card-title">Energy Today</div>
    <div style="display:flex;justify-content:space-between;align-items:baseline;margin-bottom:14px;">
      <span style="font-size:32px;font-weight:700;color:#FFFFFF;">18.4 kWh</span>
      <span class="sensor-val">Solar 62% self-consumed</span>
    </div>
    <div style="height:14px;border-radius:7px;background:rgba(255,255,255,0.08);overflow:hidden;">
      <div style="width:62%;height:100%;background:linear-gradient(90deg,#29B6F6,#4DD0E1);"></div>
    </div>
  </div>
  <div class="card">
    <div class="card-title">Quick Automations</div>
    <div style="display:flex;gap:10px;flex-wrap:wrap;margin-top:8px;">
      <div class="btn btn-accent">Focus Mode</div>
      <div class="btn">Meeting Light</div>
      <div class="btn">Good Night</div>
      <div class="btn">Refresh All Sensors</div>
    </div>
  </div>
</div>
"@
    Render-Screenshot -FileName '01-dashboard.png' `
        -Headline 'Your Home Assistant Dashboard, Native on Windows' `
        -Subline 'Full embedded WebView2 frontend with OAuth2 authentication and Fluent Windows 11 design' `
        -ActiveNav 'dashboard' `
        -WindowBodyHtml $dashBody

    # 2. Sensors screenshot
    $sensorsBody = @"
<h2 class="page-title">Sensors</h2>
<div class="toolbar">
  <div class="input-box">Filter sensors by name or ID...</div>
  <div class="btn btn-accent">Update All Now</div>
  <div class="btn">Enable All</div>
  <div class="btn">Disable All</div>
</div>
<div class="grid-2">
  <div>
    <div class="sensor-row"><div><div class="sensor-name">Battery Level</div><div class="sensor-id">battery_level</div></div><div class="sensor-val">92%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">CPU Usage</div><div class="sensor-id">cpu_usage</div></div><div class="sensor-val">14.2%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Memory Usage</div><div class="sensor-id">memory_usage</div></div><div class="sensor-val">41.8%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Storage Free Space</div><div class="sensor-id">storage_free</div></div><div class="sensor-val">318.4 GB</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Network Connection</div><div class="sensor-id">network_type</div></div><div class="sensor-val">Wi-Fi (5 GHz)</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Display Configuration</div><div class="sensor-id">display_count</div></div><div class="sensor-val">2 Displays</div><span class="pill-on"><span></span></span></div>
  </div>
  <div>
    <div class="sensor-row"><div><div class="sensor-name">Microphone In Use</div><div class="sensor-id">microphone_in_use</div></div><div class="sensor-val">Off</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Camera In Use</div><div class="sensor-id">camera_in_use</div></div><div class="sensor-val">Off</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Active Window</div><div class="sensor-id">active_window</div></div><div class="sensor-val">Code.exe</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Screen State</div><div class="sensor-id">screen_state</div></div><div class="sensor-val">Unlocked</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Audio Volume</div><div class="sensor-id">audio_volume</div></div><div class="sensor-val">64%</div><span class="pill-on"><span></span></span></div>
    <div class="sensor-row"><div><div class="sensor-name">Windows Theme</div><div class="sensor-id">windows_theme</div></div><div class="sensor-val">Dark</div><span class="pill-on"><span></span></span></div>
  </div>
</div>
"@
    Render-Screenshot -FileName '02-sensors.png' `
        -Headline '24 Windows Device, System &amp; Privacy Sensors' `
        -Subline 'Power automations with battery, CPU, memory, audio, active window, camera, and microphone states' `
        -ActiveNav 'sensors' `
        -WindowBodyHtml $sensorsBody

    # 3. Push notifications & tray screenshot
    $notifOverlay = @"
<div class="tray-menu">
  <div class="tray-item hl">Show</div>
  <div class="tray-item">Dashboard</div>
  <div class="tray-item">Settings</div>
  <div class="tray-sep"></div>
  <div class="tray-item">Exit</div>
</div>
<div class="toast-stack">
  <div class="toast">
    <div class="toast-hdr">$iconSvg <span>Home Assistant App for Windows &bull; Just now</span></div>
    <div class="toast-title">Front Door Motion Detected</div>
    <div class="toast-msg">Package delivery spotted at the front porch camera. Tap an action to respond directly from Windows.</div>
    <div class="toast-actions">
      <div class="toast-btn">Unlock Door</div>
      <div class="toast-btn">Open Camera</div>
    </div>
  </div>
  <div class="toast">
    <div class="toast-hdr">$iconSvg <span>Home Assistant App for Windows &bull; 2m ago</span></div>
    <div class="toast-title">Office Focus Automation</div>
    <div class="toast-msg">Camera became active on Desktop PC &mdash; desk lamp set to neutral white (4000K).</div>
  </div>
</div>
"@
    Render-Screenshot -FileName '03-notifications.png' `
        -Headline 'Real-Time Push Notifications &amp; System Tray' `
        -Subline 'Actionable Windows toasts over WebSocket with image attachments, commands, and quiet tray operation' `
        -ActiveNav 'dashboard' `
        -WindowBodyHtml $dashBody `
        -OverlayHtml $notifOverlay

    # 4. Settings screenshot
    $settingsBody = @"
<h2 class="page-title">Settings</h2>
<div class="section-hdr" style="margin-top:0;">Connection</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Home Assistant Server</div>
    <div class="settings-desc">https://homeassistant.local:8123 &bull; Registered as OFFICE-PC &bull; DPAPI encrypted tokens</div>
  </div>
  <div class="btn">Disconnect and Reset</div>
</div>
<div class="section-hdr">General</div>
<div class="settings-card">
  <div>
    <div class="settings-title">App Theme</div>
    <div class="settings-desc">Choose how the app appears across Windows light and dark modes</div>
  </div>
  <div class="btn">Use system setting &#9662;</div>
</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Minimize to System Tray</div>
    <div class="settings-desc">Keep sensors and push notifications running in the tray when closing the window</div>
  </div>
  <span class="pill-on"><span></span></span>
</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Launch on Windows Startup</div>
    <div class="settings-desc">Automatically start when you sign in to Windows using a native MSIX StartupTask</div>
  </div>
  <span class="pill-on"><span></span></span>
</div>
<div class="section-hdr">Sensors, Location &amp; Notifications</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Sensor Update Interval</div>
    <div class="settings-desc">How often enabled Windows sensors push updates to Home Assistant (seconds)</div>
  </div>
  <div class="btn">60 s</div>
</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Enable Location Tracking</div>
    <div class="settings-desc">Disabled by default; optionally send Windows Geolocation updates to Home Assistant</div>
  </div>
  <span class="pill-off"><span></span></span>
</div>
<div class="settings-card">
  <div>
    <div class="settings-title">Enable Push Notifications</div>
    <div class="settings-desc">Receive real-time Home Assistant alerts as native Windows toast notifications</div>
  </div>
  <span class="pill-on"><span></span></span>
</div>
"@
    Render-Screenshot -FileName '04-settings.png' `
        -Headline 'Privacy-First Fluent Settings &amp; Controls' `
        -Subline 'Zero telemetry, DPAPI-encrypted credentials, configurable intervals, and opt-in location tracking' `
        -ActiveNav 'settings' `
        -WindowBodyHtml $settingsBody

    Write-Host 'All Store screenshots generated.'
} finally {
    if (Test-Path -LiteralPath $tempRoot) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
