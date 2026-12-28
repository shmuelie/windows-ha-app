using Windows.Devices.Enumeration;
using Windows.Media.Devices;

namespace HAWindows.Sensors;

public sealed class AudioOutputSensor : ISensor
{
    public string UniqueId => "audio_output";
    public string Name => "Audio Output";
    public string SensorType => "sensor";
    public string? Icon => "mdi:speaker";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var deviceId = MediaDevice.GetDefaultAudioRenderId(AudioDeviceRole.Default);
            if (!string.IsNullOrEmpty(deviceId))
            {
                var info = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (!string.IsNullOrWhiteSpace(info?.Name))
                    return info.Name;
            }
        }
        catch { }
        return "unknown";
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class AudioInputSensor : ISensor
{
    public string UniqueId => "audio_input";
    public string Name => "Audio Input";
    public string SensorType => "sensor";
    public string? Icon => "mdi:microphone";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var deviceId = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Default);
            if (!string.IsNullOrEmpty(deviceId))
            {
                var info = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (!string.IsNullOrWhiteSpace(info?.Name))
                    return info.Name;
            }
        }
        catch { }
        return "unknown";
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}
