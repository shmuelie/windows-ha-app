using Windows.Devices.Radios;

namespace HAWindows.Sensors;

public sealed class BluetoothStateSensor : ISensor
{
    public string UniqueId => "bluetooth_state";
    public string Name => "Bluetooth";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:bluetooth";
    public string? DeviceClass => "connectivity";
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            foreach (var radio in radios)
            {
                if (radio.Kind == RadioKind.Bluetooth)
                {
                    return radio.State == RadioState.On;
                }
            }
        }
        catch { }
        return false;
    }

    public async Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var radios = await Radio.GetRadiosAsync();
            foreach (var radio in radios)
            {
                if (radio.Kind == RadioKind.Bluetooth)
                {
                    return new Dictionary<string, object>
                    {
                        ["state"] = radio.State.ToString(),
                        ["name"] = radio.Name,
                    };
                }
            }
        }
        catch { }
        return null;
    }
}
