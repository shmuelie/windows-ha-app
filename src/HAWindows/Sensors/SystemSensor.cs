using System.Diagnostics;
using System.Runtime.InteropServices;

namespace HAWindows.Sensors;

public sealed partial class ActiveWindowSensor : ISensor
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
            if (hwnd == 0) return Task.FromResult<object?>("unknown");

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
            if (hwnd == 0) return Task.FromResult<Dictionary<string, object>?>(null);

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

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint hWnd, out uint processId);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int GetWindowText(nint hWnd, Span<char> text, int count);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextLengthW")]
    private static partial int GetWindowTextLength(nint hWnd);
}

public sealed partial class ScreenStateSensor : ISensor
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
        if (desktop == 0) return true;
        CloseDesktop(desktop);
        return false;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint OpenInputDesktop(uint dwFlags, [MarshalAs(UnmanagedType.Bool)] bool fInherit, uint dwDesiredAccess);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(nint hDesktop);
}
