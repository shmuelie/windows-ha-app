# Copilot Instructions for HA Windows

## Build

```powershell
# Restore + build (requires VS 2026 build tools for MSIX PRI generation)
msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Debug -restore

# dotnet CLI works for restore and code compilation but MSIX packaging
# needs the VS MSBuild toolchain:
dotnet restore HAWindows.slnx
dotnet build src\HAWindows\HAWindows.csproj -p:Platform=x64
```

## Test

```powershell
# Build and run all tests (185 tests across 14 test files)
msbuild tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 -restore
dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build

# Run a single test
dotnet test tests\HAWindows.Tests\HAWindows.Tests.csproj -p:Platform=x64 --no-build --filter "FullyQualifiedName~TokenResponse_Deserializes"
```

The test project references the WinUI-free `HAWindows.Core` and `HAWindows.ViewModels` libraries directly, avoiding the Windows App SDK module initializer so all core service, sensor, and ViewModel tests run outside a packaged app context.

## Architecture

### Project Split & Dependency Injection

Shared, AppContainer-safe code lives in `HAWindows.Core` (zero Win32 P/Invokes, Registry, COM, or desktop NuGet dependencies), `HAWindows.ViewModels`, and `HAWindows.WebView` (CsWinRT `CoreWebView2` controllers with no XAML dependency). Full-trust desktop concerns live in `HAWindows.Platform.Desktop`, `HAWindows.Sensors.Desktop`, and `HAWindows.Dsc`.

`App.xaml.cs` composes explicit, AOT-safe `Microsoft.Extensions.DependencyInjection` extensions (`AddHAWindowsDesktopPlatform()`, `AddHAWindowsCoreSensors()`, `AddHAWindowsDesktopSensors()`, `AddHAWindowsCore()`, `AddHAWindowsViewModels()`) plus WinUI/MSIX adapters (`Platform/WinUiAdapters.cs`) during `OnLaunched` (exposed via `App.Current.Services` and `App.Current.Session` / `AppSessionCoordinator`):

```
IAppInfoProvider (MsixAppInfoProvider)
SettingsService (standalone, loaded from disk)
  └─► TokenService(Settings)
       └─► HaApiService(Settings, TokenService)
            └─► WebhookService(Settings, HaApi)
                 ├─► RegistrationService(Settings, HaApi, Webhook, IAppInfoProvider)
                 ├─► SensorManager(Webhook, Settings)
                 └─► LocationService(Webhook, Settings)
       └─► WebSocketService(Settings, TokenService)
NotificationService (INotificationHandler, IAppNotificationService)
ViewModels (SetupViewModel, DashboardViewModel, SensorsViewModel, SettingsViewModel)
```

### Authentication & Registration Flow

1. **SetupPage** — user enters HA server URL, validates via `GET /auth/providers`
2. **OAuth2 in WebView2** — navigates to `/auth/authorize` with client_id `https://github.com/shmuelie/windows-ha-app`, intercepts redirect to extract auth code
3. **TokenService.ExchangeCodeAsync** — `POST /auth/token` to get access + refresh tokens
4. **RegistrationService.RegisterDeviceAsync** — `POST /api/mobile_app/registrations` with device metadata, receives `webhook_id` + optional `cloudhook_url`/`remote_ui_url`
5. **DashboardPage** loads the HA frontend in WebView2 with external auth token injection

Token refresh uses a `SemaphoreSlim(1,1)` to prevent concurrent refresh races, and caches expiry with a 30-second safety buffer.

### Webhook URL Fallback

`WebhookService.SendAsync` tries URLs in priority order: cached last-success URL → cloudhook → remote UI → local instance. A 410 response means the registration was deleted. Successful URLs are cached for subsequent calls.

### Sensor System

All sensors implement `ISensor`. AppContainer-safe WinRT/.NET sensors (19) live in `HAWindows.Core/Sensors/` (`CoreSensorCatalog`), while full-trust Win32/Registry/COM/PerfCounter sensors (21) live in `HAWindows.Sensors.Desktop/Sensors/` (`DesktopSensorCatalog`). `SensorManager` receives its active `IEnumerable<ISensor>` via DI, registers enabled ones via `register_sensor` webhook on startup, then batch-updates via `update_sensor_states` on a timer (default 60s, minimum 15s). If HA responds with `is_disabled: true`, the manager syncs that state locally; if HA responds with `not_registered`, the sensor is cleared from the registered set for re-registration.

To add a new sensor: create a class implementing `ISensor` in `HAWindows.Core/Sensors/` (if AppContainer-safe) or `HAWindows.Sensors.Desktop/Sensors/` (if full-trust), register it in the matching catalog & DI extension (`AddHAWindowsCoreSensors` / `AddHAWindowsDesktopSensors`), and add a default entry in `AppSettings.CreateDefaultEnabledSensors()`.

