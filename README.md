# HA Windows

[![CI](https://github.com/shmuelie/windows-ha-app/actions/workflows/ci.yml/badge.svg)](https://github.com/shmuelie/windows-ha-app/actions/workflows/ci.yml)
[![Docs](https://github.com/shmuelie/windows-ha-app/actions/workflows/pages.yml/badge.svg)](https://shmuelie.github.io/windows-ha-app/)

A native [Home Assistant](https://www.home-assistant.io/) companion app for Windows, providing the same capabilities as the iOS and Android companion apps — built with WinUI 3, .NET 11, and packaged as MSIX.

📖 **[Read the full documentation](https://shmuelie.github.io/windows-ha-app/)** for installation, OAuth2 setup, the 24-sensor reference, push notifications, troubleshooting, and architecture guides.

## Features

### 🏠 Dashboard

Full Home Assistant frontend embedded edge-to-edge via WebView2 with native OAuth2 authentication and Home Assistant's External Bus v2 bridge. Access Companion App Settings directly from Home Assistant's **Settings → Companion app** (or `Ctrl+,`, the system tray, or the taskbar Jump List) in a dedicated native settings window alongside your dashboard.

### 📡 Device Sensors

Reports 24 Windows device sensors to your HA instance, available for automations and dashboards:

| Sensor | Details |
|--------|---------|
| Battery | Level (%), charging state, charge rate, power save mode |
| Network | Connection type, WiFi SSID, signal strength, IP address |
| CPU | Usage (%), processor name, clock speed, core count |
| Memory | Usage (%), available GB, total/used breakdown |
| Storage | Free GB, usage (%), per-drive breakdown |
| Display | Monitor count, primary resolution, refresh rate |
| Bluetooth | On/off state |
| Audio | Output device name, system volume (%) |
| Active Window | Current foreground app name and window title |
| Screen State | On/locked detection |
| Power Source | AC or battery |
| System | Uptime (hours), last boot time, process count, current user |
| Privacy | Microphone in use, camera in use (binary sensors) |
| Theme | Windows light/dark mode, app theme, transparency state |

Sensors are individually toggleable and update on a configurable interval (default 60s).

### 🔔 Push Notifications

Real-time notifications delivered via WebSocket — no cloud push service required:

- Actionable buttons that fire events back to HA automations
- Image attachments
- Notification grouping and tagging
- Notification clearing (individual by tag or all)
- Replace existing notifications by tag
- Click-to-navigate: `data.url` opens URLs, `data.clickAction` supported
- Notification commands: `command_screen_on`, `command_app_lock`, `command_update_sensors`
- Uses Windows native toast notifications

### 📍 Location Tracking

GPS-based device tracking via the Windows Geolocation API, with periodic updates sent to your HA instance for zone-based automations.

### 🖥️ System Tray

Minimize to the system tray to run in the background. Right-click context menu provides quick access to the dashboard, settings, and exit.

### ⚡ Additional

- **Single instance** — second launches bring the existing window to front
- **Auto-start** — optional Windows startup task
- **Deep linking** — `hawindows://` protocol handler
- **Webhook fallback** — automatically switches between cloudhook, remote UI, and local URLs
- **Assist integration** — send text to HA's conversation pipeline via webhook
- **Template rendering** — render HA templates from the app
- **Service calls** — trigger HA service actions and fire events

## Requirements

### Running the Packaged App (MSIX)

- Windows 10 (19041+) or Windows 11 (`x64` or `arm64`)
- Microsoft Edge WebView2 Runtime (included with Windows 11 and modern Windows 10)
- Self-contained / Native AOT MSIX releases bundle the .NET and Windows App SDK runtimes; no separate runtime installation is required. (Framework-dependent development builds require the [.NET 11 Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) and [Windows App SDK 1.8+ Runtime](https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads).)

## Getting Started

1. Install the app (install/sideload the MSIX or build from source)
2. Enter your Home Assistant server URL (e.g., `http://homeassistant.local:8123`)
3. Sign in with your HA account via the OAuth2 flow
4. The app automatically registers as a `mobile_app` device in HA
5. Your sensors and device tracker appear in Home Assistant

## Building

Requires **Visual Studio 2026** (MSBuild 18.x) with the **.NET desktop development** and **Windows application development** workloads installed (plus **Desktop development with C++** for Release Native AOT builds). Visual Studio 2022 cannot load .NET 11 projects.

```powershell
# Build (uses VS MSBuild for MSIX PRI generation)
msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Release -restore

# Or via dotnet CLI (restore + compile, but MSIX packaging needs VS MSBuild)
dotnet restore HAWindows.slnx
dotnet build src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Release

# Run tests
msbuild tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 -restore
dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build
```

### Platforms

| Platform | Runtime Identifier |
|----------|--------------------|
| x64 | `win-x64` |
| ARM64 | `win-arm64` |

## Architecture

```
src/HAWindows/
├── App.xaml(.cs)           # App lifecycle, single-instance, service initialization
├── MainWindow.xaml(.cs)    # Full-bleed Dashboard/Setup window, system tray, window lifecycle
├── SettingsWindow.xaml(.cs)# Dedicated Companion App Settings & Sensors window
├── Helpers/                # Cross-cutting AOT & security helpers
│   ├── AppJsonContext.cs   # System.Text.Json source-generation contexts & DTOs
│   └── SecretProtector.cs  # Windows DPAPI (CurrentUser) encryption for stored secrets
├── Models/                 # Data models with [JsonPropertyName] for HA API
│   ├── AppSettings.cs      # Persisted settings (tokens, webhook, sensor config)
│   ├── HaRegistration.cs   # OAuth token + device registration types
│   ├── SensorModels.cs     # Sensor registration/update payloads
│   └── WebhookModels.cs    # Webhook request/response types
├── Sensors/                # ISensor implementations (24 sensors)
│   ├── ISensor.cs          # Sensor interface (state, attributes, registration)
│   ├── AudioSensor.cs      # WinRT MediaDevice + COM IAudioEndpointVolume
│   ├── BatterySensor.cs    # WinRT Battery & PowerManager APIs
│   ├── BluetoothSensor.cs  # WinRT Radio API
│   ├── CpuSensor.cs        # PerformanceCounter + Windows Registry
│   ├── DisplaySensor.cs    # Win32 P/Invoke (GetSystemMetrics / EnumDisplaySettingsW)
│   ├── MemorySensor.cs     # Win32 P/Invoke GlobalMemoryStatusEx
│   ├── NetworkSensor.cs    # WinRT NetworkInformation
│   ├── PowerSensor.cs      # Power source, uptime, process count, current user
│   ├── PrivacySensor.cs    # CapabilityAccessManager registry (mic/camera in use)
│   ├── StorageSensor.cs    # DriveInfo
│   ├── SystemSensor.cs     # Foreground active window & workstation lock state
│   └── ThemeSensor.cs      # Windows Personalize registry (light/dark/transparency)
├── Services/               # Business logic
│   ├── INotificationHandler.cs # Notification handler abstraction
│   ├── SettingsService.cs  # Atomic JSON persistence (%LocalAppData%) with DPAPI
│   ├── TokenService.cs     # OAuth2 token exchange/refresh/revoke
│   ├── HaApiService.cs     # HTTP client with auto Bearer token & 401 retry
│   ├── WebhookService.cs   # Webhook POST with URL fallback chain & 410 handling
│   ├── RegistrationService.cs  # mobile_app device registration (registry BIOS info)
│   ├── SensorManager.cs    # Sensor lifecycle + periodic batch updates
│   ├── WebSocketService.cs # WS connection, auth, push notifications & reconnect
│   ├── NotificationService.cs  # Windows toast notification handler
│   └── LocationService.cs  # GPS tracking via Geolocator
└── Views/
    ├── SetupPage.xaml(.cs)      # Server URL + OAuth2 WebView2 flow
    ├── DashboardPage.xaml(.cs)  # HA frontend in WebView2 + externalApp bridge
    ├── SettingsPage.xaml(.cs)   # Connection, sensor, location, notification settings
    └── SensorsPage.xaml(.cs)    # Sensor enable/disable + live state
```

Services are initialized in `App.xaml.cs` using a simple service locator pattern (no DI container), accessible via `App.Current.<ServiceName>`.

## Home Assistant Integration

The app integrates with Home Assistant using the official [native app integration API](https://developers.home-assistant.io/docs/api/native-app-integration/):

1. **Authentication** — OAuth2 via `/auth/authorize`, `/auth/token`, and `/auth/revoke`
2. **Registration** — `POST /api/mobile_app/registrations` to register as a companion device
3. **Sensors** — Webhook `register_sensor` and `update_sensor_states` to push device data
4. **Location** — Webhook `update_location` for GPS tracking
5. **Notifications** — WebSocket `mobile_app/push_notification_channel` subscription
6. **Services** — Webhook `call_service` and `fire_event` for automations

## Contributing

1. Fork and clone the repository
2. Open `HAWindows.slnx` in **Visual Studio 2026**
3. Build and run (`F5` with `x64` or `arm64` platform selected)
4. Make changes and verify builds and `HAWindows.Tests` pass

### Adding a New Sensor

1. Create a class in `src/HAWindows/Sensors/` implementing `ISensor`
2. Add it to the sensor list in `SensorManager`'s constructor
3. Add a default enabled/disabled entry in `AppSettings.CreateDefaultEnabledSensors()`

## Privacy & Security

- **Privacy:** All data is sent solely to your configured Home Assistant instance; no developer or third-party telemetry is collected. See [PRIVACY.md](PRIVACY.md).
- **Security:** OAuth2 tokens and webhook secrets are encrypted at rest with Windows DPAPI (`CurrentUser` scope). To report a vulnerability, see [SECURITY.md](SECURITY.md).

## License

[MIT](LICENSE)
