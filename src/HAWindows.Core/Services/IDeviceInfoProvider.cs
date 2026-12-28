namespace HAWindows.Services;

/// <summary>
/// Provides hardware manufacturer and model strings for Home Assistant mobile_app device registration.
/// </summary>
public interface IDeviceInfoProvider
{
    string GetManufacturer();
    string GetModel();
}

public sealed class UnknownDeviceInfoProvider : IDeviceInfoProvider
{
    public static UnknownDeviceInfoProvider Default { get; } = new();

    public string GetManufacturer() => "Unknown";
    public string GetModel() => "Unknown";
}
