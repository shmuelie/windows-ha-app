using System.Runtime.InteropServices;
using HAWindows.Services;

namespace HAWindows.Sensors;

public sealed partial class UserActiveSensor : ISensor
{
    private readonly Func<int> _getIdleThresholdSeconds;

    public UserActiveSensor(Func<int>? getIdleThresholdSeconds = null)
    {
        _getIdleThresholdSeconds = getIdleThresholdSeconds ?? (() => 300);
    }

    public string UniqueId => "user_active";
    public string Name => "User Active";
    public string SensorType => "binary_sensor";
    public string? Icon => "mdi:account-check";
    public string? DeviceClass => "occupancy";
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        var idleSeconds = GetIdleSeconds();
        var threshold = Math.Max(15, _getIdleThresholdSeconds());
        return Task.FromResult<object?>(idleSeconds < threshold);
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        var idleSeconds = GetIdleSeconds();
        var threshold = Math.Max(15, _getIdleThresholdSeconds());
        return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
        {
            ["idle_seconds"] = idleSeconds,
            ["idle_threshold_seconds"] = threshold,
        });
    }

    internal static int GetIdleSeconds()
    {
        try
        {
            var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
            if (!GetLastInputInfo(ref info))
                return 0;

            uint elapsedMs = unchecked((uint)Environment.TickCount - info.dwTime);
            return (int)(elapsedMs / 1000u);
        }
        catch
        {
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LASTINPUTINFO plii);
}

public sealed partial class FocusAssistSensor : ISensor
{
    public string UniqueId => "focus_assist";
    public string Name => "Focus Assist";
    public string SensorType => "sensor";
    public string? Icon => "mdi:minus-circle-off";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            if (SHQueryUserNotificationState(out int state) == 0)
            {
                return Task.FromResult<object?>(MapNotificationState(state));
            }
        }
        catch { }
        return Task.FromResult<object?>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    internal static string MapNotificationState(int qunsState) => qunsState switch
    {
        1 => "not_present",      // QUNS_NOT_PRESENT
        2 => "busy",             // QUNS_BUSY
        3 => "fullscreen",       // QUNS_RUNNING_D3D_FULL_SCREEN
        4 => "presentation",     // QUNS_PRESENTATION_MODE
        5 => "off",              // QUNS_ACCEPTS_NOTIFICATIONS
        6 => "quiet_hours",      // QUNS_QUIET_TIME
        7 => "app_fullscreen",   // QUNS_APP
        _ => "unknown",
    };

    [LibraryImport("shell32.dll")]
    private static partial int SHQueryUserNotificationState(out int pquns);
}

public sealed class AppVersionSensor : ISensor
{
    private readonly IAppInfoProvider _appInfo;

    public AppVersionSensor(IAppInfoProvider? appInfo = null)
    {
        _appInfo = appInfo ?? AssemblyAppInfoProvider.Default;
    }

    public string UniqueId => "app_version";
    public string Name => "App Version";
    public string SensorType => "sensor";
    public string? Icon => "mdi:tag-outline";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync() =>
        Task.FromResult<object?>(_appInfo.Version);

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
        {
            ["app_name"] = _appInfo.AppName,
            ["os_version"] = Environment.OSVersion.VersionString,
        });
}
