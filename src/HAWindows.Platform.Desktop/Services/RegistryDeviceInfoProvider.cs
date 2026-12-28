using Microsoft.Win32;

namespace HAWindows.Services;

/// <summary>
/// Reads hardware manufacturer and model strings from HKLM BIOS registry keys on full-trust Windows desktop.
/// </summary>
public sealed class RegistryDeviceInfoProvider : IDeviceInfoProvider
{
    public static RegistryDeviceInfoProvider Default { get; } = new();

    public string GetManufacturer()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var value = key?.GetValue("SystemManufacturer")?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(value)) return value;
        }
        catch { }
        return "Unknown";
    }

    public string GetModel()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var value = key?.GetValue("SystemProductName")?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(value)) return value;
        }
        catch { }
        return "Unknown";
    }
}
