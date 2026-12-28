using HAWindows.Services;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;

namespace HAWindows.Sensors;

public sealed class DynamicLightingSensor : ISensor
{
    private readonly Func<Task<IReadOnlyList<string>>> _probe;

    public DynamicLightingSensor() : this(ProbeDeviceNamesAsync) { }

    internal DynamicLightingSensor(Func<Task<IReadOnlyList<string>>> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "dynamic_lighting_devices";
    public string Name => "Dynamic Lighting Devices";
    public string SensorType => "sensor";
    public string? Icon => "mdi:led-strip-variant";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice() => DynamicLightingService.IsApiSupported();

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var names = await _probe();
            return names.Count;
        }
        catch
        {
            return 0;
        }
    }

    public async Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var names = await _probe();
            return new Dictionary<string, object>
            {
                ["devices"] = names.Count > 0 ? string.Join(", ", names) : "none",
                ["api_supported"] = DynamicLightingService.IsApiSupported(),
            };
        }
        catch
        {
            return null;
        }
    }

    private static async Task<IReadOnlyList<string>> ProbeDeviceNamesAsync()
    {
        if (!DynamicLightingService.IsApiSupported())
            return [];

        var devices = await DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector());
        return devices
            .Select(d => string.IsNullOrWhiteSpace(d.Name) ? d.Id : d.Name)
            .ToList();
    }
}
