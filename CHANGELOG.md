# Changelog

All notable changes to HA Windows will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Native WinUI 3 / .NET 11 Home Assistant companion app packaged as MSIX (`x64` and `arm64`).
- OAuth2 authentication and `mobile_app` device registration with Home Assistant.
- Embedded WebView2 dashboard with `externalApp` / `externalBus` bridge and origin allowlisting.
- 24 Windows device, system, and privacy sensors with configurable update intervals and Home Assistant entity state sync.
- Real-time WebSocket push notifications with Windows toast actions, image attachments, grouping/tagging, clearing, click-to-navigate, and device commands (`command_screen_on`, `command_app_lock`, `command_update_sensors`).
- Optional GPS location tracking via `Windows.Devices.Geolocation`.
- System tray integration, single-instance activation, startup task support, and `hawindows://` protocol handler.
- DPAPI (`CurrentUser`) encryption at rest for OAuth2 tokens and webhook secrets.
- Native AOT release build support and comprehensive unit test suite.
