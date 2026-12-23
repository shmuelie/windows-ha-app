# Privacy Policy

**Last updated:** December 2026

HA Windows is an open-source Windows companion application for [Home Assistant](https://www.home-assistant.io/). Your privacy is built into the architecture of the app: **HA Windows does not collect, sell, share, or transmit any telemetry, analytics, crash reports, or personal data to the developer or any third party.**

## Data Flow

All network communication performed by HA Windows goes strictly between your Windows device and the Home Assistant server URL(s) you configure (including any Home Assistant Cloud / Nabu Casa cloudhook or remote UI URL returned by your Home Assistant server during registration).

## Data Processed by the App

Depending on the features and sensors you choose to enable, HA Windows may read and send the following information to **your configured Home Assistant instance**:

- **Authentication & Registration:** OAuth2 access and refresh tokens, device ID, device name, hardware manufacturer/model, Windows OS version, and Home Assistant `mobile_app` webhook identifiers.
- **Device & System Sensors (individually toggleable):** Battery level/state, network connection type, Wi-Fi SSID and signal strength, IP address, CPU usage/processor details, memory usage, storage capacity/labels, display count/resolution/refresh rate, Bluetooth radio state, audio output device and volume, power source, uptime, process count, current Windows username/domain/machine name, and Windows theme settings.
- **Activity & Privacy Sensors (individually toggleable):** Active foreground window process name and window title (`active_window`), screen lock state (`screen_state`), and Windows CapabilityAccessManager microphone/camera active state (`microphone_in_use`, `camera_in_use`). The app does **not** record audio, capture camera frames, or capture screenshots.
- **Location Tracking (disabled by default):** When explicitly enabled by you and granted Windows location permission, periodic GPS coordinates, accuracy, altitude, speed, and heading are sent to your Home Assistant instance via `update_location`.
- **Push Notifications:** Real-time push notifications received from your Home Assistant instance over WebSocket. Notification images hosted by your Home Assistant instance may be temporarily cached in `%TEMP%\HAWindows\notifications` (automatically pruned to the 20 most recent files and 24 hours max) so Windows can render them.

## Local Storage

- **Settings & Credentials:** Stored locally in `%LocalAppData%\HAWindows\settings.json` (virtualized inside your MSIX app container when installed as a packaged app). OAuth2 tokens (`AccessToken`, `RefreshToken`) and webhook credentials (`WebhookId`, `WebhookSecret`) are encrypted at rest using Windows DPAPI (`CurrentUser` scope).
- **WebView2 Data:** Embedded dashboard browsing data (cookies, cache) is managed locally by Microsoft Edge WebView2 within the application's local data directory.
- **Crash Logs:** Unhandled exceptions are appended locally to `%LocalAppData%\HAWindows\crash.log` solely for local troubleshooting. Crash logs are never uploaded automatically.

## Your Controls & Data Deletion

- You can enable or disable individual sensors at any time from the **Sensors** page, and toggle location tracking or push notifications from **Settings**.
- Selecting **Disconnect and Reset** in **Settings** revokes your refresh token with your Home Assistant server and clears stored server URLs, tokens, and webhook identifiers locally.
- Uninstalling the packaged MSIX app removes its local container data.

## Changes & Contact

Updates to this Privacy Policy will be published in this repository and at `https://shmuelie.github.io/windows-ha-app/privacy.html`. For questions or privacy concerns, please open an issue at [github.com/shmuelie/windows-ha-app/issues](https://github.com/shmuelie/windows-ha-app/issues).
