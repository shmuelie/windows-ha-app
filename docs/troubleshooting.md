---
title: Troubleshooting
description: Diagnose connectivity, webhook fallback, WebView2 runtime, Windows permissions, startup tasks, and local logs in HA Windows.
---

# Troubleshooting

## Cannot Connect to Home Assistant

- **Verify the URL format**: Include the scheme and port if non-standard (for example, `http://homeassistant.local:8123` or `https://ha.example.com`).
- **Check `/auth/providers`**: During setup, HA Windows calls `GET /auth/providers`. Open that URL in Microsoft Edge on the same PC to verify network reachability and TLS certificates.
- **Private network access**: Packaged MSIX builds declare `internetClient` and `privateNetworkClientServer` so local LAN addresses (`192.168.x.x`, `10.x.x.x`, `homeassistant.local`) are reachable. Confirm Windows Firewall is not blocking outbound access.
- **Webhook fallback & HTTP 410**: `WebhookService` tries the cached URL, `cloudhook_url`, `remote_ui_url`, and local `ServerUrl` in order. If you deleted the PC's device entry inside Home Assistant, the server responds with `410 Gone`, prompting HA Windows to re-register automatically (or return to Setup if tokens are no longer valid).

## WebView2 Dashboard Fails to Load

- Confirm the **Microsoft Edge WebView2 Runtime** is installed (it ships with Windows 11 and modern Windows 10; otherwise install the Evergreen Standalone Installer from Microsoft).
- Check the toolbar status text at the top of the **Dashboard** page for WebView2 initialization errors.
- If your server URL changed, use **Settings → Connection → Disconnect and Reset** and sign in again.

## Permissions for Location & Privacy Sensors

- **Location tracking returns no updates**: Check **Windows Settings → Privacy & security → Location** and confirm location services and app access are turned on.
- **Microphone / Camera sensors always show `off`**: `microphone_in_use` and `camera_in_use` read Windows' `CapabilityAccessManager\ConsentStore` registry keys; verify microphone/camera privacy access is enabled in Windows Settings.

## Launch on Windows Startup Toggle Is Disabled

Windows manages MSIX startup tasks centrally. **Settings → General** explains why the toggle may be locked:

- **Disabled by user**: Re-enable **HA Windows** in **Windows Settings → Apps → Startup** or **Task Manager → Startup apps**.
- **Disabled / Enabled by policy**: Managed by your organization's Group Policy.
- **Unpackaged development run**: `StartupTask` requires a packaged MSIX app identity.

## Push Notifications Not Appearing

- Verify **Enable Push Notifications** is turned on in **Settings → Notifications** and click **Test Notification**.
- Confirm Windows **Focus Assist / Do Not Disturb** is not suppressing notifications for HA Windows in **Windows Settings → System → Notifications**.
- Check that your reverse proxy (if any) forwards WebSocket upgrade headers for `/api/websocket`.

## Local Configuration & Crash Logs

- **Settings file**: `%LocalAppData%\HAWindows\settings.json` (virtualized inside the MSIX package container for packaged installs).
- **Crash log**: Unhandled exceptions are appended locally to `%LocalAppData%\HAWindows\crash.log`. Crash logs stay on your device and are never uploaded automatically.
- **Notification image cache**: `%TEMP%\HAWindows\notifications` (auto-pruned to 20 files / 24 hours).

If you encounter a reproducible bug, please open an issue on [GitHub](https://github.com/shmuelie/windows-ha-app/issues) with your Windows version, architecture (`x64` or `arm64`), and relevant lines from `crash.log` (with any personal URLs redacted).
