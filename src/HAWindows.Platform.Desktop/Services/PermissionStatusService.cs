using Microsoft.Win32;

namespace HAWindows.Services;

/// <summary>
/// Inspects Windows privacy ConsentStore registry settings for sensor-related capabilities
/// and provides ms-settings: deep links to manage them.
/// </summary>
public static class PermissionStatusService
{
    public static IReadOnlyList<SensorPermissionInfo> GetSensorPermissions()
    {
        return
        [
            new SensorPermissionInfo(
                "location",
                "Location",
                "Required for location tracking and zone updates",
                ReadConsentStoreState("location"),
                "ms-settings:privacy-location"),
            new SensorPermissionInfo(
                "microphone",
                "Microphone",
                "Used to detect active microphone usage and Assist voice input",
                ReadConsentStoreState("microphone"),
                "ms-settings:privacy-microphone"),
            new SensorPermissionInfo(
                "camera",
                "Camera",
                "Used to detect active webcam usage",
                ReadConsentStoreState("webcam"),
                "ms-settings:privacy-webcam"),
            new SensorPermissionInfo(
                "bluetooth",
                "Bluetooth",
                "Used to report Bluetooth radio state and connected devices",
                ReadConsentStoreState("bluetoothSync"),
                "ms-settings:bluetooth"),
            new SensorPermissionInfo(
                "human_presence",
                "Human Presence",
                "Used to report PC presence and engagement on supported Windows 11 hardware",
                ReadConsentStoreState("humanPresence"),
                "ms-settings:privacy-humanpresence"),
        ];
    }

    internal static PermissionAccessState ReadConsentStoreState(string capability)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\{capability}");
            var val = key?.GetValue("Value")?.ToString();
            if (string.Equals(val, "Allow", StringComparison.OrdinalIgnoreCase))
                return PermissionAccessState.Allowed;
            if (string.Equals(val, "Deny", StringComparison.OrdinalIgnoreCase))
                return PermissionAccessState.Denied;
        }
        catch { }
        return PermissionAccessState.Unknown;
    }
}

/// <summary>
/// Desktop registry-backed <see cref="IPermissionStatusProvider"/>.
/// </summary>
public sealed class RegistryPermissionStatusProvider : IPermissionStatusProvider
{
    public static RegistryPermissionStatusProvider Default { get; } = new();

    public IReadOnlyList<SensorPermissionInfo> GetSensorPermissions() =>
        PermissionStatusService.GetSensorPermissions();
}
