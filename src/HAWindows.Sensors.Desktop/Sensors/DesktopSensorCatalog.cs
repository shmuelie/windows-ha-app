using HAWindows.Models;
using HAWindows.Services;

namespace HAWindows.Sensors;

/// <summary>
/// Catalog of full-trust Win32 / Registry / COM / PerformanceCounter desktop sensors.
/// </summary>
public static class DesktopSensorCatalog
{
    public static IReadOnlyList<ISensor> CreateDesktopSensors(Func<int>? getIdleThresholdSeconds = null) =>
    [
        new MemoryUsageSensor(),
        new MemoryAvailableSensor(),
        new CpuUsageSensor(),
        new DisplayCountSensor(),
        new PrimaryDisplayResolutionSensor(),
        new DisplayBrightnessSensor(),
        new NightLightSensor(),
        new DisplayHdrSensor(),
        new AudioVolumeSensor(),
        new AudioMutedSensor(),
        new ActiveWindowSensor(),
        new ScreenStateSensor(),
        new UserActiveSensor(getIdleThresholdSeconds),
        new FocusAssistSensor(),
        new PowerPlanSensor(),
        new PendingRebootSensor(),
        new ProcessCountSensor(),
        new CurrentUserSensor(),
        new MicrophoneInUseSensor(),
        new CameraInUseSensor(),
        new SystemThemeSensor(),
    ];

    /// <summary>
    /// Creates the complete 40-sensor catalog for the full-trust WinUI 3 desktop head.
    /// </summary>
    public static IReadOnlyList<ISensor> CreateAllSensors(
        IAppInfoProvider? appInfo = null,
        Func<int>? getIdleThresholdSeconds = null,
        IStorageSpaceProbe? storageProbe = null) =>
    [
        .. CoreSensorCatalog.CreateSensors(appInfo, storageProbe),
        .. CreateDesktopSensors(getIdleThresholdSeconds),
    ];

    public static IReadOnlyList<string> DesktopSensorIds { get; } =
    [
        "memory_usage",
        "memory_available",
        "cpu_usage",
        "display_count",
        "primary_display_resolution",
        "display_brightness",
        "night_light",
        "display_hdr",
        "audio_volume",
        "audio_muted",
        "active_window",
        "screen_state",
        "user_active",
        "focus_assist",
        "power_plan",
        "pending_reboot",
        "process_count",
        "current_user",
        "microphone_in_use",
        "camera_in_use",
        "system_theme",
    ];

    public static IReadOnlyList<string> AllSensorIds { get; } =
        [.. CoreSensorCatalog.SensorIds, .. DesktopSensorIds];

    public static Dictionary<string, bool> CreateDefaultEnabledSensors() =>
        AppSettings.CreateDefaultEnabledSensors(AllSensorIds);
}
