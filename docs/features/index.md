---
title: Features Overview
description: Overview of the HA Windows embedded dashboard, system tray, deep linking protocol, and application settings.
---

# Features Overview

HA Windows integrates your Windows PC into Home Assistant as a full `mobile_app` companion device.

## Embedded Dashboard

- Renders the Home Assistant web frontend edge-to-edge in Microsoft Edge WebView2 with automatic external auth token injection (`externalAppV2` / `externalApp` and `externalBus` bridge).
- Reports the Companion App version to Home Assistant's **Settings → About**, syncs loading/connection state via `frontend/loaded` and `connection-status`, supports SPA navigation from notifications, and optionally matches your Home Assistant theme (`Follow Home Assistant`).
- Opens Companion App Settings (and Sensors) in a dedicated native window directly from Home Assistant's **Settings → Companion app**, `Ctrl+,`, the system tray, or the taskbar Jump List.
- Enforces main-frame and origin allowlisting so OAuth tokens are only provided to your configured Home Assistant server.

## System Tray & Background Operation

- **Minimize to System Tray** (enabled by default): Closing the window hides it to the Windows notification area so sensors, location updates, and WebSocket push notifications continue running in the background.
- **Start Minimized**: Launch directly into the system tray without opening the main window.
- **Launch on Windows Startup**: Managed via the MSIX `windows.startupTask` extension (`HAWindowsStartup`). If disabled by Windows Settings or Group Policy, Settings displays the exact status.
- **Tray Context Menu**: Left-click restores and focuses the window; right-click offers **Open**, **Dashboard**, **Settings**, and **Exit**.
- **Single Instance**: Launching a second copy brings the existing window to the foreground instead of opening duplicate instances.

<figure class="app-screenshot">
  <a href="../../store/screenshots/06-system-tray.png">
    <img src="../../store/screenshots/06-system-tray.png" alt="System tray background mode with quick actions to restore the dashboard, open settings, or exit." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>System tray background mode with quick actions to restore the dashboard, open settings, or exit.</figcaption>
</figure>

## Deep Linking (`hawindows://`)

HA Windows registers the `hawindows://` URI protocol so external shortcuts, scripts, and Home Assistant notifications can open specific views:

| URI | Behavior |
|-----|----------|
| `hawindows://dashboard` | Opens the main Home Assistant dashboard |
| `hawindows://navigate/<path>` | Opens a specific dashboard path (for example, `hawindows://navigate/lovelace/living-room`) |
| `hawindows://sensors` | Opens the Sensors management page |
| `hawindows://settings` | Opens the Settings page |

You can also invoke the app from any terminal via the `hawindows.exe` app execution alias.

## Settings Reference

<figure class="app-screenshot">
  <a href="../../store/screenshots/07-settings-connection.png">
    <img src="../../store/screenshots/07-settings-connection.png" alt="Fluent Settings page showing server connection details, app theme, tray behavior, and Windows startup controls." width="1920" height="1080" loading="lazy">
  </a>
  <figcaption>Fluent Settings page showing server connection details, app theme, tray behavior, and Windows startup controls.</figcaption>
</figure>

| Setting | Default | Description |
|---------|---------|-------------|
| **Minimize to System Tray** | `true` | Hide to the tray when closing the window |
| **Start Minimized** | `false` | Start hidden in the system tray when authenticated |
| **Launch on Windows Startup** | `false` | Register Windows login startup task |
| **Sensor Update Interval** | `60` seconds | Batch update interval (`15`–`3600` seconds) |
| **Enable Location Tracking** | `false` | Send periodic Windows Geolocation updates |
| **Home WiFi SSID** | *(empty)* | Preferred local Wi-Fi SSID for local/remote URL switching |
| **Enable Push Notifications** | `true` | Show Windows toast notifications for WebSocket push events |

## Explore More

- [Windows Device Sensors](sensors.md) — all 24 sensors and entity metadata
- [Push Notifications](notifications.md) — actionable notifications, images, and remote commands
- [Location Tracking](location.md) — GPS device tracker setup
- [Declarative Configuration (DSC v3)](dsc.md) — configure preferences and sensors via `dsc.exe` and `.dsc.yaml`
