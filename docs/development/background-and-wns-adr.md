---
title: ADR — Background Tasks, Low-Memory Tray Mode, and WNS Push Notifications
description: Architecture exploration comparing WebView2 unload on minimize, MSIX Background Tasks, and Windows Push Notification Services (WNS) for HA Windows.
---

# ADR: Background Tasks, Low-Memory Mode, and WNS Push Notifications

- **Status**: Proposed (Exploration complete; no runtime changes yet)
- **Tracking Issue**: [#108](https://github.com/shmuelie/windows-ha-app/issues/108)

## Context

Today, HA Windows runs as a single WinUI 3 (`HAWindows.exe`) process with an embedded Microsoft Edge WebView2 instance (`DashboardPage`) that stays resident when minimized to the system tray. That single process hosts:

- `WebSocketService` (real-time push notifications and remote commands over `wss://{host}/api/websocket` via `mobile_app/push_notification_channel`);
- `SensorManager` (periodic batch updates every 15–60s plus event-driven WinRT/Win32 sensor hooks);
- `LocationService` (Windows `Geolocator` tracking);
- `DashboardPage` (WebView2 multi-process Chromium renderer, typically ~100–250 MB RAM when loaded).

This architecture delivers instant local-first push notifications with zero cloud relay dependencies, but keeping WebView2 alive while minimized to the tray consumes unnecessary memory on laptops and tablets, and closing the app completely stops sensor and notification delivery.

## Options Evaluated

### Option A: Unload WebView2 When Minimized to Tray (Recommended First Step)

When `MainWindow` hides to the system tray (after a configurable idle grace period, e.g., 2–5 minutes), call `ClearDashboardCache()` to close the WebView2 instance and its Chromium child processes while keeping the lightweight Native AOT `.NET` process, tray icon, `WebSocketService`, `SensorManager`, and `LocationService` running. On restore (`BringToFront`), re-initialize `DashboardPage` and reload the last visited path.

| Dimension | Assessment |
|---|---|
| **Memory savings** | Reclaims ~100–250 MB of WebView2 browser/GPU/renderer working set while hidden. |
| **Push latency & privacy** | Preserves instant, local-first WebSocket delivery with zero third-party cloud relay. |
| **Sensor cadence** | Preserves 15–60s periodic updates and immediate event-driven WinRT/Win32 callbacks. |
| **Native AOT / MSIX complexity** | Low — reuses existing `ClearDashboardCache()` and single-instance lifecycle. |
| **Trade-off** | Brief (~0.5–1.5s) WebView2 reload when restoring from the tray after idle unload; still requires the tray process to remain running. |

### Option B: MSIX Out-of-Process Background Tasks (`windows.backgroundTasks`)

Register an out-of-process COM/WinRT background task in `Package.appxmanifest` (`TimeTrigger` and `SystemTrigger` such as `NetworkStateChange`, `SessionConnected`, `PowerStateChange`) running headless sensor and location updates even when the UI process is exited.

| Dimension | Assessment |
|---|---|
| **Memory savings** | Zero resident UI process when closed. |
| **Sensor cadence** | **Severely limited**: Windows enforces a **15-minute minimum** interval for `TimeTrigger` and applies strict CPU/network quotas; unsuitable for sub-minute desktop sensors (active window, mic/camera privacy, audio, media). |
| **Push notifications** | Cannot hold an open long-lived `ClientWebSocket` reliably under background task execution time caps (~30s). |
| **Concurrency & AOT complexity** | Medium-High — requires cross-process coordination via `SettingsFileLock`, careful single-instance handoff, and Native AOT COM/WinRT background task activation. |

### Option C: Windows Push Notification Services (WNS) via `PushNotificationManager`

Adopt Windows App SDK `PushNotificationManager` (WNS) to receive cloud-routed push notifications even while the app is closed or the device is in Modern Standby.

| Dimension | Assessment |
|---|---|
| **Wake / closed-app delivery** | High — OS-managed push channel wakes the app on incoming notifications without keeping `HAWindows.exe` running. |
| **Home Assistant compatibility** | **Requires an external cloud push relay**: Home Assistant's `mobile_app` integration does not speak WNS natively (unlike `mobile_app/push_notification_channel` over WebSocket). Supporting WNS requires operating a hosted relay service (or self-hosted HA add-on) holding Microsoft Entra / WNS client credentials and translating HA `push_url` payloads to WNS HTTP requests. |
| **Privacy & local-only operation** | Introduces Microsoft cloud routing and a relay server, conflicting with HA Windows' local-first, zero-cloud-infrastructure model (LAN-only HA instances without internet access would still require WebSocket fallback). |
| **Operational cost** | Requires ongoing relay hosting, secret rotation, Store-linked Entra app registration, and uptime monitoring. |

## Recommendation

1. **Adopt Option A (Unload WebView2 on Tray Idle)** as the primary low-memory improvement in a future feature PR:
   - Add an opt-in setting (`UnloadDashboardInTray` with configurable idle delay) that tears down `DashboardWebView` while keeping `WebSocketService`, `SensorManager`, and `LocationService` active.
2. **Defer Option B (`windows.backgroundTasks`)** unless users specifically need low-frequency (≥15 min) battery/location reporting with `MinimizeToTray` disabled.
3. **Do not adopt Option C (WNS)** today due to the mandatory hosted cloud push relay and privacy/operational trade-offs. Re-evaluate only if Home Assistant Core adds native WNS support or a community-maintained self-hosted WNS relay add-on becomes standard.