### WebSocket Notifications

`WebSocketService` connects to `wss://{host}/api/websocket`, authenticates, then subscribes via `mobile_app/push_notification_channel`. Push events are forwarded to `NotificationService` which creates Windows toast notifications via `AppNotificationBuilder`. Auto-reconnects after 15s on disconnect.

### Navigation

`MainWindow` hosts a full-bleed `Frame` (with WinUI 3 `TitleBar` and Mica backdrop) showing `SetupPage` when unauthenticated and `DashboardPage` (WebView2) when authenticated—without a duplicate outer `NavigationView` or browser toolbar. Home Assistant's **Settings → Companion app** (`config_screen/show`), `Ctrl+,`, system tray menu, taskbar Jump List, and `hawindows://settings` / `hawindows://sensors` open the dedicated native `SettingsWindow`, which hosts `SettingsPage` and drills into `SensorsPage` with TitleBar Back and BreadcrumbBar navigation.

### External Bus Bridge

`ExternalBusProtocol` (`src/HAWindows.Core/Helpers/ExternalBusProtocol.cs`) exposes both `window.externalAppV2` and legacy `window.externalApp` in main-frame trusted HA origins, advertising `hasSettingsScreen: true`, `hasSplashscreen: true`, `downloadFileSupported: true`, and `appVersion`. It handles `config/get`, `config_screen/show`, `frontend/loaded`, `connection-status`, `theme-update` (paired with the `HomeAssistant` AppTheme option), and `frontend/reload_and_clear_cache`, and sends SPA `navigate` commands over `window.externalBus` with automatic fallback to `CoreWebView2.Navigate`.

## Conventions

- **JSON models**: All properties use `[JsonPropertyName("snake_case")]` to match the HA API. Serialization uses `JsonNamingPolicy.CamelCase` with `DefaultIgnoreCondition.WhenWritingNull`.
- **Settings persistence**: JSON file at `%LocalAppData%\HAWindows\settings.json`. Modify `App.Current.Settings.Data.*` then call `await SaveAsync()`.
- **Async**: Event handlers are `async void`; background tasks use `_ = SomeAsync()` (explicit discard). Cancellation via `CancellationTokenSource` on WebSocket/location services.
- **Private fields**: `_camelCase`. Sensor properties are interface-driven (readonly getters).
- **Windows APIs**: Sensors and services use a mix of WinRT APIs (`Battery`, `Radio`, `Geolocator`, `NetworkInformation`, `MediaDevice`), Win32 P/Invoke (`GlobalMemoryStatusEx`, `EnumDisplaySettingsW`, `EnumDisplayDevicesW`, `GetForegroundWindow`, `OpenInputDesktop`, DPAPI `CryptProtectData`), Windows Registry (CPU/BIOS info, privacy ConsentStore, Personalize theme), performance counters, and `[GeneratedComInterface]` COM interop (`IAudioEndpointVolume`). No `System.Management`/WMI is used (removed for Native AOT compatibility).
- **XAML**: Card-style layouts with `CardBackgroundFillColorDefaultBrush`, `ToggleSwitch` for boolean settings, `ContentDialog` for confirmations (always set `XamlRoot = this.XamlRoot`).
- **Changelog**: Update `CHANGELOG.md` under `## [Unreleased]` as part of every PR that introduces user-facing features, fixes, or notable internal changes, using Keep a Changelog subsections (`Added`, `Changed`, `Deprecated`, `Removed`, `Fixed`, `Security`) and referencing the PR/issue number. Append `<!-- internal -->` to internal-only entries (refactors, CI, ADRs) so `scripts/New-StoreReleaseNotes.ps1` excludes them from Microsoft Store release notes.

## Home Assistant API Reference

| Endpoint | Method | Purpose |
|----------|--------|---------|
| `/auth/providers` | GET | Connectivity check (unauthenticated) |
| `/auth/authorize` | GET | OAuth2 authorization |
| `/auth/token` | POST | Token exchange and refresh |
| `/auth/revoke` | POST | Refresh token revocation |
| `/api/mobile_app/registrations` | POST | Device registration |
| `/api/webhook/{id}` | POST | Sensor data, location, service calls (no auth needed) |
| `/api/websocket` | WS | Push notifications, real-time events |

Webhook message types: `register_sensor`, `update_sensor_states`, `update_location`, `update_registration`, `call_service`, `fire_event`, `get_config`, `get_zones`, `render_template`, `conversation_process`.
