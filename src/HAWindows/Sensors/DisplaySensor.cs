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
}
