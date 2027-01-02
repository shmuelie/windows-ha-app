# Changelog

All notable changes to HA Windows will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [1.3.0] - 2027-01-01

### Added
- 10 new Windows sensors (40 total): Pending Reboot, Power Plan, Energy Saver, Now Playing / Media Session, Human Presence, Ambient Light, Display Brightness, Night Light, Display HDR, and Dynamic Lighting Devices (#116, #117, #118, #119, #121).
- Risk-tiered remote commands for display brightness, audio mute, power and session actions, and allowlisted app launching with opt-in Settings controls (#119, #120).
  Adds `command_brightness` / `command_screen_brightness_level`, `command_audio_mute`, `command_display_off`, `command_sleep`, `command_hibernate`, `command_shutdown`, `command_restart`, and `command_launch_app` under `RemoteCommandPolicy`.
- Opt-in Windows Dynamic Lighting integration for solid, flash, off, and restore effects on connected peripherals (#121).
  Supports `command_dynamic_lighting` via HID `LampArray` discovery.
- Expanded Windows media playback controls with per-app targeting, extended transport actions, and richer Now Playing sensor details (#153).
  Adds `command_media` targeting (`media_package_name` / `source_app_id`), fast-forward, rewind, seek, shuffle, repeat, and playback rate via GSMTC.
- Opt-in remote media playback and Windows text-to-speech announcements that work even while minimized to the system tray (#155).
  Adds `command_play_media` and `TTS` dispatch via `IMediaPlaybackService` using WinRT `MediaPlayer` and `SpeechSynthesizer`.
- Windows taskbar badge for unread notifications and connection errors, with a toggle in Settings (#122).
- Windows Restart Manager support so settings are saved on shutdown and the app restores its visible or tray state after Windows updates (#123).
- Windows Kiosk Mode support for Assigned Access and Shell Launcher v2 (#124).
  Adds `--kiosk`, persistent kiosk lockdown, WebView2 lockdown, DSC v3 kiosk settings, and a deployment guide.
- Windows Share Target integration to open Home Assistant links, start Assist prompts, or send shared text and files to Home Assistant (#126).
  Fires `hawindows_share` events via `windows.shareTarget` activation.
- Windows App Actions and Command Palette extension for quick access to Dashboard, Assist, Settings, and pinned Quick Controls (#127).
- Windows High Contrast theme support and expanded localization readiness across all windows (#128).

### Changed
- Replaced Microsoft Store screenshots with live Windows 11 captures and regenerated the Store overview trailer (#172). <!-- internal -->
- Documented all remote notification commands and policy tiers, and added theme-aware app screenshots to the documentation site (#151, #152). <!-- internal -->
- Split shared and desktop libraries (`HAWindows.Dsc`, `HAWindows.Platform.Desktop`, `HAWindows.Sensors.Desktop`, `HAWindows.WebView`) with shared DI registration and `AppSessionCoordinator` (#135, #137, #138, #139, #140). <!-- internal -->
- Added ADRs for Background Tasks / low-memory tray mode / WNS exploration and opt-in DLNA `media_player` support (#125, #155). <!-- internal -->
- Reduced MSIX CI and release artifact retention and added automatic cleanup for closed PR Actions caches (#148). <!-- internal -->

### Fixed
- Fixed a crash when right-clicking the system tray icon caused by the tray `MenuFlyout` being associated with `MainWindow`'s `XamlRoot` instead of `TrayContextMenuHost`'s window (#170).
- Hosted the system tray context menu in an unconstrained popup to prevent menu label clipping and keep dynamic Quick Actions up to date (#166, #169).
- Switched packaged toast notifications to the inbox Windows notification API so notifications deliver reliably on clean Windows 11 installations (#167, #168).
- Hid stray keyboard accelerator tooltips on window content (#115).
- Fixed Settings window pages shifting right and clipping inside scrollable views (#149).
- Fixed Start Minimized on Windows startup and startup activation races that could unexpectedly show the main window (#150).

## [1.2.0] - 2026-12-26

### Added
- Dedicated Companion App Settings window integrated with Home Assistant's Settings > Companion app menu and Ctrl+, shortcut, with full-bleed dashboard and Follow Home Assistant theme (#69, #70).
- Local network server discovery, multi-server profiles, and automatic local/remote URL switching across Wi-Fi networks and Ethernet (#71, #72).
- 6 new Windows desktop sensors (30 total: User Active, Focus Assist, Audio Muted, Audio Input, Connected Bluetooth Devices, and App Version) with event-driven updates and change-only syncing (#73, #74).
- Redesigned Sensors page with category grouping, status filters, per-sensor icons, Windows privacy permission shortcuts, inline update frequency, and a Sensor Detail page (#74, #82, #83, #84, #85).
- Home Assistant Assist popup with text and voice input, spoken responses, and a configurable global hotkey (#76).
- Quick Entity Controls pinned from Home Assistant's More Info dialog to the System Tray, Taskbar Jump List, and Windows 11 Widgets Board (#78).
- Inline notification replies, rich toast options (priority, silent, persistent), remote notification commands, and Notification History (#75).
- Dashboard display settings: persistent page zoom, F11 fullscreen/kiosk mode, Keep Screen On, Remember Last Page, auto-refresh after inactivity, and external link confirmation (#77).
- Per-server client TLS certificates, strict Windows certificate trust guidance, and optional Windows Hello App Lock (#80).
- In-app Troubleshooting and Diagnostics page with redacted logs, connection status, cache clearing, and sensor re-sync (#79).

### Fixed
- Fixed Settings window and Settings page layout clipping at narrow and resized window sizes (#81).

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
