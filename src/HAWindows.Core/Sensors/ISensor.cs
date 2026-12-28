using HAWindows.Models;

namespace HAWindows.Sensors;

/// <summary>
/// Interface for all device sensors that report data to Home Assistant.
/// </summary>
public interface ISensor
{
    /// <summary>Unique identifier for this sensor (used as unique_id in HA).</summary>
    string UniqueId { get; }

    /// <summary>Display name shown in HA.</summary>
    string Name { get; }

    /// <summary>"sensor" or "binary_sensor".</summary>
    string SensorType { get; }

    /// <summary>MDI icon (e.g., "mdi:battery").</summary>
    string? Icon { get; }

    /// <summary>Device class for HA.</summary>
    string? DeviceClass { get; }

    /// <summary>Unit of measurement.</summary>
    string? UnitOfMeasurement { get; }

    /// <summary>State class for HA (measurement, total, total_increasing).</summary>
    string? StateClass { get; }

    /// <summary>Entity category (diagnostic, config, or null).</summary>
    string? EntityCategory { get; }

    /// <summary>Logical UI grouping category for Sensors settings.</summary>
    string Category => SensorCategories.FromUniqueId(UniqueId);

    /// <summary>Whether the underlying hardware/capability is present on this device.</summary>
    bool IsAvailableOnDevice() => true;

    /// <summary>Reads the current sensor state (null indicates unknown for numeric sensors).</summary>
    Task<object?> GetStateAsync();

    /// <summary>Gets additional attributes for the sensor.</summary>
    Task<Dictionary<string, object>?> GetAttributesAsync();

    /// <summary>Creates the registration payload for this sensor.</summary>
    async Task<SensorRegistration> GetRegistrationAsync()
    {
        return new SensorRegistration
        {
            UniqueId = UniqueId,
            Name = Name,
            Type = SensorType,
            State = await GetStateAsync(),
            Icon = Icon,
            DeviceClass = DeviceClass,
            UnitOfMeasurement = UnitOfMeasurement,
            StateClass = StateClass,
            EntityCategory = EntityCategory,
            Attributes = await GetAttributesAsync(),
        };
    }

    /// <summary>Creates the update payload for this sensor.</summary>
    async Task<SensorUpdate> GetUpdateAsync()
    {
        return new SensorUpdate
        {
            UniqueId = UniqueId,
            Type = SensorType,
            State = await GetStateAsync(),
            Icon = Icon,
            Attributes = await GetAttributesAsync(),
        };
    }
}

public static class SensorCategories
{
    public const string BatteryAndPower = "Battery & Power";
    public const string Network = "Network";
    public const string Hardware = "Hardware & Performance";
    public const string DisplayAndAudio = "Display & Audio";
    public const string PrivacyAndActivity = "Privacy & Activity";
    public const string System = "System";

    public static string FromUniqueId(string uniqueId) => uniqueId switch
    {
        "battery_level" or "battery_state" or "power_source" or "power_plan" or "energy_saver" => BatteryAndPower,
        "network_type" or "wifi_ssid" or "wifi_signal" or "bluetooth_state" or "bluetooth_connected_devices" => Network,
        "cpu_usage" or "memory_usage" or "memory_available" or "storage_free" or "storage_used_percent" => Hardware,
        "display_count" or "primary_display_resolution" or "display_brightness" or "night_light" or "display_hdr" or "dynamic_lighting_devices" or "audio_output" or "audio_input" or "audio_volume" or "audio_muted" or "media_session" or "ambient_light" => DisplayAndAudio,
        "active_window" or "screen_state" or "user_active" or "human_presence" or "focus_assist" or "microphone_in_use" or "camera_in_use" => PrivacyAndActivity,
        _ => System,
    };
}
