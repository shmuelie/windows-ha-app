---
title: Windows Kiosk Mode (Assigned Access & Shell Launcher v2)
description: Deploy HA Windows on dedicated Windows wall panels and kiosks using Multi-App Assigned Access or Shell Launcher v2.
---

# Windows Kiosk Mode

HA Windows supports dedicated Windows wall-panel and kiosk deployments via:

- **Windows Assigned Access — Restricted User Experience (Multi-App Kiosk)** on Windows 10/11 **Pro, Enterprise, Education, and IoT Enterprise** (`AllAppsList` with `rs5:AutoLaunch="true"`).
- **Windows Shell Launcher v2** on Windows 10/11 **Enterprise, Education, and IoT Enterprise** (replaces `explorer.exe` with `CustomShellHost.exe`).

> [!NOTE]
> **Single-App Assigned Access (above the lock screen)**: Because HA Windows is a WinUI 3 packaged desktop app (`packagedClassicApp` with `runFullTrust` for Windows device sensors and WebView2), Windows Settings' single-app Assigned Access picker (`KioskModeApp` above the lock screen) currently accepts only AppContainer UWP apps or Microsoft Edge. Use Multi-App Assigned Access on Windows Pro or Shell Launcher v2 on Enterprise/IoT instead.

## How Kiosk Lockdown Activates

HA Windows activates kiosk lockdown automatically whenever **any** of the following is true:

1. Launched with the **`--kiosk`** CLI flag (for example in `rs5:AutoLaunchArguments="--kiosk"` or Shell Launcher `<Shell>`).
2. **Kiosk Lockdown Mode** (`kioskLockdownEnabled`) is enabled in **Settings → Dashboard & Display** or via Microsoft DSC v3.
3. No Windows Explorer shell (`Shell_TrayWnd`) is running (such as under **Shell Launcher v2**).
4. An active Windows **Assigned Access** configuration is detected for the signed-in user.

When active, HA Windows automatically:
- Forces the main window visible and locked fullscreen (ignoring `StartMinimized`, `--minimized`, `MinimizeToTray`, and `F11` exit).
- Keeps the display awake (`SetThreadExecutionState`).
- Safely skips Explorer-dependent shell surfaces (system tray, taskbar Jump List, taskbar badge, global hotkeys, file pickers, folder launches, and `ms-settings:` links).
- Locks down WebView2 (disables default context menus, browser accelerator keys, DevTools, and external-origin browser launches) and stores WebView2 profile data under `%LocalAppData%\HAWindows\WebView2`.
- Auto-recovers from `CoreWebView2.ProcessFailed` crashes using bounded exponential backoff.
- Gates **Settings**, **Assist**, and **Disconnect / Revoke Auth** behind Windows Hello authentication (or blocks them if Windows Hello is unavailable).

## Provisioning the MSIX Package

Install or provision HA Windows for the kiosk user account before applying your kiosk profile:

```powershell
# Provision for all users (including local standard kiosk accounts)
Add-AppxProvisionedPackage -Online -PackagePath .\HAWindows.msix -SkipLicense

# Inspect the installed PackageFamilyName / AUMID
Get-AppxPackage *HomeAssistantAppforWindows* | Select-Object Name, PackageFamilyName
# AUMID format: 56889Shmuelie.HomeAssistantAppforWindows_<publisherId>!App
```

Sign in once as the kiosk account (or configure `settings.json` via [DSC v3](dsc.md)) to complete initial Home Assistant OAuth2 sign-in.

## Sample 1: Assigned Access Multi-App Kiosk XML (Windows Pro+)

> [!IMPORTANT]
> Multi-App Assigned Access generates AppLocker rules. Include both HA Windows (`HAWindows.exe` App Execution Alias / package executable) and the **Microsoft Edge WebView2 Runtime** (`msedgewebview2.exe`) in `<AllowedApps>` so embedded dashboards initialize cleanly under AppLocker.

```xml
<?xml version="1.0" encoding="utf-8"?>
<AssignedAccessConfiguration
  xmlns="http://schemas.microsoft.com/AssignedAccess/2017/config"
  xmlns:rs5="http://schemas.microsoft.com/AssignedAccess/201810/config"
  xmlns:v5="http://schemas.microsoft.com/AssignedAccess/2022/config">
  <Profiles>
    <Profile Id="{9A2A490F-10F6-4764-974A-43B19E722C23}" Name="HAWindowsKiosk">
      <AllAppsList>
        <AllowedApps>
          <App DesktopAppPath="%LOCALAPPDATA%\Microsoft\WindowsApps\hawindows.exe"
               rs5:AutoLaunch="true"
               rs5:AutoLaunchArguments="--kiosk" />
          <App DesktopAppPath="%ProgramFiles(x86)%\Microsoft\EdgeWebView\Application\msedgewebview2.exe" />
        </AllowedApps>
      </AllAppsList>
      <rs5:FileExplorerNamespaceRestrictions />
      <Taskbar ShowTaskbar="false" />
    </Profile>
  </Profiles>
  <Configs>
    <Config>
      <Account>HAWallPanel</Account>
      <DefaultProfile Id="{9A2A490F-10F6-4764-974A-43B19E722C23}" />
    </Config>
  </Configs>
</AssignedAccessConfiguration>
```

## Sample 2: Shell Launcher v2 XML (Windows Enterprise / Education / IoT)

```xml
<?xml version="1.0" encoding="utf-8"?>
<ShellLauncherConfiguration
  xmlns="http://schemas.microsoft.com/ShellLauncher/2018/Configuration"
  xmlns:V2="http://schemas.microsoft.com/ShellLauncher/2019/Configuration">
  <Profiles>
    <DefaultProfile>
      <Shell Shell="%SystemRoot%\explorer.exe" />
    </DefaultProfile>
    <Profile Id="{4C86A4D3-2F49-4F0F-9D6E-4821B97A1B12}" Name="HAWindowsShell">
      <Shell Shell="%LOCALAPPDATA%\Microsoft\WindowsApps\hawindows.exe --kiosk"
             V2:AppType="Desktop"
             V2:AllAppsFullScreen="true">
        <ReturnCodeActions>
          <ReturnCodeAction ReturnCode="0" Action="RestartShell" />
          <ReturnCodeAction ReturnCode="-1" Action="RestartDevice" />
        </ReturnCodeActions>
        <DefaultAction Action="RestartShell" />
      </Shell>
    </Profile>
  </Profiles>
  <Configs>
    <Config>
      <Account>HAWallPanel</Account>
      <Profile Id="{4C86A4D3-2F49-4F0F-9D6E-4821B97A1B12}" />
    </Config>
  </Configs>
</ShellLauncherConfiguration>
```

## Declarative Kiosk Preferences with DSC v3

You can pre-configure display and kiosk preferences declaratively via `Shmuelie.HAWindows/Settings`:

```yaml
$schema: https://aka.ms/dsc/schemas/v3/bundled/config/document.json
resources:
  - name: Wall panel display settings
    type: Shmuelie.HAWindows/Settings
    properties:
      launchInFullscreen: true
      kioskLockdownEnabled: true
      keepScreenOn: true
      pageZoomPercent: 110
      rememberLastPage: true
      autoRefreshOnResume: true
      confirmExternalLinks: true
```
