using System.Runtime.InteropServices;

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
            var mode = new DisplayNative.DEVMODEW
            {
                dmSize = (ushort)Marshal.SizeOf<DisplayNative.DEVMODEW>()
            };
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
            var device = new DisplayNative.DISPLAY_DEVICEW
            {
                cb = (uint)Marshal.SizeOf<DisplayNative.DISPLAY_DEVICEW>()
            };
            if (DisplayNative.EnumDisplayDevicesW(null, 0, ref device, 0) &&
                !string.IsNullOrWhiteSpace(device.DeviceString))
            {
                attrs["adapter_name"] = device.DeviceString.Trim();
            }

            var mode = new DisplayNative.DEVMODEW
            {
                dmSize = (ushort)Marshal.SizeOf<DisplayNative.DEVMODEW>()
            };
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

internal static class DisplayNative
{
    public const int SM_CMONITORS = 80;
    public const int ENUM_CURRENT_SETTINGS = -1;

    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplaySettingsW(string? lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayDevicesW(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODEW
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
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
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICEW
    {
        public uint cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }
}
