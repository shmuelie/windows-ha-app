---
title: HA Windows
description: Native WinUI 3 Home Assistant companion app for Windows with 24 device sensors, real-time WebSocket push notifications, location tracking, and system tray integration.
---

# HA Windows

A native [Home Assistant](https://www.home-assistant.io/) companion application for Windows, built with WinUI 3, .NET 11, Native AOT, and packaged as MSIX (`x64` and `arm64`).

<div class="store-badge-wrap">
  <ms-store-badge
    productid="9N36V4TCWQ7S"
    productname="Home Assistant App for Windows"
    window-mode="direct"
    theme="auto"
    size="large"
    language="en-us"
    animation="on">
  </ms-store-badge>
  <a class="btn btn-primary store-badge-fallback" href="https://apps.microsoft.com/detail/9N36V4TCWQ7S" target="_blank" rel="noopener noreferrer">
    Get Home Assistant App for Windows from Microsoft Store
  </a>
</div>

<figure class="app-screenshot">
  <a class="screenshot-dark" href="../store/screenshots/01-dashboard.png">
    <img src="../store/screenshots/01-dashboard.png" alt="Embedded Home Assistant dashboard in a native Fluent dark-mode Windows 11 window." width="1920" height="1080">
  </a>
  <a class="screenshot-light" href="../store/screenshots/02-dashboard-light.png">
    <img src="../store/screenshots/02-dashboard-light.png" alt="Embedded Home Assistant dashboard adapting cleanly to Windows 11 Fluent light mode." width="1920" height="1080">
  </a>
  <figcaption>Embedded Home Assistant dashboard adapting cleanly to Windows 11 Fluent dark and light themes.</figcaption>
</figure>

## Highlights

- **Embedded Dashboard**: Full-bleed Home Assistant frontend in Microsoft Edge WebView2 with native OAuth2 authentication, `externalAppV2` / `externalBus` integration, Home Assistant theme sync, and **Settings → Companion app** launching a dedicated native settings window.
- **24 Windows Device Sensors**: Battery, network/Wi-Fi, CPU, memory, storage, display, Bluetooth, audio, active window, screen lock, power source, uptime, process count, current user, microphone/camera privacy, and Windows theme.
- **Real-Time Push Notifications**: Delivered directly over the Home Assistant WebSocket API—no cloud push relay required—with actionable buttons, images, grouping/tagging, clearing, click-to-navigate, and device commands.
- **Optional Location Tracking**: Periodic GPS updates via the Windows Geolocation API for zone-based automations.
- **System Tray & Deep Linking**: Runs quietly in the Windows notification area, supports single-instance activation, optional Windows startup, and `hawindows://` protocol links.
- **Privacy & Security by Design**: Zero developer or third-party telemetry; OAuth2 tokens and webhook secrets are encrypted at rest with Windows DPAPI (`CurrentUser` scope).

## Screenshots

<div class="screenshot-grid">
  <figure class="app-screenshot">
    <a href="../store/screenshots/03-sensors.png">
      <img src="../store/screenshots/03-sensors.png" alt="Live readings and individual toggles for 24 Windows device, hardware, network, and audio sensors." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Live readings and individual toggles for Windows device, hardware, network, and audio sensors.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/05-notifications.png">
      <img src="../store/screenshots/05-notifications.png" alt="Real-time actionable Windows toast notifications delivered directly over Home Assistant WebSocket." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Real-time actionable Windows toast notifications delivered directly over Home Assistant WebSocket.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/06-system-tray.png">
      <img src="../store/screenshots/06-system-tray.png" alt="System tray background mode with quick actions to restore the dashboard, open settings, or exit." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>System tray background mode with quick actions to restore the dashboard, open settings, or exit.</figcaption>
  </figure>
  <figure class="app-screenshot">
    <a href="../store/screenshots/07-settings-connection.png">
      <img src="../store/screenshots/07-settings-connection.png" alt="Fluent Settings page showing server connection details, app theme, tray behavior, and Windows startup controls." width="1920" height="1080" loading="lazy">
    </a>
    <figcaption>Fluent Settings page showing server connection details, app theme, tray behavior, and Windows startup controls.</figcaption>
  </figure>
</div>

## Quick Links

| Guide | Description |
|-------|-------------|
| [Getting Started](getting-started/index.md) | System requirements, MSIX installation, and OAuth2 setup |
| [Features Overview](features/index.md) | Dashboard, system tray, `hawindows://` deep links, and settings |
| [Windows Device Sensors](features/sensors.md) | Complete reference for all 24 `mobile_app` sensors |
| [Push Notifications](features/notifications.md) | Actionable toasts, images, clearing, and remote commands |
| [Location Tracking](features/location.md) | GPS tracking setup and Home Wi-Fi URL switching |
| [Troubleshooting](troubleshooting.md) | Connectivity, WebView2, permissions, and diagnostic logs |
| [Building & Testing](development/index.md) | Building with Visual Studio 2026 / MSBuild and running `HAWindows.Tests` |
| [Architecture & API](development/architecture.md) | Service chain, adding sensors, and Home Assistant API reference |
| [Privacy Policy](privacy.md) | Data flow, local storage, encryption, and user controls |
