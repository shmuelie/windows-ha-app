using HAWindows.Services;

namespace HAWindows.Sensors;

/// <summary>
/// Catalog of AppContainer-safe WinRT / .NET sensors shared across desktop and UWP heads.
/// </summary>
public static class CoreSensorCatalog
{
    public static IReadOnlyList<ISensor> CreateSensors(
        IAppInfoProvider? appInfo = null,
        IStorageSpaceProbe? storageProbe = null) =>
    [
        new BatteryLevelSensor(),
        new BatteryStateSensor(),
        new NetworkTypeSensor(),
        new WifiSsidSensor(),
        new WifiSignalSensor(),
        new StorageFreeSensor(storageProbe),
        new StorageUsedPercentSensor(storageProbe),
        new DynamicLightingSensor(),
        new BluetoothStateSensor(),
        new ConnectedBluetoothDevicesSensor(),
        new AudioOutputSensor(),
        new AudioInputSensor(),
        new MediaSessionSensor(),
        new HumanPresenceDeviceSensor(),
        new AmbientLightSensor(),
        new PowerSourceSensor(),
        new EnergySaverSensor(),
        new UptimeSensor(),
        new AppVersionSensor(appInfo),
    ];

    public static IReadOnlyList<string> SensorIds { get; } =
    [
        "battery_level",
        "battery_state",
        "network_type",
        "wifi_ssid",
        "wifi_signal",
        "storage_free",
        "storage_used_percent",
        "dynamic_lighting_devices",
        "bluetooth_state",
        "bluetooth_connected_devices",
        "audio_output",
        "audio_input",
        "media_session",
        "human_presence",
        "ambient_light",
        "power_source",
        "energy_saver",
        "uptime",
        "app_version",
    ];

    public static Dictionary<string, bool> CreateDefaultEnabledSensors() =>
        Models.AppSettings.CreateDefaultEnabledSensors(SensorIds);
}
