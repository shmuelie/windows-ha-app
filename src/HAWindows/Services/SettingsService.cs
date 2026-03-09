using System.IO;
using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages persistent application settings stored as JSON in the local app data folder.
/// </summary>
public sealed class SettingsService
{
    private static readonly string SettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HAWindows");

    private static readonly string SettingsFile = Path.Combine(SettingsFolder, "settings.json");

    public AppSettings Data{ get; private set; } = new();

    public async Task LoadAsync()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                var json = await File.ReadAllTextAsync(SettingsFile);
                Data = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch
        {
            Data = new AppSettings();
        }

        if (string.IsNullOrEmpty(Data.DeviceId))
        {
            Data.DeviceId = Guid.NewGuid().ToString("N");
            await SaveAsync();
        }
    }

    public async Task SaveAsync()
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);
            var json = JsonSerializer.Serialize(Data, SettingsJsonContext.Default.AppSettings);
            await File.WriteAllTextAsync(SettingsFile, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
        }
    }

    public bool IsAuthenticated =>
        !string.IsNullOrEmpty(Data.ServerUrl) &&
        !string.IsNullOrEmpty(Data.RefreshToken);

    public bool IsRegistered =>
        IsAuthenticated && !string.IsNullOrEmpty(Data.WebhookId);
}
