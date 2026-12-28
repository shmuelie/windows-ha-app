using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HAWindows.Services;

/// <summary>
/// Detects shell-less Windows environments (Shell Launcher v2 where Explorer/Shell_TrayWnd is absent)
/// and Windows Assigned Access multi-app/restricted-user configurations.
/// </summary>
public sealed partial class WindowsKioskEnvironmentDetector : IKioskEnvironmentDetector
{
    public bool IsShellAbsent()
    {
        try
        {
            return FindWindowW("Shell_TrayWnd", null) == nint.Zero;
        }
        catch
        {
            return false;
        }
    }

    public bool IsAssignedAccessActive()
    {
        try
        {
            using var hkcu = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows\AssignedAccessConfiguration", writable: false);
            if (hkcu != null && (hkcu.ValueCount > 0 || hkcu.SubKeyCount > 0))
                return true;
        }
        catch { }

        return false;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string? lpClassName, string? lpWindowName);
}
