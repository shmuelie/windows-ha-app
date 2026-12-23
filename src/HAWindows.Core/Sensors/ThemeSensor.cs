using Microsoft.Win32;

namespace HAWindows.Sensors;

/// <summary>
/// Detects the current Windows system theme (light or dark).
/// </summary>
public sealed class SystemThemeSensor : ISensor
{
    public string UniqueId => "system_theme";
    public string Name => "System Theme";
    public string SensorType => "sensor";
    public string? Icon => "mdi:theme-light-dark";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public Task<object?> GetStateAsync()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key != null)
            {
                var appsLight = key.GetValue("AppsUseLightTheme");
                if (appsLight is int value)
                {
                    return Task.FromResult<object?>(value == 1 ? "light" : "dark");
                }
            }
        }
        catch { }
        return Task.FromResult<object?>("unknown");
    }

    public Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key != null)
            {
                var attrs = new Dictionary<string, object>();
                var systemLight = key.GetValue("SystemUsesLightTheme");
                if (systemLight is int sv)
                    attrs["system_theme"] = sv == 1 ? "light" : "dark";

                var appsLight = key.GetValue("AppsUseLightTheme");
                if (appsLight is int av)
                    attrs["app_theme"] = av == 1 ? "light" : "dark";

                var transparency = key.GetValue("EnableTransparency");
                if (transparency is int tv)
                    attrs["transparency_enabled"] = tv == 1;

                return Task.FromResult<Dictionary<string, object>?>(attrs.Count > 0 ? attrs : null);
            }
        }
        catch { }
        return Task.FromResult<Dictionary<string, object>?>(null);
    }
}
