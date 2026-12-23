using Microsoft.Win32;

namespace HAWindows.Sensors;

/// <summary>
/// Detects if the microphone is currently in use by reading the registry
/// key that Windows updates when apps access the microphone.
/// </summary>
public sealed class MicrophoneInUseSensor : ISensor
{
    public string UniqueId => "microphone_in_use";
    public string Name => "Microphone In Use";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:microphone";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(IsDeviceInUse("microphone"));
        }
        catch
        {
            return Task.FromResult<object?>(false);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    internal static bool IsDeviceInUse(string deviceType)
    {
        // Windows tracks device usage in the registry under CapabilityAccessManager
        var keyPath = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{deviceType}";

        return CheckRegistryForActiveUse(Registry.CurrentUser, keyPath) ||
               CheckRegistryForActiveUse(Registry.LocalMachine, keyPath);
    }

    private static bool CheckRegistryForActiveUse(RegistryKey root, string keyPath)
    {
        try
        {
            using var key = root.OpenSubKey(keyPath);
            if (key == null) return false;

            foreach (var subKeyName in key.GetSubKeyNames())
            {
                using var subKey = key.OpenSubKey(subKeyName);
                if (subKey == null) continue;

                // NonPackaged apps store their entries as sub-sub-keys
                var lastUsedStop = subKey.GetValue("LastUsedTimeStop");
                var lastUsedStart = subKey.GetValue("LastUsedTimeStart");

                if (lastUsedStart is long start && start > 0 &&
                    lastUsedStop is long stop && stop == 0)
                {
                    return true;
                }

                // Check nested subkeys (for packaged apps)
                foreach (var nestedName in subKey.GetSubKeyNames())
                {
                    using var nested = subKey.OpenSubKey(nestedName);
                    if (nested == null) continue;

                    lastUsedStop = nested.GetValue("LastUsedTimeStop");
                    lastUsedStart = nested.GetValue("LastUsedTimeStart");

                    if (lastUsedStart is long ns && ns > 0 &&
                        lastUsedStop is long nstop && nstop == 0)
                    {
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }
}

/// <summary>
/// Detects if the camera/webcam is currently in use.
/// </summary>
public sealed class CameraInUseSensor : ISensor
{
    public string UniqueId => "camera_in_use";
    public string Name => "Camera In Use";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:camera";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(MicrophoneInUseSensor.IsDeviceInUse("webcam"));
        }
        catch
        {
            return Task.FromResult<object?>(false);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}
