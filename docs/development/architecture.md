---
title: Architecture & API Reference
description: Service initialization chain, project structure, Native AOT conventions, adding ISensor implementations, and Home Assistant mobile_app API reference.
---

# Architecture & API Reference

## Project Layout

```text
src/
├── HAWindows.Core/             # 100% AppContainer-safe core library (Models, Helpers, 19 WinRT sensors, core Services, DI extensions, AppSessionCoordinator)
│   ├── DependencyInjection/    # AddHAWindowsCore(), AddHAWindowsCoreSensors()
│   ├── Helpers/                # AppJsonContext, ExternalBusProtocol, HotkeyParser, LaunchArguments, SettingsFileLock
│   ├── Models/                 # Home Assistant API & settings models ([JsonPropertyName])
│   ├── Sensors/                # ISensor, CoreSensorCatalog + 19 AppContainer-safe WinRT/.NET sensors
│   └── Services/               # Settings, Token, HaApi, Webhook, Registration, SensorManager, WebSocket, Location, AppSessionCoordinator, platform interfaces
├── HAWindows.ViewModels/       # WinUI-free MVVM ViewModels, UI seams, and AddHAWindowsViewModels()
├── HAWindows.WebView/          # Shared CoreWebView2 controllers (DashboardWebViewController, OAuthWebViewController) via CsWinRT projection (no XAML dependency)
├── HAWindows.Platform.Desktop/ # Full-trust desktop implementations (DPAPI SecretProtector, DesktopAppStoragePaths, Win32 MicrophoneRecorder, Registry BIOS/ConsentStore, WindowBoundsHelper, WidgetCardBuilder, WindowsKioskEnvironmentDetector)
├── HAWindows.Sensors.Desktop/  # 21 full-trust Win32/Registry/COM/PerformanceCounter sensors + DesktopSensorCatalog & AddHAWindowsDesktopSensors()
├── HAWindows.Dsc/              # Microsoft DSC v3 CLI resource hosting (Shmuelie.Dsc.Hosting)
└── HAWindows/                  # WinUI 3 MSIX desktop app
    ├── Program.cs              # Fast-path DSC CLI / Widget COM server / single-instance activation
    ├── App.xaml(.cs)           # Composes shared DI extensions + WinUI 3 desktop adapters
    ├── MainWindow.xaml(.cs)    # Full-bleed Dashboard/Setup host, system tray, window bounds, status banner
    ├── SettingsWindow.xaml(.cs)# Dedicated Companion App Settings & Sensors window (launched via config_screen/show, Ctrl+,, tray)
    ├── Platform/               # WinUI/MSIX adapters (MsixAppInfoProvider, MsixStartupTaskService, JumpListService, ...)
    ├── Services/               # NotificationService (Windows App SDK toasts)
    └── Views/                  # Thin WinUI 3 wrappers over shared ViewModels and HAWindows.WebView controllers
```

## Service Initialization & Dependency Injection

`App.xaml.cs` composes explicit, AOT-safe `Microsoft.Extensions.DependencyInjection` extensions (`AddHAWindowsDesktopPlatform()`, `AddHAWindowsCoreSensors()`, `AddHAWindowsDesktopSensors()`, `AddHAWindowsCore()`, `AddHAWindowsViewModels()`) alongside WinUI 3 desktop UI adapters during `OnLaunched`. `AppSessionCoordinator` owns startup initialization, secret redaction, authenticated service start/teardown, HTTP 410 registration recovery, server switching/removal, disconnect, and clean shutdown:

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
