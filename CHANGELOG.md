# Changelog

All notable changes to HA Windows will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.1.0] - 2026-12-25

### Added
- WinUI 3 `TitleBar` control with app icon, `NavigationView` pane-toggle integration, and `MicaBackdrop` in `MainWindow` (#58).
- Modern Windows 11 Fluent system tray flyout (`ContextMenuMode="SecondWindow"`) with icons, theme sync, and a Sensors shortcut (#57).
- Windows taskbar Jump List (`Dashboard`, `Sensors`, `Settings`) with single-instance launch argument routing (#56).
- Microsoft DSC v3 declarative configuration support via `Shmuelie.Dsc.Hosting` (`Shmuelie.HAWindows/Settings` and `Shmuelie.HAWindows/Sensor`), CLI fast-path (`hawindows.exe dsc`), Draft 2020-12 JSON Schemas, atomic mutex-guarded writes preserving DPAPI secrets, and MSIX root manifests (#49).

### Changed
- Upgraded all projects, runtime packages, CI/release workflows, and documentation from .NET 10 to .NET 11 (`net11.0-windows10.0.26100`) (#45).

### Fixed
- Fixed initial Home Assistant setup failing with HTTP 401 by probing unauthenticated `GET /auth/providers` instead of authenticated `GET /api/config` (#59).

## [1.0.0] - 2026-12-24

### Added
- Native WinUI 3 / .NET 10 Home Assistant companion app packaged as MSIX (`x64` and `arm64`).
- OAuth2 authentication and `mobile_app` device registration with Home Assistant.
- Embedded WebView2 dashboard with `externalApp` / `externalBus` bridge and origin allowlisting.
- 24 Windows device, system, and privacy sensors with configurable update intervals and Home Assistant entity state sync.
- Real-time WebSocket push notifications with Windows toast actions, image attachments, grouping/tagging, clearing, click-to-navigate, and device commands (`command_screen_on`, `command_app_lock`, `command_update_sensors`).
- Optional GPS location tracking via `Windows.Devices.Geolocation`.
- System tray integration, single-instance activation, startup task support, and `hawindows://` protocol handler.
- DPAPI (`CurrentUser`) encryption at rest for OAuth2 tokens and webhook secrets.
- Native AOT release build support and comprehensive unit test suite.
