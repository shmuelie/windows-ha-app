using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace HAWindows.Sensors;

public sealed class ConnectedBluetoothDevicesSensor : ISensor
{
    public string UniqueId => "bluetooth_connected_devices";
    public string Name => "Connected Bluetooth Devices";
    public string SensorType => "sensor";
    public string? Icon => "mdi:bluetooth-connect";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        var names = await GetConnectedDeviceNamesAsync();
        return names.Count;
    }

    public async Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var names = await GetConnectedDeviceNamesAsync();
        return new Dictionary<string, object>
        {
            ["connected_devices"] = names.Count > 0 ? string.Join(", ", names) : "none",
            ["count"] = names.Count,
        };
    }

    private static async Task<List<string>> GetConnectedDeviceNamesAsync()
    {
        var names = new List<string>();
        try
        {
            var selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected);
            var devices = await DeviceInformation.FindAllAsync(selector);
            foreach (var device in devices)
            {
                if (!string.IsNullOrWhiteSpace(device.Name))
                    names.Add(device.Name);
            }
        }
        catch { }
        return names;
    }
}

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
