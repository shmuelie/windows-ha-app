# Microsoft Store Desktop Screenshots

All screenshots are authentic live-captured `1920x1080` PNG renders of the running **Home Assistant App for Windows** WinUI 3 application on Windows 11, with no marketing headlines, taglines, or synthetic pill badges. Primary UI content is framed within the upper two-thirds so Store overlays do not obscure key controls.

| File | View |
|------|------|
| `01-dashboard.png` | Embedded Home Assistant dashboard in Fluent dark mode (`MainWindow` + `DashboardPage`). |
| `02-dashboard-light.png` | Embedded Home Assistant dashboard in Fluent light mode. |
| `03-sensors.png` | Live readings and toggles for Windows device, hardware, network, and audio sensors (`SensorsPage`, up to 40 sensors). |
| `04-sensors-privacy-filter.png` | Filtered sensor list highlighting microphone, camera, active window, lock state, and focus privacy/activity sensors. |
| `05-notifications.png` | Real-time actionable Windows 11 toast notification received over Home Assistant WebSocket (`NotificationService`) with live taskbar badge. |
| `06-system-tray.png` | Windows 11 system tray background icon and `MainWindow` context menu (`Show`, `Dashboard`, `Assist`, `Sensors`, `Settings`, `Exit`). |
| `07-settings-connection.png` | `SettingsPage` server connection expander, configured servers, app theme, tray minimization, and Windows startup task controls. |
| `08-settings-location-notifications.png` | `SettingsPage` push notifications, taskbar badge status, remote notification commands, Dynamic Lighting, notification history, and Assist controls. |
| `09-setup-connect.png` | Guided `SetupPage` server URL onboarding prior to OAuth2 sign-in. |

## Validation

```powershell
.\scripts\New-StoreTrailers.ps1
.\scripts\Test-StoreListing.ps1
```
