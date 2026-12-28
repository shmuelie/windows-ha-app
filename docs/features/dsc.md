---
title: Declarative Configuration (DSC v3)
description: Configure HA Windows preferences and sensor enablement declaratively with Microsoft DSC v3 and WinGet Configuration.
---

# Declarative Configuration (Microsoft DSC v3)

HA Windows exposes Native AOT, command-based [Microsoft DSC v3](https://learn.microsoft.com/powershell/dsc/overview) resources directly through its `hawindows.exe` MSIX App Execution Alias (`hawindows.exe dsc ...`). Invocations execute on a CLI fast-path before WinUI initialization and run in the invoking user's context, transparently honoring MSIX Desktop Bridge `%LocalAppData%\HAWindows\settings.json` redirection.

Packaged MSIX builds stage `shmuelie.hawindows.settings.dsc.resource.json` and `shmuelie.hawindows.sensor.dsc.resource.json` at the package root so `dsc.exe` discovers them automatically via `Microsoft.Windows.Appx/Discover`.

## Available Resources

| Resource Type | Subcommand | Operations | Description |
|---------------|------------|------------|-------------|
| `Shmuelie.HAWindows/Settings` | `settings` | `get`, `test`, `set`, `export`, `schema` | Manages non-secret preferences (`serverUrl`, `deviceName`, `minimizeToTray`, `startMinimized`, `locationTrackingEnabled`, `sensorUpdateIntervalSeconds`, `notificationsEnabled`, `appTheme` [`System`/`HomeAssistant`/`Light`/`Dark`], `homeWifiSsid`, `pageZoomPercent`, `launchInFullscreen`, `kioskLockdownEnabled`, `keepScreenOn`, `rememberLastPage`, `autoRefreshOnResume`, `confirmExternalLinks`). |
| `Shmuelie.HAWindows/Sensor` | `sensor` | `get`, `test`, `set`, `export`, `schema` | Manages individual sensor enablement in `enabledSensors`, keyed by `uniqueId`. |

> [!NOTE]
> DPAPI-encrypted credentials (`accessToken`, `refreshToken`, `webhookId`, `webhookSecret`), `deviceId`, window bounds, and unrelated JSON keys are never exposed by `get`/`export` and are preserved atomically during `set`.

## Example `.dsc.yaml` Configuration

```yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: HA Windows preferences
    type: Shmuelie.HAWindows/Settings
    properties:
      serverUrl: https://homeassistant.local:8123
      minimizeToTray: true
      startMinimized: true
      sensorUpdateIntervalSeconds: 30
      notificationsEnabled: true
      appTheme: Dark
      homeWifiSsid: MyHomeWiFi

  - name: Disable microphone privacy sensor
    type: Shmuelie.HAWindows/Sensor
    properties:
      uniqueId: microphone_in_use
      enabled: false

  - name: Enable battery level sensor
    type: Shmuelie.HAWindows/Sensor
    properties:
      uniqueId: battery_level
      enabled: true
```

Apply or test the configuration with `dsc.exe`:

```powershell
# Verify discovery
dsc resource list 'Shmuelie.HAWindows/*'

# Check drift without modifying settings.json
dsc config test --file ha-windows.dsc.yaml

# Apply desired state
dsc config set --file ha-windows.dsc.yaml

# Export current settings and sensor states
dsc resource export --resource Shmuelie.HAWindows/Settings
dsc resource export --resource Shmuelie.HAWindows/Sensor
```

## Direct CLI Usage

You can also invoke the subcommand directly (optionally targeting a custom config file with `--config <path>` or the `configPath` JSON property):

```powershell
# Print Draft 2020-12 JSON Schema
hawindows.exe dsc settings schema
hawindows.exe dsc sensor schema

# Inspect current settings
'{}' | hawindows.exe dsc settings get

# Dry-run an update against a custom file
'{"appTheme":"Dark","sensorUpdateIntervalSeconds":30}' | hawindows.exe dsc --config C:\temp\settings.json settings set --what-if
```
