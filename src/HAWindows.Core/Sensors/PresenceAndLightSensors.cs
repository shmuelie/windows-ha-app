using Windows.Devices.Sensors;
using Windows.Foundation.Metadata;

namespace HAWindows.Sensors;

public sealed record HumanPresenceSnapshot(
    bool IsPresent,
    string PresenceState,
    string? Engagement = null,
    uint? DistanceMm = null,
    string? OnlookerPresence = null);

public sealed class HumanPresenceDeviceSensor : ISensor
{
    private readonly Func<bool> _availabilityProbe;
    private readonly Func<HumanPresenceSnapshot?> _readingProbe;

    public HumanPresenceDeviceSensor() : this(CheckAvailable, ProbeReading) { }

    internal HumanPresenceDeviceSensor(
        Func<bool> availabilityProbe,
        Func<HumanPresenceSnapshot?> readingProbe)
    {
        _availabilityProbe = availabilityProbe;
        _readingProbe = readingProbe;
    }

    public string UniqueId => "human_presence";
    public string Name => "Human Presence";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:account-eye";
    public string? DeviceClass => "occupancy";
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice()
    {
        try { return _availabilityProbe(); }
        catch { return false; }
    }

    public Task<object?> GetStateAsync()
    {
        try
        {
            var reading = _readingProbe();
            return Task.FromResult<object?>(reading?.IsPresent);
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var reading = _readingProbe();
            if (reading == null)
                return Task.FromResult<Dictionary<string, object>?>(null);

            var attrs = new Dictionary<string, object>
            {
                ["presence"] = reading.PresenceState,
            };

            if (!string.IsNullOrWhiteSpace(reading.Engagement))
                attrs["engagement"] = reading.Engagement;
            if (reading.DistanceMm is uint distance)
                attrs["distance_mm"] = distance;
            if (!string.IsNullOrWhiteSpace(reading.OnlookerPresence))
                attrs["onlooker_presence"] = reading.OnlookerPresence;

            return Task.FromResult<Dictionary<string, object>?>(attrs);
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }

    internal static string MapPresence(HumanPresence presence) => presence switch
    {
        HumanPresence.Present => "present",
        HumanPresence.NotPresent => "not_present",
        _ => "unknown",
    };

    internal static string MapEngagement(HumanEngagement engagement) => engagement switch
    {
        HumanEngagement.Engaged => "engaged",
        HumanEngagement.Unengaged => "unengaged",
        _ => "unknown",
    };

    internal static bool IsApiSupported()
    {
        try
        {
            return ApiInformation.IsTypePresent("Windows.Devices.Sensors.HumanPresenceSensor");
        }
        catch
        {
            return false;
        }
    }

    private static bool CheckAvailable()
    {
        if (!IsApiSupported()) return false;
        return HumanPresenceSensor.GetDefault() != null;
    }

    private static HumanPresenceSnapshot? ProbeReading()
    {
        if (!IsApiSupported()) return null;
        var sensor = HumanPresenceSensor.GetDefault();
        if (sensor == null) return null;

        var reading = sensor.GetCurrentReading();
        if (reading == null) return null;

        return new HumanPresenceSnapshot(
            IsPresent: reading.Presence == HumanPresence.Present,
            PresenceState: MapPresence(reading.Presence),
            Engagement: MapEngagement(reading.Engagement),
            DistanceMm: reading.DistanceInMillimeters,
            OnlookerPresence: MapPresence(reading.OnlookerPresence));
    }
}

public sealed class AmbientLightSensor : ISensor
{
    private readonly Func<bool> _availabilityProbe;
    private readonly Func<float?> _luxProbe;

    public AmbientLightSensor() : this(CheckAvailable, ProbeLux) { }

    internal AmbientLightSensor(Func<bool> availabilityProbe, Func<float?> luxProbe)
    {
        _availabilityProbe = availabilityProbe;
        _luxProbe = luxProbe;
    }

    public string UniqueId => "ambient_light";
    public string Name => "Ambient Light";
    public string SensorType => "sensor";
    public string? Icon => "mdi:brightness-6";
    public string? DeviceClass => "illuminance";
    public string? UnitOfMeasurement => "lx";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice()
    {
        try { return _availabilityProbe(); }
        catch { return false; }
    }

    public Task<object?> GetStateAsync()
    {
        try
        {
            var lux = _luxProbe();
            if (lux is float value && !float.IsNaN(value) && !float.IsInfinity(value))
            {
                return Task.FromResult<object?>(Math.Round(Math.Max(0, value), 1));
            }
            return Task.FromResult<object?>(null);
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    private static bool CheckAvailable() => LightSensor.GetDefault() != null;

    private static float? ProbeLux()
    {
        var sensor = LightSensor.GetDefault();
        var reading = sensor?.GetCurrentReading();
        return reading?.IlluminanceInLux;
    }
}
