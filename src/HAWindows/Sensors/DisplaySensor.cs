using Microsoft.UI.Windowing;
using Windows.Devices.Display;
using Windows.Graphics.Display;

namespace HAWindows.Sensors;

public sealed class DisplayCountSensor : ISensor
{
    public string UniqueId => "display_count";
    public string Name => "Display Count";
    public string SensorType => "sensor";
    public string? Icon => "mdi:monitor";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            var displays = DisplayMonitor.GetDeviceSelector();
            // Use WMI as fallback for display count
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT * FROM Win32_DesktopMonitor WHERE Status='OK'");
            var count = 0;
            foreach (var _ in searcher.Get()) count++;

            // Fallback to screen count if WMI returns 0
            if (count == 0)
            {
                using var searcher2 = new System.Management.ManagementObjectSearcher(
                    "SELECT * FROM Win32_VideoController");
                foreach (var obj in searcher2.Get())
                {
                    if (obj["CurrentHorizontalResolution"] != null)
                        count++;
                }
            }

            return Task.FromResult<object>(Math.Max(count, 1));
        }
        catch
        {
            return Task.FromResult<object>(1);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class PrimaryDisplayResolutionSensor : ISensor
{
    public string UniqueId => "primary_display_resolution";
    public string Name => "Primary Display Resolution";
    public string SensorType => "sensor";
    public string? Icon => "mdi:monitor-screenshot";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT CurrentHorizontalResolution, CurrentVerticalResolution FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                var h = obj["CurrentHorizontalResolution"]?.ToString();
                var v = obj["CurrentVerticalResolution"]?.ToString();
                if (h != null && v != null)
                    return Task.FromResult<object>($"{h}x{v}");
            }
        }
        catch { }

        return Task.FromResult<object>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var attrs = new Dictionary<string, object>();
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher(
                "SELECT Name, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController");
            foreach (var obj in searcher.Get())
            {
                attrs["adapter_name"] = obj["Name"]?.ToString() ?? "Unknown";
                attrs["refresh_rate"] = obj["CurrentRefreshRate"]?.ToString() ?? "Unknown";
                break;
            }
        }
        catch { }

        return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
    }
}
