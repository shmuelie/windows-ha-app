using Microsoft.Win32;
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

            var response = await _api.PostAsync(
                "/api/mobile_app/registrations",
                request,
                AppJsonContext.Default.RegistrationRequest,
                AppJsonContext.Default.RegistrationResponse);

            if (response == null) return false;

            _settings.Data.DeviceId = request.DeviceId;
            _settings.Data.WebhookId = response.WebhookId;
            _settings.Data.WebhookSecret = response.Secret;
            _settings.Data.CloudhookUrl = response.CloudhookUrl;
            _settings.Data.RemoteUiUrl = response.RemoteUiUrl;
            _settings.Data.DeviceName = request.DeviceName;
            _webhook.Reset();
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
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
            var value = key?.GetValue("SystemManufacturer")?.ToString()?.Trim();
            if (!string.IsNullOrEmpty(value)) return value;
        }
        catch { }
        return "Unknown";
    }

    private static string GetModel()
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
