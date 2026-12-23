using System.Net.NetworkInformation;
using Windows.Networking.Connectivity;

namespace HAWindows.Sensors;

public sealed class NetworkTypeSensor : ISensor
{
    public string UniqueId => "network_type";
    public string Name => "Network Type";
    public string SensorType => "sensor";
    public string? Icon => "mdi:network";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null) return Task.FromResult<object?>("disconnected");

            if (profile.IsWlanConnectionProfile)
                return Task.FromResult<object?>("wifi");
            if (profile.IsWwanConnectionProfile)
                return Task.FromResult<object?>("cellular");

            return Task.FromResult<object?>("ethernet");
        }
        catch
        {
            return Task.FromResult<object?>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var attrs = new Dictionary<string, object>();
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();

            if (profile != null)
            {
                attrs["network_name"] = profile.ProfileName;

                var level = profile.GetNetworkConnectivityLevel();
                attrs["connectivity_level"] = level.ToString();

                try
                {
                    var hostnames = NetworkInformation.GetHostNames();
                    foreach (var host in hostnames)
                    {
                        if (host.IPInformation?.NetworkAdapter?.NetworkAdapterId ==
                            profile.NetworkAdapter?.NetworkAdapterId)
                        {
                            attrs["ip_address"] = host.CanonicalName;
                            break;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }

        return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
    }
}

public sealed class WifiSsidSensor : ISensor
{
    public string UniqueId => "wifi_ssid";
    public string Name => "WiFi SSID";
    public string SensorType => "sensor";
    public string? Icon => "mdi:wifi";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile?.IsWlanConnectionProfile == true)
            {
                var ssid = profile.WlanConnectionProfileDetails?.GetConnectedSsid();
                if (!string.IsNullOrEmpty(ssid))
                    return Task.FromResult<object?>(ssid);
            }
        }
        catch { }
        return Task.FromResult<object?>("not_connected");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class WifiSignalSensor : ISensor
{
    public string UniqueId => "wifi_signal";
    public string Name => "WiFi Signal Strength";
    public string SensorType => "sensor";
    public string? Icon => "mdi:wifi-strength-3";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile != null)
            {
                var signal = profile.GetSignalBars();
                if (signal.HasValue)
                {
                    // Convert bars (0-5) to percentage
                    return Task.FromResult<object?>(Math.Clamp((int)(signal.Value * 20), 0, 100));
                }
            }
        }
        catch { }
        return Task.FromResult<object?>(null);
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}
