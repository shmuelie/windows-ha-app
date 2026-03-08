# HA Windows

A native Home Assistant companion app for Windows, built with WinUI 3, .NET 10, and packaged as MSIX.

## Features

**Dashboard**: Full Home Assistant web frontend via WebView2 with native authentication.

**Device Sensors**: Reports Windows device data to your HA instance:
- Battery level & charging state
- Network type, WiFi SSID, signal strength
- CPU usage, memory usage & available
- Storage free space & usage percentage
- Display count & primary resolution
- Bluetooth state
- Audio output device & volume

**Push Notifications**: Real-time notifications via WebSocket with:
- Actionable notification buttons
- Image attachments
- Notification grouping
- Action event feedback to HA automations

**Location Tracking**: GPS-based device tracking using Windows Geolocation API.

**System Tray**: Minimize to tray, context menu quick actions, runs in background.

**Auto-Start**: Optional Windows startup task integration.

**Deep Linking**: `hawindows://` protocol handler support.

## Requirements

- Windows 10 19041+ or Windows 11
- .NET 10 Runtime
- Windows App SDK 1.7+
- WebView2 Runtime (included with modern Windows)

## Building

```powershell
# Using Visual Studio MSBuild (recommended for MSIX)
msbuild src\HAWindows\HAWindows.csproj -p:Platform=x64 -p:Configuration=Release -restore

# Or using dotnet CLI (requires VS build tools)
dotnet build src\HAWindows\HAWindows.csproj -p:Platform=x64
```

## Architecture

- **UI**: WinUI 3 (Windows App SDK) with NavigationView
- **Dashboard**: WebView2 embedding the HA frontend with external auth injection
- **API**: OAuth2 authentication, `mobile_app` device registration, webhook sensor data push
- **Sensors**: Modular sensor system with `ISensor` interface
- **Notifications**: WebSocket push notification channel → Windows toast notifications
- **Tray**: H.NotifyIcon.WinUI for system tray integration
- **MVVM**: CommunityToolkit.Mvvm for data binding

## Project Structure

```
src/HAWindows/
├── App.xaml(.cs)           # App lifecycle, service initialization
├── MainWindow.xaml(.cs)    # Main window, navigation, system tray
├── Models/                 # Data models (settings, API types)
├── Services/               # Business logic (auth, API, sensors, notifications)
├── Sensors/                # Individual sensor implementations
└── Views/                  # UI pages (setup, dashboard, settings, sensors)
```

## License

MIT
