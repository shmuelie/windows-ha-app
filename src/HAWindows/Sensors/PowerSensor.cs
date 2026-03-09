using System.Diagnostics;
using System.Management;
using Windows.System.Power;

namespace HAWindows.Sensors;

public sealed class PowerSourceSensor : ISensor
{
    public string UniqueId => "power_source";
    public string Name => "Power Source";
    public string SensorType => "sensor";
    public string? Icon => "mdi:power-plug";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            var status = PowerManager.BatteryStatus;
            return Task.FromResult<object>(status switch
            {
                BatteryStatus.NotPresent => "ac",
                BatteryStatus.Discharging => "battery",
                BatteryStatus.Idle => "ac",
                BatteryStatus.Charging => "ac",
                _ => "unknown"
            });
        }
        catch
        {
            return Task.FromResult<object>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class UptimeSensor : ISensor
{
    public string UniqueId => "uptime";
    public string Name => "System Uptime";
    public string SensorType => "sensor";
    public string? Icon => "mdi:timer-outline";
    public string? DeviceClass => "duration";
    public string? UnitOfMeasurement => "h";
    public string? StateClass => "total_increasing";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            var uptimeHours = Math.Round(Environment.TickCount64 / 3600000.0, 1);
            return Task.FromResult<object>(uptimeHours);
        }
        catch
        {
            return Task.FromResult<object>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT LastBootUpTime FROM Win32_OperatingSystem");
            foreach (var obj in searcher.Get())
            {
                var lastBoot = ManagementDateTimeConverter.ToDateTime(
                    obj["LastBootUpTime"]?.ToString() ?? "");
                return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
                {
                    ["last_boot"] = lastBoot.ToString("o"),
                });
            }
        }
        catch { }
        return Task.FromResult<Dictionary<string, object>?>(null);
    }
}

public sealed class ProcessCountSensor : ISensor
{
    public string UniqueId => "process_count";
    public string Name => "Process Count";
    public string SensorType => "sensor";
    public string? Icon => "mdi:application-cog";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object>(Process.GetProcesses().Length);
        }
        catch
        {
            return Task.FromResult<object>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);
}

public sealed class CurrentUserSensor : ISensor
{
    public string UniqueId => "current_user";
    public string Name => "Current User";
    public string SensorType => "sensor";
    public string? Icon => "mdi:account";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        return Task.FromResult<object>(Environment.UserName);
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
        {
            ["domain"] = Environment.UserDomainName,
            ["machine_name"] = Environment.MachineName,
        });
    }
}
