---
title: Architecture & API Reference
description: Service initialization chain, project structure, Native AOT conventions, adding ISensor implementations, and Home Assistant mobile_app API reference.
---

# Architecture & API Reference

## Project Layout

```text
src/HAWindows/
├── App.xaml(.cs)               # App lifecycle, single-instance activation, service ownership
├── MainWindow.xaml(.cs)        # NavigationView, system tray, window lifecycle
├── Helpers/
│   ├── AppJsonContext.cs       # System.Text.Json source-generation contexts & DTOs
│   └── SecretProtector.cs      # Windows DPAPI (CurrentUser) encryption for stored secrets
├── Models/                     # Home Assistant API & settings models ([JsonPropertyName])
├── Sensors/                    # ISensor interface + 24 Windows sensor implementations
├── Services/                   # Core API, OAuth, webhook, WebSocket, sensor, location, notification services
└── Views/                      # SetupPage, DashboardPage, SensorsPage, SettingsPage
```

## Service Initialization Chain

`App.xaml.cs` constructs and owns all services in dependency order during `OnLaunched`, exposed via `App.Current.<ServiceName>`:

```text
SettingsService (loaded from %LocalAppData%\HAWindows\settings.json)
  └─► TokenService(Settings)
       └─► HaApiService(Settings, TokenService)
            └─► WebhookService(Settings, HaApi)
                 ├─► RegistrationService(Settings, HaApi, Webhook)
                 ├─► SensorManager(Webhook, Settings)
                 └─► LocationService(Webhook, Settings)
       └─► WebSocketService(Settings, TokenService)
NotificationService (standalone; registered before GetActivatedEventArgs)
```

## Native AOT & Code Conventions

- **Strict AOT & Trimming**: `TreatWarningsAsErrors`, `IsAotCompatible`, `EnableAotAnalyzer`, `EnableTrimAnalyzer`, and `CsWinRTAotWarningLevel=2` are enabled across builds.
- **Reflection-Free JSON**: `JsonSerializerIsReflectionEnabledByDefault` is `false`. Register every serialized DTO in `src/HAWindows/Helpers/AppJsonContext.cs` using `[JsonPropertyName("snake_case")]` and pass explicit `JsonTypeInfo<T>` metadata.
- **No WMI / `System.Management`**: Hardware and OS metrics use WinRT APIs, Win32 P/Invoke, Windows Registry, performance counters, and `[GeneratedComInterface]` COM interop (`IAudioEndpointVolume`).
- **Deterministic Releases**: Release builds apply `Deterministic`, `PathMap`, and `/PDBALTPATH:%_PDB%`, verified in CI by `scripts/Verify-Msix.ps1`.

## Adding a New Sensor

1. Create a class in `src/HAWindows/Sensors/` implementing `ISensor` (`UniqueId`, `Name`, `SensorType`, `Icon`, `DeviceClass`, `UnitOfMeasurement`, `StateClass`, `EntityCategory`, and `GetStateAsync()`).
2. Add an instance to `_allSensors` in `SensorManager`'s constructor (`src/HAWindows/Services/SensorManager.cs`).
3. Add a default entry in `AppSettings.CreateDefaultEnabledSensors()` (`src/HAWindows/Models/AppSettings.cs`).
4. Add unit tests under `tests/HAWindows.Tests/` and update the [Windows Device Sensors](../features/sensors.md) reference table.

## Home Assistant `mobile_app` API Reference

HA Windows implements the official [Home Assistant Native App Integration API](https://developers.home-assistant.io/docs/api/native-app-integration/):

| Endpoint | Method | Purpose |
|----------|--------|---------|
| `/api/config` | `GET` | Server reachability check during setup |
| `/auth/authorize` | `GET` | OAuth2 authorization in WebView2 |
| `/auth/token` | `POST` | OAuth2 authorization code exchange and token refresh |
| `/auth/revoke` | `POST` | Refresh token revocation on disconnect |
| `/api/mobile_app/registrations` | `POST` | Device registration returning `webhook_id` and remote URLs |
| `/api/webhook/{id}` | `POST` | Sensor registration/updates, location updates, service calls, events |
| `/api/websocket` | `WS` | Real-time push notifications (`mobile_app/push_notification_channel`) |

### Supported Webhook Message Types

`register_sensor`, `update_sensor_states`, `update_location`, `update_registration`, `call_service`, `fire_event`, `get_config`, `get_zones`, `render_template`, `conversation_process`.
