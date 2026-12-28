using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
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

    public Task<object?> GetStateAsync()
    {
        try
        {
            var status = PowerManager.BatteryStatus;
            return Task.FromResult<object?>(status switch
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
            return Task.FromResult<object?>("unknown");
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

    public Task<object?> GetStateAsync()
    {
        try
        {
            var uptimeHours = Math.Round(Environment.TickCount64 / 3600000.0, 1);
            return Task.FromResult<object?>(uptimeHours);
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var lastBoot = DateTimeOffset.Now - TimeSpan.FromMilliseconds(Environment.TickCount64);
        return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
        {
            ["last_boot"] = lastBoot.ToString("o"),
        });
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

    public Task<object?> GetStateAsync()
    {
        try
        {
            var processes = Process.GetProcesses();
            var count = processes.Length;
            foreach (var p in processes)
            {
                p.Dispose();
            }
            return Task.FromResult<object?>(count);
        }
        catch
        {
            return Task.FromResult<object?>(null);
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

    public Task<object?> GetStateAsync()
    {
        return Task.FromResult<object?>(Environment.UserName);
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

public readonly record struct PendingRebootIndicators(
    bool WindowsUpdate,
    bool ComponentBasedServicing)
{
    public bool IsRebootRequired => WindowsUpdate || ComponentBasedServicing;
}

public sealed class PendingRebootSensor : ISensor
{
    private readonly Func<PendingRebootIndicators> _probe;

    public PendingRebootSensor() : this(ProbeRegistry) { }

    internal PendingRebootSensor(Func<PendingRebootIndicators> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "pending_reboot";
    public string Name => "Pending Reboot";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:restart-alert";
    public string? DeviceClass => "update";
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(_probe().IsRebootRequired);
        }
        catch
        {
            return Task.FromResult<object?>(false);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var indicators = _probe();
            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["windows_update"] = indicators.WindowsUpdate,
                ["component_based_servicing"] = indicators.ComponentBasedServicing,
            });
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }

    internal static PendingRebootIndicators ProbeRegistry()
    {
        bool wu = SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
        bool cbs = SubKeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
        return new PendingRebootIndicators(wu, cbs);
    }

    private static bool SubKeyExists(string subKeyPath)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }
}

public sealed record PowerPlanInfo(Guid SchemeGuid, string? FriendlyName);

public sealed partial class PowerPlanSensor : ISensor
{
    private static readonly Guid BalancedGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    private static readonly Guid HighPerformanceGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    private static readonly Guid PowerSaverGuid = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    private static readonly Guid UltimatePerformanceGuid = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    private readonly Func<PowerPlanInfo?> _probe;

    public PowerPlanSensor() : this(ProbeActiveScheme) { }

    internal PowerPlanSensor(Func<PowerPlanInfo?> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "power_plan";
    public string Name => "Power Plan";
    public string SensorType => "sensor";
    public string? Icon => "mdi:lightning-bolt-circle";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var info = _probe();
            return Task.FromResult<object?>(ResolveDisplayName(info));
        }
        catch
        {
            return Task.FromResult<object?>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var info = _probe();
            if (info == null)
                return Task.FromResult<Dictionary<string, object>?>(null);

            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["scheme_guid"] = info.SchemeGuid.ToString("D"),
            });
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }

    internal static string ResolveDisplayName(PowerPlanInfo? info)
    {
        if (info == null)
            return "unknown";

        if (!string.IsNullOrWhiteSpace(info.FriendlyName))
            return info.FriendlyName.Trim();

        if (info.SchemeGuid == BalancedGuid) return "Balanced";
        if (info.SchemeGuid == HighPerformanceGuid) return "High performance";
        if (info.SchemeGuid == PowerSaverGuid) return "Power saver";
        if (info.SchemeGuid == UltimatePerformanceGuid) return "Ultimate Performance";
        return info.SchemeGuid.ToString("D");
    }

    private static unsafe PowerPlanInfo? ProbeActiveScheme()
    {
        if (PowerGetActiveScheme(nint.Zero, out nint guidPtr) != 0 || guidPtr == nint.Zero)
            return null;

        Guid schemeGuid;
        try
        {
            schemeGuid = *(Guid*)guidPtr;
        }
        finally
        {
            _ = LocalFree(guidPtr);
        }

        string? friendlyName = TryReadFriendlyName(schemeGuid);
        return new PowerPlanInfo(schemeGuid, friendlyName);
    }

    private static unsafe string? TryReadFriendlyName(Guid schemeGuid)
    {
        uint bufferSize = 0;
        var queryResult = PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, nint.Zero, ref bufferSize);
        if (queryResult != 0 || bufferSize == 0 || bufferSize > 4096)
            return null;

        byte[] buffer = new byte[bufferSize];
        fixed (byte* ptr = buffer)
        {
            if (PowerReadFriendlyName(nint.Zero, ref schemeGuid, nint.Zero, nint.Zero, (nint)ptr, ref bufferSize) != 0)
                return null;
        }

        int byteCount = (int)Math.Min(bufferSize, (uint)buffer.Length);
        return Encoding.Unicode.GetString(buffer, 0, byteCount).TrimEnd('\0').Trim();
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadFriendlyName(
        nint rootPowerKey,
        ref Guid schemeGuid,
        nint subGroupOfPowerSettingsGuid,
        nint powerSettingGuid,
        nint buffer,
        ref uint bufferSize);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);
}

public sealed class EnergySaverSensor : ISensor
{
    private readonly Func<EnergySaverStatus?> _probe;

    public EnergySaverSensor() : this(() => PowerManager.EnergySaverStatus) { }

    internal EnergySaverSensor(Func<EnergySaverStatus?> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "energy_saver";
    public string Name => "Energy Saver";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:leaf";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(_probe() == EnergySaverStatus.On);
        }
        catch
        {
            return Task.FromResult<object?>(false);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var status = _probe();
            var label = status switch
            {
                EnergySaverStatus.On => "on",
                EnergySaverStatus.Off => "off",
                EnergySaverStatus.Disabled => "disabled",
                _ => "unknown",
            };
            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["status"] = label,
            });
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }
}
