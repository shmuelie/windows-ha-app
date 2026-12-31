using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed record ServerListItemViewModel(
    string Id,
    string Name,
    string Url,
    bool IsActive)
{
    public string StatusLabel => IsActive ? "Active" : "";
    public bool CanSwitch => !IsActive;
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly SensorManager _sensorManager;
    private readonly LocationService _location;
    private readonly WebhookService _webhook;
    private readonly IAppNotificationService _notifications;
    private readonly IStartupTaskService _startupTask;
    private readonly IDialogService _dialogs;
    private readonly INavigationService _navigation;
    private readonly IAppInfoProvider _appInfo;
    private readonly IThemeService _themeService;
    private readonly AppLockService? _appLock;

    private bool _loading = true;
    private bool _updatingStartupToggle;

    public string AppVersionDisplay => $"{_appInfo.AppName} v{_appInfo.Version}";

    [ObservableProperty]
    public partial string ServerUrl { get; set; }

    [ObservableProperty]
    public partial string DeviceName { get; set; }

    [ObservableProperty]
    public partial string MaskedWebhookId { get; set; }

    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; }

    [ObservableProperty]
    public partial bool StartMinimized { get; set; }

    [ObservableProperty]
    public partial bool StartOnBoot { get; set; }

    [ObservableProperty]
    public partial bool IsStartOnBootEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStartupTaskStatus))]
    public partial string StartupTaskStatusMessage { get; set; }

    public bool HasStartupTaskStatus => !string.IsNullOrEmpty(StartupTaskStatusMessage);

    [ObservableProperty]
    public partial double SensorUpdateIntervalSeconds { get; set; }

    [ObservableProperty]
    public partial bool LocationTrackingEnabled { get; set; }

    public ObservableCollection<ServerListItemViewModel> Servers { get; } = new();

    [ObservableProperty]
    public partial bool PreferLocalOnEthernet { get; set; }

    [ObservableProperty]
    public partial string HomeWifiSsid { get; set; }

    [ObservableProperty]
    public partial bool NotificationsEnabled { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestNotificationStatus))]
    public partial string TestNotificationStatusMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool TestNotificationSucceeded { get; set; }

    public bool HasTestNotificationStatus => !string.IsNullOrEmpty(TestNotificationStatusMessage);

    [ObservableProperty]
    public partial bool TaskbarBadgeEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool RemoteCommandsEnabled { get; set; }

    [ObservableProperty]
    public partial bool PowerRemoteCommandsEnabled { get; set; }

    [ObservableProperty]
    public partial bool AppLaunchRemoteCommandsEnabled { get; set; }

    [ObservableProperty]
    public partial string AllowedRemoteLaunchAppsText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool DynamicLightingEnabled { get; set; }

    [ObservableProperty]
    public partial bool MediaPlaybackRemoteCommandsEnabled { get; set; }

    [ObservableProperty]
    public partial string AppTheme { get; set; }

    [ObservableProperty]
    public partial int PageZoomPercent { get; set; } = 100;

    [ObservableProperty]
    public partial bool LaunchInFullscreen { get; set; }

    [ObservableProperty]
    public partial bool KioskLockdownEnabled { get; set; }

    [ObservableProperty]
    public partial bool KeepScreenOn { get; set; }

    [ObservableProperty]
    public partial bool RememberLastPage { get; set; } = true;

    [ObservableProperty]
    public partial bool AutoRefreshOnResume { get; set; } = true;

    [ObservableProperty]
    public partial bool ConfirmExternalLinks { get; set; }

    [ObservableProperty]
    public partial string? ClientCertificateThumbprint { get; set; }

    [ObservableProperty]
    public partial bool AppLockEnabled { get; set; }

    [ObservableProperty]
    public partial int AppLockTimeoutMinutes { get; set; } = 5;

    [ObservableProperty]
    public partial string WindowsHelloStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool AssistHotkeyEnabled { get; set; } = true;

    [ObservableProperty]
    public partial string AssistHotkey { get; set; } = "Ctrl+Alt+A";

    [ObservableProperty]
    public partial bool AssistAutoPlayTts { get; set; } = true;

    public ObservableCollection<ClientCertificateSummary> AvailableClientCertificates { get; } = new();

    public SettingsViewModel(
        SettingsService settings,
        SensorManager sensorManager,
        LocationService location,
        WebhookService webhook,
        IAppNotificationService notifications,
        IStartupTaskService startupTask,
        IDialogService dialogs,
        INavigationService navigation,
        IAppInfoProvider appInfo,
        IThemeService themeService,
        AppLockService? appLock = null)
    {
        _settings = settings;
        _sensorManager = sensorManager;
        _location = location;
        _webhook = webhook;
        _notifications = notifications;
        _startupTask = startupTask;
        _dialogs = dialogs;
        _navigation = navigation;
        _appInfo = appInfo;
        _themeService = themeService;
        _appLock = appLock;

        ServerUrl = "Not connected";
        DeviceName = Environment.MachineName;
        MaskedWebhookId = "Not registered";
        StartupTaskStatusMessage = string.Empty;
        HomeWifiSsid = string.Empty;
        AppTheme = "System";
    }

    public async Task InitializeAsync()
    {
        _loading = true;
        try
        {
            var data = _settings.Data;
            ServerUrl = data.ServerUrl ?? "Not connected";
            DeviceName = data.DeviceName ?? Environment.MachineName;
            MaskedWebhookId = MaskSecret(data.WebhookId);

            MinimizeToTray = data.MinimizeToTray;
            StartMinimized = data.StartMinimized;
            SensorUpdateIntervalSeconds = data.SensorUpdateIntervalSeconds;
            LocationTrackingEnabled = data.LocationTrackingEnabled;
            var ssids = ServerUrlResolver.ParseSsids(data.HomeWifiSsid, data.HomeWifiSsids);
            HomeWifiSsid = ssids.Count > 0 ? string.Join(", ", ssids) : string.Empty;
            PreferLocalOnEthernet = data.PreferLocalOnEthernet;
            NotificationsEnabled = data.NotificationsEnabled;
            TaskbarBadgeEnabled = data.TaskbarBadgeEnabled;
            RemoteCommandsEnabled = data.RemoteCommandsEnabled;
            PowerRemoteCommandsEnabled = data.PowerRemoteCommandsEnabled;
            AppLaunchRemoteCommandsEnabled = data.AppLaunchRemoteCommandsEnabled;
            AllowedRemoteLaunchAppsText = string.Join(Environment.NewLine, data.AllowedRemoteLaunchApps ?? []);
            DynamicLightingEnabled = data.DynamicLightingEnabled;
            MediaPlaybackRemoteCommandsEnabled = data.MediaPlaybackRemoteCommandsEnabled;
            AppTheme = NormalizeTheme(data.AppTheme);
            PageZoomPercent = Math.Clamp(data.PageZoomPercent, 50, 200);
            LaunchInFullscreen = data.LaunchInFullscreen;
            KioskLockdownEnabled = data.KioskLockdownEnabled;
            KeepScreenOn = data.KeepScreenOn;
            RememberLastPage = data.RememberLastPage;
            AutoRefreshOnResume = data.AutoRefreshOnResume;
            ConfirmExternalLinks = data.ConfirmExternalLinks;
            ClientCertificateThumbprint = ClientCertificateService.NormalizeThumbprint(data.ClientCertificateThumbprint);
            AppLockEnabled = data.AppLockEnabled;
            AppLockTimeoutMinutes = Math.Clamp(data.AppLockTimeoutMinutes, 0, 60);
            AssistHotkeyEnabled = data.AssistHotkeyEnabled;
            AssistHotkey = string.IsNullOrWhiteSpace(data.AssistHotkey) ? "Ctrl+Alt+A" : data.AssistHotkey;
            AssistAutoPlayTts = data.AssistAutoPlayTts;
            RefreshClientCertificates();
            RefreshServerList();
        }
        finally
        {
            _loading = false;
        }

        await RefreshWindowsHelloStatusAsync();

        await LoadStartupTaskStateAsync();
    }

    public void RefreshServerList()
    {
        Servers.Clear();
        foreach (var server in _settings.Data.Servers)
        {
            Servers.Add(new ServerListItemViewModel(
                Id: server.Id,
                Name: server.Name,
                Url: server.ServerUrl ?? server.RemoteUiUrl ?? "Not configured",
                IsActive: string.Equals(server.Id, _settings.Data.ActiveServerId, StringComparison.Ordinal)));
        }
    }

    public static string MaskSecret(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "Not registered";
        if (value.Length <= 4) return "••••";
        return $"••••••{value[^4..]}";
    }

    public static string NormalizeTheme(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "homeassistant" => "HomeAssistant",
            "light" => "Light",
            "dark" => "Dark",
            _ => "System",
        };

    private async Task LoadStartupTaskStateAsync()
    {
        _updatingStartupToggle = true;
        try
        {
            var state = await _startupTask.GetStateAsync();
            ApplyStartupTaskState(state);
        }
        catch
        {
            ApplyStartupTaskState(AppStartupTaskState.Unavailable);
        }
        finally
        {
            _updatingStartupToggle = false;
        }
    }

    private void ApplyStartupTaskState(AppStartupTaskState state)
    {
        switch (state)
        {
            case AppStartupTaskState.Enabled:
                StartOnBoot = true;
                IsStartOnBootEnabled = true;
                StartupTaskStatusMessage = string.Empty;
                break;
            case AppStartupTaskState.EnabledByPolicy:
                StartOnBoot = true;
                IsStartOnBootEnabled = false;
                StartupTaskStatusMessage = "Managed by your organization's policy.";
                break;
            case AppStartupTaskState.Disabled:
                StartOnBoot = false;
                IsStartOnBootEnabled = true;
                StartupTaskStatusMessage = string.Empty;
                break;
            case AppStartupTaskState.DisabledByUser:
                StartOnBoot = false;
                IsStartOnBootEnabled = false;
                StartupTaskStatusMessage = "Disabled in Windows Settings (Startup Apps) or Task Manager. Re-enable it there to launch on startup.";
                break;
            case AppStartupTaskState.DisabledByPolicy:
                StartOnBoot = false;
                IsStartOnBootEnabled = false;
                StartupTaskStatusMessage = "Disabled by your organization's policy.";
                break;
            default:
                StartOnBoot = false;
                IsStartOnBootEnabled = false;
                StartupTaskStatusMessage = "Startup launch is only available when installed as an MSIX package.";
                break;
        }
    }

    public async Task SetStartOnBootAsync(bool enabled)
    {
        if (_loading || _updatingStartupToggle) return;

        _updatingStartupToggle = true;
        try
        {
            var state = await _startupTask.SetEnabledAsync(enabled);
            ApplyStartupTaskState(state);
        }
        catch
        {
            StartOnBoot = !enabled;
        }
        finally
        {
            _updatingStartupToggle = false;
        }
    }

    public async Task SetMinimizeToTrayAsync(bool enabled)
    {
        if (_loading) return;
        MinimizeToTray = enabled;
        _settings.Data.MinimizeToTray = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetStartMinimizedAsync(bool enabled)
    {
        if (_loading) return;
        StartMinimized = enabled;
        _settings.Data.StartMinimized = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetSensorUpdateIntervalAsync(double newValue)
    {
        if (_loading || double.IsNaN(newValue)) return;
        var clamped = Math.Clamp((int)Math.Round(newValue), 15, 3600);
        SensorUpdateIntervalSeconds = clamped;
        _settings.Data.SensorUpdateIntervalSeconds = clamped;
        await _settings.SaveAsync();

        _sensorManager.StopPeriodicUpdates();
        _sensorManager.StartPeriodicUpdates();
    }

    public async Task SetLocationTrackingAsync(bool enabled)
    {
        if (_loading) return;
        LocationTrackingEnabled = enabled;
        _settings.Data.LocationTrackingEnabled = enabled;
        await _settings.SaveAsync();

        if (enabled)
        {
            var started = await _location.StartTrackingAsync();
            if (!started)
            {
                _loading = true;
                try { LocationTrackingEnabled = false; }
                finally { _loading = false; }

                _settings.Data.LocationTrackingEnabled = false;
                await _settings.SaveAsync();

                await _dialogs.ShowMessageAsync(
                    "Location Access Denied",
                    "Please enable location access in Windows Settings to use location tracking.");
            }
        }
        else
        {
            _location.StopTracking();
        }
    }

    public async Task SaveHomeWifiSsidAsync(string? rawSsid)
    {
        if (_loading) return;
        var parsed = ServerUrlResolver.ParseSsids(rawSsid).ToList();
        var formatted = parsed.Count > 0 ? string.Join(", ", parsed) : null;
        HomeWifiSsid = formatted ?? string.Empty;

        _settings.Data.HomeWifiSsid = formatted;
        _settings.Data.HomeWifiSsids = parsed;
        _webhook.Reset();
        await _settings.SaveAsync();
    }

    public async Task SetPreferLocalOnEthernetAsync(bool enabled)
    {
        if (_loading) return;
        PreferLocalOnEthernet = enabled;
        _settings.Data.PreferLocalOnEthernet = enabled;
        _webhook.Reset();
        await _settings.SaveAsync();
    }

    [RelayCommand]
    private void AddServer()
    {
        _navigation.NavigateToAddServer();
    }

    public async Task SwitchServerAsync(string serverId)
    {
        if (string.IsNullOrEmpty(serverId) ||
            string.Equals(serverId, _settings.Data.ActiveServerId, StringComparison.Ordinal))
        {
            return;
        }

        await _navigation.SwitchServerAsync(serverId);
        await InitializeAsync();
    }

    public async Task RemoveServerAsync(string serverId)
    {
        var server = _settings.Data.Servers.FirstOrDefault(s => s.Id == serverId);
        if (server == null) return;

        var confirmed = await _dialogs.ConfirmAsync(
            "Remove Server?",
            $"Remove '{server.Name}' ({server.ServerUrl}) from HA Windows?",
            "Remove",
            "Cancel");
        if (!confirmed) return;

        await _navigation.RemoveServerAsync(serverId);
        await InitializeAsync();
    }

    public async Task SetNotificationsEnabledAsync(bool enabled)
    {
        if (_loading) return;
        NotificationsEnabled = enabled;
        _settings.Data.NotificationsEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetTaskbarBadgeEnabledAsync(bool enabled)
    {
        if (_loading) return;
        TaskbarBadgeEnabled = enabled;
        _settings.Data.TaskbarBadgeEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetRemoteCommandsEnabledAsync(bool enabled)
    {
        if (_loading) return;
        RemoteCommandsEnabled = enabled;
        _settings.Data.RemoteCommandsEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetPowerRemoteCommandsEnabledAsync(bool enabled)
    {
        if (_loading) return;
        PowerRemoteCommandsEnabled = enabled;
        _settings.Data.PowerRemoteCommandsEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetAppLaunchRemoteCommandsEnabledAsync(bool enabled)
    {
        if (_loading) return;
        AppLaunchRemoteCommandsEnabled = enabled;
        _settings.Data.AppLaunchRemoteCommandsEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SaveAllowedRemoteLaunchAppsAsync(string? rawEntries)
    {
        if (_loading) return;
        var entries = RemoteCommandPolicy.ParseAllowlistEntries(rawEntries);
        AllowedRemoteLaunchAppsText = string.Join(Environment.NewLine, entries);
        _settings.Data.AllowedRemoteLaunchApps = entries;
        await _settings.SaveAsync();
    }

    public async Task SetDynamicLightingEnabledAsync(bool enabled)
    {
        if (_loading) return;
        DynamicLightingEnabled = enabled;
        _settings.Data.DynamicLightingEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetMediaPlaybackRemoteCommandsEnabledAsync(bool enabled)
    {
        if (_loading) return;
        MediaPlaybackRemoteCommandsEnabled = enabled;
        _settings.Data.MediaPlaybackRemoteCommandsEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetPageZoomPercentAsync(double value)
    {
        if (_loading || double.IsNaN(value)) return;
        var clamped = Math.Clamp((int)Math.Round(value), 50, 200);
        PageZoomPercent = clamped;
        _settings.Data.PageZoomPercent = clamped;
        await _settings.SaveAsync();
    }

    public async Task SetLaunchInFullscreenAsync(bool enabled)
    {
        if (_loading) return;
        LaunchInFullscreen = enabled;
        _settings.Data.LaunchInFullscreen = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetKioskLockdownEnabledAsync(bool enabled)
    {
        if (_loading) return;
        KioskLockdownEnabled = enabled;
        _settings.Data.KioskLockdownEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetKeepScreenOnAsync(bool enabled)
    {
        if (_loading) return;
        KeepScreenOn = enabled;
        _settings.Data.KeepScreenOn = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetRememberLastPageAsync(bool enabled)
    {
        if (_loading) return;
        RememberLastPage = enabled;
        _settings.Data.RememberLastPage = enabled;
        if (!enabled)
            _settings.Data.LastVisitedPath = null;
        await _settings.SaveAsync();
    }

    public async Task SetAutoRefreshOnResumeAsync(bool enabled)
    {
        if (_loading) return;
        AutoRefreshOnResume = enabled;
        _settings.Data.AutoRefreshOnResume = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetConfirmExternalLinksAsync(bool enabled)
    {
        if (_loading) return;
        ConfirmExternalLinks = enabled;
        _settings.Data.ConfirmExternalLinks = enabled;
        await _settings.SaveAsync();
    }

    public void RefreshClientCertificates()
    {
        AvailableClientCertificates.Clear();
        AvailableClientCertificates.Add(new ClientCertificateSummary("", "None (do not send a client certificate)", "", DateTimeOffset.MaxValue));
        foreach (var cert in ClientCertificateService.ListAvailableClientCertificates())
        {
            AvailableClientCertificates.Add(cert);
        }
    }

    public async Task SetClientCertificateThumbprintAsync(string? thumbprint)
    {
        if (_loading) return;
        var normalized = ClientCertificateService.NormalizeThumbprint(thumbprint);
        ClientCertificateThumbprint = normalized;
        _settings.Data.ClientCertificateThumbprint = normalized;
        await _settings.SaveAsync();
    }

    public async Task RefreshWindowsHelloStatusAsync()
    {
        if (_appLock == null)
        {
            WindowsHelloStatus = "Available on Windows 11 with Windows Hello configured";
            return;
        }

        var availability = await _appLock.CheckAvailabilityAsync();
        WindowsHelloStatus = availability switch
        {
            AppLockAvailability.Available => "Windows Hello is ready",
            AppLockAvailability.NotConfiguredForUser => "Windows Hello is not configured for your Windows account",
            AppLockAvailability.DeviceNotPresent => "No Windows Hello authentication device detected",
            AppLockAvailability.DisabledByPolicy => "Windows Hello is disabled by system policy",
            _ => "Windows Hello status unavailable",
        };
    }

    public async Task<bool> SetAppLockEnabledAsync(bool enabled)
    {
        if (_loading) return AppLockEnabled;

        if (_appLock != null)
        {
            if (enabled)
            {
                var avail = await _appLock.CheckAvailabilityAsync();
                if (avail != AppLockAvailability.Available)
                {
                    await _dialogs.ShowMessageAsync(
                        "Windows Hello Unavailable",
                        "Configure a Windows Hello PIN, fingerprint, or face sign-in in Windows Settings before enabling App Lock.");
                    AppLockEnabled = false;
                    return false;
                }
            }

            var prompt = enabled
                ? "Verify your identity to enable HA Windows App Lock"
                : "Verify your identity to disable HA Windows App Lock";
            var verified = await _appLock.RequestVerificationForSettingChangeAsync(prompt);
            if (!verified)
            {
                AppLockEnabled = _settings.Data.AppLockEnabled;
                return AppLockEnabled;
            }
        }

        AppLockEnabled = enabled;
        _settings.Data.AppLockEnabled = enabled;
        await _settings.SaveAsync();
        return AppLockEnabled;
    }

    public async Task SetAppLockTimeoutMinutesAsync(int minutes)
    {
        if (_loading) return;
        var clamped = Math.Clamp(minutes, 0, 60);
        AppLockTimeoutMinutes = clamped;
        _settings.Data.AppLockTimeoutMinutes = clamped;
        await _settings.SaveAsync();
    }

    public void LockAppNow()
    {
        _appLock?.LockNow();
    }

    public async Task SetAssistHotkeyEnabledAsync(bool enabled)
    {
        if (_loading) return;
        AssistHotkeyEnabled = enabled;
        _settings.Data.AssistHotkeyEnabled = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetAssistHotkeyAsync(string hotkey)
    {
        if (_loading || !Helpers.HotkeyParser.TryParse(hotkey, out var parsed)) return;
        AssistHotkey = parsed.CanonicalDisplay;
        _settings.Data.AssistHotkey = parsed.CanonicalDisplay;
        await _settings.SaveAsync();
    }

    public async Task SetAssistAutoPlayTtsAsync(bool enabled)
    {
        if (_loading) return;
        AssistAutoPlayTts = enabled;
        _settings.Data.AssistAutoPlayTts = enabled;
        await _settings.SaveAsync();
    }

    public async Task SetAppThemeAsync(string theme)
    {
        if (_loading) return;
        var normalized = NormalizeTheme(theme);
        if (string.Equals(AppTheme, normalized, StringComparison.Ordinal) &&
            string.Equals(_settings.Data.AppTheme, normalized, StringComparison.Ordinal))
        {
            return;
        }

        AppTheme = normalized;
        _settings.Data.AppTheme = normalized;
        _themeService.ApplyTheme(normalized);
        await _settings.SaveAsync();
    }

    [RelayCommand]
    private void SendTestNotification()
    {
        var result = _notifications.ShowSimpleNotification(
            "HA Windows",
            "Test notification from Home Assistant Windows companion app!");

        TestNotificationSucceeded = result.Succeeded;
        if (result.Succeeded)
        {
            TestNotificationStatusMessage = NotificationsEnabled
                ? "Test notification sent to Windows."
                : "Test notification sent to Windows. Note: Push notifications from Home Assistant are currently turned off above.";
        }
        else
        {
            var reason = string.IsNullOrWhiteSpace(result.ErrorMessage)
                ? "Windows notifications are unavailable. Check hawindows.log for details."
                : result.ErrorMessage;
            TestNotificationStatusMessage = $"Could not send test notification: {reason}";
        }
    }

    [RelayCommand]
    private async Task SendLocationNowAsync()
    {
        string title;
        string message;
        try
        {
            var sent = await _location.SendSingleLocationAsync();
            if (sent)
            {
                title = "Location Sent";
                message = "Your current location has been sent to Home Assistant.";
            }
            else
            {
                title = "Location Unavailable";
                message = "Could not send location. Check Windows location permissions and server registration.";
            }
        }
        catch (Exception ex)
        {
            title = "Location Error";
            message = $"Failed to send location: {ex.Message}";
        }

        var delivered = _notifications.ShowSimpleNotification(title, message);
        if (!delivered.Succeeded)
        {
            await _dialogs.ShowMessageAsync(title, message);
        }
    }

    [RelayCommand]
    private void ManageSensors()
    {
        _navigation.NavigateToSensors();
    }

    [RelayCommand]
    private void OpenTroubleshooting()
    {
        _navigation.NavigateToTroubleshooting();
    }

    [RelayCommand]
    private async Task DisconnectAsync()
    {
        var confirmed = await _dialogs.ConfirmAsync(
            "Disconnect?",
            "This will remove all connection data and reset the app. You will need to set up the connection again.",
            "Disconnect",
            "Cancel");

        if (confirmed)
        {
            await _navigation.DisconnectAsync();
        }
    }
}
