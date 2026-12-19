using System.IO;
using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages persistent application settings stored as JSON in the local app data folder.
/// </summary>
public sealed class SettingsService
{
    private static readonly string DefaultSettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HAWindows");

    private readonly string _settingsFolder;
    private readonly string _settingsFile;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public SettingsService(string? settingsFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(settingsFilePath))
        {
            _settingsFile = settingsFilePath;
            _settingsFolder = Path.GetDirectoryName(settingsFilePath) ?? DefaultSettingsFolder;
        }
        else
        {
            _settingsFolder = DefaultSettingsFolder;
            _settingsFile = Path.Combine(DefaultSettingsFolder, "settings.json");
        }
    }

    public AppSettings Data { get; private set; } = new();

    public async Task LoadAsync()
    {
        bool needsSave = false;

        await _ioLock.WaitAsync();
        try
        {
            if (File.Exists(_settingsFile))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(_settingsFile);
                    Data = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
                }
                catch (JsonException ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Corrupt settings file, resetting to defaults: {ex.Message}");
                    try
                    {
                        File.Copy(_settingsFile, _settingsFile + ".corrupt", overwrite: true);
                    }
                    catch { }
                    Data = new AppSettings();
                    needsSave = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to read settings file: {ex.Message}");
                    Data = new AppSettings();
                }
            }

            Data.EnabledSensors ??= new Dictionary<string, bool>();
            foreach (var (sensorId, defaultEnabled) in AppSettings.CreateDefaultEnabledSensors())
            {
                if (!Data.EnabledSensors.ContainsKey(sensorId))
                {
                    Data.EnabledSensors[sensorId] = defaultEnabled;
                    needsSave = true;
                }
            }

            if (string.IsNullOrEmpty(Data.DeviceId))
            {
                Data.DeviceId = Guid.NewGuid().ToString("N");
                needsSave = true;
            }

            if (needsSave)
            {
                await SaveUnlockedAsync();
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task SaveAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            await SaveUnlockedAsync();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task SaveUnlockedAsync()
    {
        string? tempFile = null;
        try
        {
            Directory.CreateDirectory(_settingsFolder);
            var json = JsonSerializer.Serialize(Data, SettingsJsonContext.Default.AppSettings);
            tempFile = Path.Combine(_settingsFolder, $"{Path.GetFileName(_settingsFile)}.{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(tempFile, json);
            File.Move(tempFile, _settingsFile, overwrite: true);
            tempFile = null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
        }
        finally
        {
            if (tempFile != null)
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }

    public bool IsAuthenticated =>
        !string.IsNullOrEmpty(Data.ServerUrl) &&
        !string.IsNullOrEmpty(Data.RefreshToken);

    public bool IsRegistered =>
        IsAuthenticated && !string.IsNullOrEmpty(Data.WebhookId);
}
