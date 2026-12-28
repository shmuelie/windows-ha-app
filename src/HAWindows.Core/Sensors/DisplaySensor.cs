using System.Runtime.InteropServices;
using Microsoft.Win32;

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

    public Task<object?> GetStateAsync()
    {
        try
        {
            var count = DisplayNative.GetSystemMetrics(DisplayNative.SM_CMONITORS);
            return Task.FromResult<object?>(Math.Max(count, 1));
        }
        catch
        {
            return Task.FromResult<object?>(1);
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

    public Task<object?> GetStateAsync()
    {
        try
        {
            var mode = DisplayNative.CreateDevMode();
            if (DisplayNative.EnumDisplaySettingsW(null, DisplayNative.ENUM_CURRENT_SETTINGS, ref mode) &&
                mode.dmPelsWidth > 0 && mode.dmPelsHeight > 0)
            {
                return Task.FromResult<object?>($"{mode.dmPelsWidth}x{mode.dmPelsHeight}");
            }
        }
        catch { }

        return Task.FromResult<object?>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var attrs = new Dictionary<string, object>();
        try
        {
            var device = DisplayNative.CreateDisplayDevice();
            if (DisplayNative.EnumDisplayDevicesW(null, 0, ref device, 0))
            {
                var adapterName = device.GetDeviceString();
                if (!string.IsNullOrWhiteSpace(adapterName))
                {
                    attrs["adapter_name"] = adapterName;
                }
            }

            var mode = DisplayNative.CreateDevMode();
            if (DisplayNative.EnumDisplaySettingsW(null, DisplayNative.ENUM_CURRENT_SETTINGS, ref mode) &&
                mode.dmDisplayFrequency > 0)
            {
                attrs["refresh_rate"] = mode.dmDisplayFrequency.ToString();
            }
        }
        catch { }

        return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
    }
}

public sealed class DisplayBrightnessSensor : ISensor
{
    private readonly Func<int?> _probe;

    public DisplayBrightnessSensor() : this(DisplayNative.TryGetPrimaryBrightnessPercent) { }

    internal DisplayBrightnessSensor(Func<int?> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "display_brightness";
    public string Name => "Display Brightness";
    public string SensorType => "sensor";
    public string? Icon => "mdi:brightness-percent";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => "%";
    public string? StateClass => "measurement";
    public string? EntityCategory => "diagnostic";

    public bool IsAvailableOnDevice()
    {
        try { return _probe().HasValue; }
        catch { return false; }
    }

    public Task<object?> GetStateAsync()
    {
        try
        {
            var value = _probe();
            return Task.FromResult<object?>(value.HasValue ? Math.Clamp(value.Value, 0, 100) : null);
        }
        catch
        {
            return Task.FromResult<object?>(null);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    public static bool TrySetBrightness(int percent) =>
        DisplayNative.TrySetPrimaryBrightnessPercent(Math.Clamp(percent, 0, 100));
}

public sealed class NightLightSensor : ISensor
{
    private const string NightLightRegistryPath =
        @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$windows.data.bluelightreduction.bluelightreductionstate\windows.data.bluelightreduction.bluelightreductionstate";

    private readonly Func<byte[]?> _probe;

    public NightLightSensor() : this(ReadRegistryBlob) { }

    internal NightLightSensor(Func<byte[]?> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "night_light";
    public string Name => "Night Light";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:weather-night";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(ParseNightLightEnabled(_probe()));
        }
        catch
        {
            return Task.FromResult<object?>(false);
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    internal static bool ParseNightLightEnabled(byte[]? data)
    {
        if (data == null || data.Length < 25)
            return false;

        // CloudStore state blobs embed a second "CB\x01\x00" header followed by 0x10 0x00 when enabled.
        for (int i = 4; i <= data.Length - 6; i++)
        {
            if (data[i] == 0x43 && data[i + 1] == 0x42 && data[i + 2] == 0x01 && data[i + 3] == 0x00)
            {
                return data[i + 4] == 0x10 && data[i + 5] == 0x00;
            }
        }

        return data[23] == 0x10 && data[24] == 0x00;
    }

    private static byte[]? ReadRegistryBlob()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(NightLightRegistryPath, writable: false);
            return key?.GetValue("Data") as byte[];
        }
        catch
        {
            return null;
        }
    }
}

public sealed record DisplayHdrInfo(bool IsHdrActive, bool IsHdrSupported, int HdrEnabledCount);

public sealed class DisplayHdrSensor : ISensor
{
    private readonly Func<DisplayHdrInfo?> _probe;

    public DisplayHdrSensor() : this(DisplayNative.TryQueryHdrInfo) { }

    internal DisplayHdrSensor(Func<DisplayHdrInfo?> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "display_hdr";
    public string Name => "Display HDR";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:hdr";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            return Task.FromResult<object?>(_probe()?.IsHdrActive ?? false);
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
            var info = _probe();
            if (info == null)
                return Task.FromResult<Dictionary<string, object>?>(null);

            return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
            {
                ["hdr_supported"] = info.IsHdrSupported,
                ["hdr_enabled_count"] = info.HdrEnabledCount,
            });
        }
        catch
        {
            return Task.FromResult<Dictionary<string, object>?>(null);
        }
    }
}

internal static unsafe partial class DisplayNative
{
    public const int SM_CMONITORS = 80;
    public const int ENUM_CURRENT_SETTINGS = -1;

    public static DEVMODEW CreateDevMode() => new() { dmSize = (ushort)sizeof(DEVMODEW) };

    public static DISPLAY_DEVICEW CreateDisplayDevice() => new() { cb = (uint)sizeof(DISPLAY_DEVICEW) };

    [LibraryImport("user32.dll")]
    public static partial int GetSystemMetrics(int nIndex);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [StructLayout(LayoutKind.Sequential)]
    public struct DEVMODEW
    {
        public fixed char dmDeviceName[32];
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        public fixed char dmFormName[32];
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAY_DEVICEW
    {
        public uint cb;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceID[128];
        public fixed char DeviceKey[128];

        public readonly string GetDeviceString()
        {
            fixed (char* ptr = DeviceString)
            {
                var span = new ReadOnlySpan<char>(ptr, 128);
                var nullIndex = span.IndexOf('\0');
                if (nullIndex >= 0)
                    span = span[..nullIndex];
                return span.Trim().ToString();
            }
        }
    }

    private const uint MONITOR_DEFAULTTOPRIMARY = 1;
    private const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
    private const int DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x00230498;
    private const uint IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS = 0x0023049C;
    private static readonly nint InvalidHandleValue = new(-1);

    public static int? TryGetPrimaryBrightnessPercent()
    {
        var lcd = TryGetLcdBrightness();
        if (lcd.HasValue)
            return lcd.Value;

        return TryGetDdcBrightness();
    }

    public static bool TrySetPrimaryBrightnessPercent(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        if (TrySetLcdBrightness((byte)percent))
            return true;

        return TrySetDdcBrightness(percent);
    }

    private static int? TryGetLcdBrightness()
    {
        var handle = CreateFileW(@"\\.\LCD", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
        if (handle == nint.Zero || handle == InvalidHandleValue)
            return null;

        try
        {
            DISPLAY_BRIGHTNESS info = default;
            if (DeviceIoControl(handle, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, nint.Zero, 0, (nint)(&info), (uint)sizeof(DISPLAY_BRIGHTNESS), out uint returned, nint.Zero) &&
                returned >= (uint)sizeof(DISPLAY_BRIGHTNESS))
            {
                // ucDisplayPolicy: 1 = AC, 2 = DC, 3 = Both
                return info.ucDisplayPolicy == 2 ? info.ucDCBrightness : info.ucACBrightness;
            }
        }
        finally
        {
            _ = CloseHandle(handle);
        }

        return null;
    }

    private static bool TrySetLcdBrightness(byte percent)
    {
        var handle = CreateFileW(@"\\.\LCD", GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, nint.Zero, OPEN_EXISTING, 0, nint.Zero);
        if (handle == nint.Zero || handle == InvalidHandleValue)
            return false;

        try
        {
            var info = new DISPLAY_BRIGHTNESS
            {
                ucDisplayPolicy = 3,
                ucACBrightness = percent,
                ucDCBrightness = percent,
            };
            return DeviceIoControl(handle, IOCTL_VIDEO_SET_DISPLAY_BRIGHTNESS, (nint)(&info), (uint)sizeof(DISPLAY_BRIGHTNESS), nint.Zero, 0, out _, nint.Zero);
        }
        finally
        {
            _ = CloseHandle(handle);
        }
    }

    private static int? TryGetDdcBrightness()
    {
        var hMonitor = MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
        if (hMonitor == nint.Zero)
            return null;

        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            return null;

        var monitors = new PHYSICAL_MONITOR[count];
        fixed (PHYSICAL_MONITOR* pMonitors = monitors)
        {
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, pMonitors))
                return null;

            try
            {
                if (GetMonitorBrightness(pMonitors[0].hPhysicalMonitor, out uint min, out uint current, out uint max) && max > min)
                {
                    return (int)Math.Round(((double)(current - min) / (max - min)) * 100.0);
                }
            }
            finally
            {
                _ = DestroyPhysicalMonitors(count, pMonitors);
            }
        }

        return null;
    }

    private static bool TrySetDdcBrightness(int percent)
    {
        var hMonitor = MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
        if (hMonitor == nint.Zero)
            return false;

        if (!GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) || count == 0)
            return false;

        var monitors = new PHYSICAL_MONITOR[count];
        fixed (PHYSICAL_MONITOR* pMonitors = monitors)
        {
            if (!GetPhysicalMonitorsFromHMONITOR(hMonitor, count, pMonitors))
                return false;

            try
            {
                bool anySucceeded = false;
                for (uint i = 0; i < count; i++)
                {
                    if (GetMonitorBrightness(pMonitors[i].hPhysicalMonitor, out uint min, out _, out uint max) && max >= min)
                    {
                        uint target = min + (uint)Math.Round(((max - min) * percent) / 100.0);
                        if (SetMonitorBrightness(pMonitors[i].hPhysicalMonitor, target))
                            anySucceeded = true;
                    }
                }
                return anySucceeded;
            }
            finally
            {
                _ = DestroyPhysicalMonitors(count, pMonitors);
            }
        }
    }

    public static DisplayHdrInfo? TryQueryHdrInfo()
    {
        if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out uint pathCount, out uint modeCount) != 0 || pathCount == 0)
            return null;

        var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
        var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
        fixed (DISPLAYCONFIG_PATH_INFO* pPaths = paths)
        fixed (DISPLAYCONFIG_MODE_INFO* pModes = modes)
        {
            if (QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref pathCount, pPaths, ref modeCount, pModes, nint.Zero) != 0)
                return null;
        }

        bool anySupported = false;
        int enabledCount = 0;
        for (uint i = 0; i < pathCount; i++)
        {
            var colorInfo = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
            {
                header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,
                    size = (uint)sizeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO),
                    adapterId = paths[i].targetInfo.adapterId,
                    id = paths[i].targetInfo.id,
                },
            };

            if (DisplayConfigGetDeviceInfo(ref colorInfo) == 0)
            {
                bool supported = (colorInfo.value & 0x1) != 0;
                bool enabled = (colorInfo.value & 0x2) != 0;
                if (supported) anySupported = true;
                if (enabled) enabledCount++;
            }
        }

        return new DisplayHdrInfo(enabledCount > 0, anySupported, enabledCount);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_BRIGHTNESS
    {
        public byte ucDisplayPolicy;
        public byte ucACBrightness;
        public byte ucDCBrightness;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PHYSICAL_MONITOR
    {
        public nint hPhysicalMonitor;
        public fixed char szPhysicalMonitorDescription[128];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint id;
        public uint modeInfoIdx;
        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        public int targetAvailable;
        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_MODE_INFO
    {
        public uint infoType;
        public uint id;
        public LUID adapterId;
        public fixed byte modeData[48];
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
    {
        public int type;
        public uint size;
        public LUID adapterId;
        public uint id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
        public uint value;
        public uint colorEncoding;
        public uint bitsPerColorChannel;
    }

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint hMonitor, out uint pdwNumberOfPhysicalMonitors);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPhysicalMonitorsFromHMONITOR(nint hMonitor, uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR* pPhysicalMonitorArray);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, PHYSICAL_MONITOR* pPhysicalMonitorArray);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorBrightness(nint hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetMonitorBrightness(nint hMonitor, uint dwNewBrightness);

    [LibraryImport("user32.dll")]
    private static partial int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

    [LibraryImport("user32.dll")]
    private static partial int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, DISPLAYCONFIG_PATH_INFO* pathArray, ref uint numModeInfoArrayElements, DISPLAYCONFIG_MODE_INFO* modeInfoArray, nint currentTopologyId);

    [LibraryImport("user32.dll")]
    private static partial int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, nint lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, nint hTemplateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(nint hDevice, uint dwIoControlCode, nint lpInBuffer, uint nInBufferSize, nint lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, nint lpOverlapped);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}
