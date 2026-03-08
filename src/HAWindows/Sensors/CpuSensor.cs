using System.Diagnostics;
using System.Management;

namespace HAWindows.Sensors;

public sealed class CpuUsageSensor : ISensor
{
    private PerformanceCounter? _cpuCounter;

    public string UniqueId => "cpu_usage";
    public string Name => "CPU Usage";
    public string SensorType => "sensor";
    public string? Icon => "mdi:cpu-64-bit";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            _cpuCounter ??= new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
            // First call always returns 0, subsequent calls return actual value
            var value = _cpuCounter.NextValue();
            return Task.FromResult<object>(Math.Clamp((int)value, 0, 100));
        }
        catch
        {
            return Task.FromResult<object>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var attrs = new Dictionary<string, object>();
        try
        {
            attrs["processor_count"] = Environment.ProcessorCount;

            using var searcher = new ManagementObjectSearcher("SELECT Name, MaxClockSpeed FROM Win32_Processor");
            foreach (var obj in searcher.Get())
            {
                attrs["processor_name"] = obj["Name"]?.ToString()?.Trim() ?? "Unknown";
                attrs["max_clock_speed_mhz"] = obj["MaxClockSpeed"]?.ToString() ?? "Unknown";
                break;
            }
        }
        catch { }

        return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
    }
}
