using System.Text.Json.Serialization;

namespace HAWindows.Models;

/// <summary>
/// Persisted profile for a single Home Assistant server connection.
/// </summary>
public sealed class ServerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Home Assistant";
    public string? ServerUrl { get; set; }
    public string? RemoteUiUrl { get; set; }
    public string? CloudhookUrl { get; set; }
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public string? WebhookId { get; set; }
    public string? WebhookSecret { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }
    public List<string> HomeWifiSsids { get; set; } = new();
    public bool PreferLocalOnEthernet { get; set; } = true;
    public string? ClientCertificateThumbprint { get; set; }

    public ServerProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        ServerUrl = ServerUrl,
        RemoteUiUrl = RemoteUiUrl,
        CloudhookUrl = CloudhookUrl,
        AccessToken = AccessToken,
        RefreshToken = RefreshToken,
        WebhookId = WebhookId,
        WebhookSecret = WebhookSecret,
        DeviceId = DeviceId,
        DeviceName = DeviceName,
        HomeWifiSsids = [.. HomeWifiSsids],
        PreferLocalOnEthernet = PreferLocalOnEthernet,
        ClientCertificateThumbprint = ClientCertificateThumbprint,
    };
}

/// <summary>
/// Persistent application settings stored locally.
/// </summary>
public sealed class AppSettings
{
    public string? ActiveServerId { get; set; }
    public List<ServerProfile> Servers { get; set; } = new();

    public string? ServerUrl { get; set; }
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public string? WebhookId { get; set; }
    public string? WebhookSecret { get; set; }
    public string? CloudhookUrl { get; set; }
    public string? RemoteUiUrl { get; set; }
    public string? DeviceId { get; set; }
    public string? DeviceName { get; set; }

    // Feature flags
    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    public bool LocationTrackingEnabled { get; set; }
    public int SensorUpdateIntervalSeconds { get; set; } = 60;
    public int UserIdleThresholdSeconds { get; set; } = 300;
    public bool NotificationsEnabled { get; set; } = true;
    public bool TaskbarBadgeEnabled { get; set; } = true;
    public bool RemoteCommandsEnabled { get; set; } = true;
    public bool PowerRemoteCommandsEnabled { get; set; }
    public bool AppLaunchRemoteCommandsEnabled { get; set; }
    public List<string> AllowedRemoteLaunchApps { get; set; } = new();
    public bool DynamicLightingEnabled { get; set; }
    public bool MediaPlaybackRemoteCommandsEnabled { get; set; }
    public string AppTheme { get; set; } = "System";

    // Dashboard & Display settings (#77, #100)
    public int PageZoomPercent { get; set; } = 100;
    public bool LaunchInFullscreen { get; set; }
    public bool KioskLockdownEnabled { get; set; }
    public bool KeepScreenOn { get; set; }
    public bool RememberLastPage { get; set; } = true;
    public string? LastVisitedPath { get; set; }
    public bool AutoRefreshOnResume { get; set; } = true;
    public bool ConfirmExternalLinks { get; set; }

    // Security & TLS settings (#80)
    public string? ClientCertificateThumbprint { get; set; }
    public bool AppLockEnabled { get; set; }
    public int AppLockTimeoutMinutes { get; set; } = 5;

    // Assist settings (#76)
    public bool AssistHotkeyEnabled { get; set; } = true;
    public string AssistHotkey { get; set; } = "Ctrl+Alt+A";
    public bool AssistAutoPlayTts { get; set; } = true;
    public string? AssistPreferredPipelineId { get; set; }

    // Quick Entity Controls (#78)
    public List<QuickActionItem> QuickActions { get; set; } = new();

    // Persisted window bounds (screen pixels)
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }
    public int? WindowWidth { get; set; }
    public int? WindowHeight { get; set; }

    // Sensor enable/disable map
    public Dictionary<string, bool> EnabledSensors { get; set; } = CreateDefaultEnabledSensors();

    public static Dictionary<string, bool> CreateDefaultEnabledSensors(IEnumerable<string> sensorIds)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var id in sensorIds)
        {
            if (!string.IsNullOrWhiteSpace(id))
                map[id] = true;
        }
        return map;
    }

    public static Dictionary<string, bool> CreateDefaultEnabledSensors() => new()
    {
        ["battery_level"] = true,
        ["battery_state"] = true,
        ["network_type"] = true,
        ["wifi_ssid"] = true,
        ["wifi_signal"] = true,
        ["memory_usage"] = true,
        ["memory_available"] = true,
        ["cpu_usage"] = true,
        ["storage_free"] = true,
        ["storage_used_percent"] = true,
        ["display_count"] = true,
        ["primary_display_resolution"] = true,
        ["display_brightness"] = true,
        ["night_light"] = true,
        ["display_hdr"] = true,
        ["dynamic_lighting_devices"] = true,
        ["bluetooth_state"] = true,
        ["bluetooth_connected_devices"] = true,
        ["audio_output"] = true,
        ["audio_input"] = true,
        ["audio_volume"] = true,
        ["audio_muted"] = true,
        ["media_session"] = true,
        ["active_window"] = true,
        ["screen_state"] = true,
        ["user_active"] = true,
        ["human_presence"] = true,
        ["ambient_light"] = true,
        ["focus_assist"] = true,
        ["power_source"] = true,
        ["power_plan"] = true,
        ["energy_saver"] = true,
        ["pending_reboot"] = true,
        ["uptime"] = true,
        ["process_count"] = true,
        ["current_user"] = true,
        ["app_version"] = true,
        ["microphone_in_use"] = true,
        ["camera_in_use"] = true,
        ["system_theme"] = true,
    };

    // Home WiFi SSIDs (legacy single SSID kept for backwards compatibility and DSC v3)
    public string? HomeWifiSsid { get; set; }
    public List<string> HomeWifiSsids { get; set; } = new();
    public bool PreferLocalOnEthernet { get; set; } = true;
}
