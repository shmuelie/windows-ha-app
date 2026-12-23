using System.Diagnostics;
using Microsoft.Win32;

namespace HAWindows.Sensors;

public sealed partial class CpuUsageSensor : ISensor, IDisposable
{
    private PerformanceCounter? _cpuCounter;
    private static readonly (string Name, string MaxClockMhz) ProcessorInfo = ReadProcessorInfo();

    public string UniqueId => "cpu_usage";
    public string Name => "CPU Usage";
    public string SensorType => "sensor";
    public string? Icon => "mdi:cpu-64-bit";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            _cpuCounter ??= new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
            // First call always returns 0, subsequent calls return actual value
            var value = _cpuCounter.NextValue();
            return Task.FromResult<object?>(Math.Clamp((int)value, 0, 100));
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public void Dispose()
    {
        _cpuCounter?.Dispose();
        _cpuCounter = null;
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var attrs = new Dictionary<string, object>
        {
            ["processor_count"] = Environment.ProcessorCount,
            ["processor_name"] = ProcessorInfo.Name,
            ["max_clock_speed_mhz"] = ProcessorInfo.MaxClockMhz,
        };

        return Task.FromResult<Dictionary<string, object>?>(attrs);
    }

    private static (string Name, string MaxClockMhz) ReadProcessorInfo()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            if (key != null)
            {
                var name = key.GetValue("ProcessorNameString")?.ToString()?.Trim();
                var mhz = key.GetValue("~MHz")?.ToString();
                return (string.IsNullOrEmpty(name) ? "Unknown" : name, string.IsNullOrEmpty(mhz) ? "Unknown" : mhz);
            }
        }
        catch { }

        return ("Unknown", "Unknown");
    }
}
