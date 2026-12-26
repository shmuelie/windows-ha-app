# Changelog

All notable changes to HA Windows will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.1.0] - 2026-12-25

### Added
- Modern Windows 11 window design with an integrated title bar, app icon, and translucent backdrop (#58).
  Uses the WinUI 3 `TitleBar` control, `NavigationView` pane-toggle integration, and `MicaBackdrop` in `MainWindow`.
- Modern Windows 11 Fluent system tray menu with icons, theme sync, and a Sensors shortcut (#57).
  Switched to `ContextMenuMode="SecondWindow"` Fluent flyout.
- Windows taskbar Jump List (`Dashboard`, `Sensors`, `Settings`) with single-instance launch argument routing (#56).
- Microsoft DSC v3 declarative configuration support for preferences and individual sensor enablement via `hawindows.exe dsc` and WinGet Configuration while preserving locally encrypted credentials (#49).
  Implemented via `Shmuelie.Dsc.Hosting` (`Shmuelie.HAWindows/Settings` and `Shmuelie.HAWindows/Sensor`), CLI fast-path, Draft 2020-12 JSON Schemas, atomic mutex-guarded writes preserving DPAPI secrets, and MSIX root manifests.

### Changed
- Upgraded all projects, runtime packages, CI/release workflows, and documentation from .NET 10 to .NET 11 (`net11.0-windows10.0.26100`) (#45). <!-- internal -->

### Fixed
- Fixed initial Home Assistant setup failing with HTTP 401 when checking server connectivity before sign-in (#59).
  Probes unauthenticated `GET /auth/providers` instead of authenticated `GET /api/config`.

## [1.0.0] - 2026-12-24

### Added
- Fast, native Home Assistant companion app for Windows 10 and Windows 11 (`x64` and `arm64`).
  Built with WinUI 3 / .NET 10 and packaged as MSIX.
- OAuth2 authentication and `mobile_app` device registration with Home Assistant.
- Embedded Home Assistant dashboard with seamless sign-in and origin allowlisting.
  Uses WebView2 with `externalApp` / `externalBus` bridge.
- 24 Windows device, system, and privacy sensors with configurable update intervals and Home Assistant entity state sync.
- Real-time WebSocket push notifications with Windows toast actions, image attachments, grouping/tagging, clearing, click-to-navigate, and device commands (`command_screen_on`, `command_app_lock`, `command_update_sensors`).
- Optional GPS location tracking for Home Assistant zone automations.
  Uses `Windows.Devices.Geolocation`.
- System tray integration, single-instance activation, startup task support, and `hawindows://` protocol handler.
- Local Windows encryption at rest for OAuth2 tokens and webhook secrets.
  Uses DPAPI (`CurrentUser`) protection.
- Native AOT release build support and comprehensive unit test suite. <!-- internal -->
