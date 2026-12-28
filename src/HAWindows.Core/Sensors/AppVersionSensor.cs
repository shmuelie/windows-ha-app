using HAWindows.Services;

namespace HAWindows.Sensors;

public sealed class AppVersionSensor : ISensor
{
    private readonly IAppInfoProvider _appInfo;

    public AppVersionSensor(IAppInfoProvider? appInfo = null)
    {
        _appInfo = appInfo ?? AssemblyAppInfoProvider.Default;
    }

    public string UniqueId => "app_version";
    public string Name => "App Version";
    public string SensorType => "sensor";
    public string? Icon => "mdi:tag-outline";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync() =>
        Task.FromResult<object?>(_appInfo.Version);

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
        {
            ["app_name"] = _appInfo.AppName,
            ["os_version"] = Environment.OSVersion.VersionString,
        });
}
