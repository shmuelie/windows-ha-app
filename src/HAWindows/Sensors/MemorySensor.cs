using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HAWindows.Sensors;

public sealed class MemoryUsageSensor : ISensor
{
    public string UniqueId => "memory_usage";
    public string Name => "Memory Usage";
    public string SensorType => "sensor";
    public string? Icon => "mdi:memory";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        var info = new MEMORYSTATUSEX();
        info.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (GlobalMemoryStatusEx(ref info))
        {
            return Task.FromResult<object>((int)info.dwMemoryLoad);
        }
        return Task.FromResult<object>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var info = new MEMORYSTATUSEX();
        info.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (GlobalMemoryStatusEx(ref info))
        {
            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["total_gb"] = Math.Round(info.ullTotalPhys / 1073741824.0, 1),
                ["available_gb"] = Math.Round(info.ullAvailPhys / 1073741824.0, 1),
                ["used_gb"] = Math.Round((info.ullTotalPhys - info.ullAvailPhys) / 1073741824.0, 1),
            });
        }
        return Task.FromResult<Dictionary<string, object>?>(null);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}

public sealed class MemoryAvailableSensor : ISensor
{
    public string UniqueId => "memory_available";
    public string Name => "Memory Available";
    public string SensorType => "sensor";
    public string? Icon => "mdi:memory";
    public string? DeviceClass => "data_size";
    public string? UnitOfMeasurement => "GB";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public Task<object> GetStateAsync()
    {
        var info = new MEMORYSTATUSEX();
        info.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
        if (GlobalMemoryStatusEx(ref info))
        {
            return Task.FromResult<object>(Math.Round(info.ullAvailPhys / 1073741824.0, 1));
        }
        return Task.FromResult<object>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }
}
