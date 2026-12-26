---
title: Architecture & API Reference
description: Service initialization chain, project structure, Native AOT conventions, adding ISensor implementations, and Home Assistant mobile_app API reference.
---

# Architecture & API Reference

## Project Layout

```text
src/
├── HAWindows.Core/             # WinUI-free core library (Models, Helpers, Sensors, core Services, IAppInfoProvider)
│   ├── Helpers/                # AppJsonContext, ExternalBusProtocol, SecretProtector, LaunchArguments, WindowBoundsHelper
│   ├── Models/                 # Home Assistant API & settings models ([JsonPropertyName])
│   ├── Sensors/                # ISensor interface + 24 Windows sensor implementations
│   └── Services/               # Settings, Token, HaApi, Webhook, Registration, SensorManager, WebSocket, Location
├── HAWindows.ViewModels/       # WinUI-free MVVM ViewModels & UI seams (IUiDispatcher, IDialogService, IStartupTaskService, ...)
│   ├── SetupViewModel.cs
│   ├── DashboardViewModel.cs
│   ├── SensorsViewModel.cs
│   └── SettingsViewModel.cs
└── HAWindows/                  # WinUI 3 MSIX desktop app
    ├── Program.cs              # Early single-instance activation + --minimized parsing
    ├── App.xaml(.cs)           # Explicit AOT-safe ServiceCollection DI & app lifecycle
    ├── MainWindow.xaml(.cs)    # Full-bleed Dashboard/Setup host, system tray, window bounds, status banner
    ├── SettingsWindow.xaml(.cs)# Dedicated Companion App Settings & Sensors window (launched via config_screen/show, Ctrl+,, tray)
    ├── Platform/               # WinUI/MSIX adapters (MsixAppInfoProvider, MsixStartupTaskService, JumpListService, ...)
    ├── Services/               # NotificationService (Windows App SDK toasts)
    └── Views/                  # SetupPage, DashboardPage, SensorsPage, SettingsPage
```

## Service Initialization & Dependency Injection

`App.xaml.cs` constructs an explicit, AOT-safe `Microsoft.Extensions.DependencyInjection` `ServiceProvider` during `OnLaunched` (exposed via `App.Current.Services`, alongside typed convenience properties):

```text
IAppInfoProvider (MsixAppInfoProvider -> MSIX Package version / assembly fallback)
SettingsService (loaded from %LocalAppData%\HAWindows\settings.json)
  └─► TokenService(Settings)
       └─► HaApiService(Settings, TokenService)
            └─► WebhookService(Settings, HaApi)
                 ├─► RegistrationService(Settings, HaApi, Webhook, IAppInfoProvider)
                 ├─► SensorManager(Webhook, Settings)
                 └─► LocationService(Webhook, Settings)
       └─► WebSocketService(Settings, TokenService)
NotificationService (INotificationHandler, IAppNotificationService; registered before GetActivatedEventArgs)
ViewModels (SetupViewModel, DashboardViewModel, SensorsViewModel, SettingsViewModel)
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
| `/auth/providers` | `GET` | Unauthenticated server reachability check during setup |
| `/auth/authorize` | `GET` | OAuth2 authorization in WebView2 |
| `/auth/token` | `POST` | OAuth2 authorization code exchange and token refresh |
| `/auth/revoke` | `POST` | Refresh token revocation on disconnect |
| `/api/mobile_app/registrations` | `POST` | Device registration returning `webhook_id` and remote URLs |
| `/api/webhook/{id}` | `POST` | Sensor registration/updates, location updates, service calls, events |
| `/api/websocket` | `WS` | Real-time push notifications (`mobile_app/push_notification_channel`) |

### Supported Webhook Message Types

`register_sensor`, `update_sensor_states`, `update_location`, `update_registration`, `call_service`, `fire_event`, `get_config`, `get_zones`, `render_template`, `conversation_process`.
