using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace HAWindows.Services;

public sealed record KioskEnvironmentState(
    bool IsCliFlagSet,
    bool IsSettingEnabled,
    bool IsShellAbsent,
    bool IsAssignedAccessDetected)
{
    public static KioskEnvironmentState NormalDesktop { get; } = new(false, false, false, false);

    public bool IsKioskActive =>
        IsCliFlagSet || IsSettingEnabled || IsShellAbsent || IsAssignedAccessDetected;

    public bool AllowTrayAndShellIntegration => !IsShellAbsent && !IsKioskActive;
    public bool SuppressExternalNavigation => IsKioskActive;
    public bool LockFullscreen => IsKioskActive;
    public bool GateSettingsAndAdminActions => IsKioskActive;
}

public interface IKioskEnvironmentDetector
{
    bool IsShellAbsent();
    bool IsAssignedAccessActive();
}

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

public static class KioskModeResolver
{
    public static KioskEnvironmentState Resolve(
        bool cliFlag,
        bool settingEnabled,
        IKioskEnvironmentDetector? detector = null)
    {
        bool shellAbsent = false;
        bool assignedAccess = false;
        if (detector != null)
        {
            try { shellAbsent = detector.IsShellAbsent(); } catch { }
            try { assignedAccess = detector.IsAssignedAccessActive(); } catch { }
        }

        return new KioskEnvironmentState(cliFlag, settingEnabled, shellAbsent, assignedAccess);
    }

    /// <summary>
    /// Computes bounded exponential backoff delay for WebView2 ProcessFailed recovery.
    /// Returns null once maxAttempts has been exceeded within the failure window.
    /// </summary>
    public static TimeSpan? ComputeRecoveryBackoff(int consecutiveFailures, int maxAttempts = 5)
    {
        if (consecutiveFailures <= 0)
            return TimeSpan.FromSeconds(1);
        if (consecutiveFailures > maxAttempts)
            return null;

        int seconds = Math.Min(30, 1 << Math.Min(consecutiveFailures - 1, 5));
        return TimeSpan.FromSeconds(seconds);
    }
}
