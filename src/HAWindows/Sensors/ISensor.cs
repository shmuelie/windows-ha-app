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
