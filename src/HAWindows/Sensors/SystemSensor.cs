using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HAWindows.Sensors;

public sealed class ActiveWindowSensor : ISensor
{
    public string UniqueId => "active_window";
    public string Name => "Active Window";
    public string SensorType => "sensor";
    public string? Icon => "mdi:application";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return Task.FromResult<object?>("unknown");

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == 0) return Task.FromResult<object?>("unknown");

            using var process = Process.GetProcessById((int)pid);
            return Task.FromResult<object?>(process.ProcessName);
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
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return Task.FromResult<Dictionary<string, object>?>(null);

            var titleLength = GetWindowTextLength(hwnd);
            if (titleLength > 0)
            {
                var title = new char[titleLength + 1];
                var copied = GetWindowText(hwnd, title, title.Length);
                if (copied > 0)
                {
                    return Task.FromResult<Dictionary<string, object>?>(new Dictionary<string, object>
                    {
                        ["window_title"] = new string(title, 0, copied),
                    });
                }
            }
        }
        catch { }
        return Task.FromResult<Dictionary<string, object>?>(null);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, char[] text, int count);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);
}

public sealed class ScreenStateSensor : ISensor
{
    private const uint DESKTOP_READOBJECTS = 0x0001;

    public string UniqueId => "screen_state";
    public string Name => "Screen State";
    public string SensorType => "sensor";
    public string? Icon => "mdi:monitor";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            var isLocked = IsWorkstationLocked();
            return Task.FromResult<object?>(isLocked ? "locked" : "on");
        }
        catch
        {
            return Task.FromResult<object?>("unknown");
        }
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync() =>
        Task.FromResult<Dictionary<string, object>?>(null);

    private static bool IsWorkstationLocked()
    {
        var desktop = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        if (desktop == IntPtr.Zero) return true;
        CloseDesktop(desktop);
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr OpenInputDesktop(uint dwFlags, bool fInherit, uint dwDesiredAccess);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr hDesktop);
}
