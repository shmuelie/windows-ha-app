using System.Management;
using System.Runtime.InteropServices;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Handles device registration with the Home Assistant mobile_app integration.
/// </summary>
public sealed class RegistrationService
{
    private readonly SettingsService _settings;
    private readonly HaApiService _api;
    private readonly WebhookService _webhook;

    public RegistrationService(SettingsService settings, HaApiService api, WebhookService webhook)
    {
        _settings = settings;
        _api = api;
        _webhook = webhook;
    }

    public async Task<bool> RegisterDeviceAsync()
    {
        try
        {
            var request = new RegistrationRequest
            {
                DeviceId = _settings.Data.DeviceId ?? Guid.NewGuid().ToString("N"),
                AppId = "ha_windows",
                AppName = "HA Windows",
                AppVersion = "1.0.0",
                DeviceName = _settings.Data.DeviceName ?? Environment.MachineName,
                Manufacturer = GetManufacturer(),
                Model = GetModel(),
                OsName = "Windows",
                OsVersion = Environment.OSVersion.VersionString,
                SupportsEncryption = false,
                AppData = new Dictionary<string, object>
                {
                    ["push_websocket_channel"] = true
                }
            };

            var response = await _api.PostAsync<RegistrationRequest, RegistrationResponse>(
                "/api/mobile_app/registrations", request);

            if (response == null) return false;

            _settings.Data.WebhookId = response.WebhookId;
            _settings.Data.WebhookSecret = response.Secret;
            _settings.Data.CloudhookUrl = response.CloudhookUrl;
            _settings.Data.RemoteUiUrl = response.RemoteUiUrl;
            _settings.Data.DeviceName = request.DeviceName;
            await _settings.SaveAsync();

            return true;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Registration failed: {ex.Message}");
            return false;
        }
    }

    public async Task UpdateRegistrationAsync()
    {
        try
        {
            await _webhook.SendAsync("update_registration", new UpdateRegistrationData
            {
                AppVersion = "1.0.0",
                DeviceName = _settings.Data.DeviceName ?? Environment.MachineName,
                Manufacturer = GetManufacturer(),
                Model = GetModel(),
                OsVersion = Environment.OSVersion.VersionString,
                AppData = new Dictionary<string, object>
                {
                    ["push_websocket_channel"] = true
                }
            });
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Update registration failed: {ex.Message}");
        }
    }

    private static string GetManufacturer()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Manufacturer FROM Win32_ComputerSystem");
            foreach (var obj in searcher.Get())
                return obj["Manufacturer"]?.ToString() ?? "Unknown";
        }
        catch { }
        return "Unknown";
    }

    private static string GetModel()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Model FROM Win32_ComputerSystem");
            foreach (var obj in searcher.Get())
                return obj["Model"]?.ToString() ?? "Unknown";
        }
        catch { }
        return "Unknown";
    }
}
