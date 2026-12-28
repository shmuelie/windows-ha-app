using System.Text.Json;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir;

    public SettingsServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.Tests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    private string TempSettingsPath(string name = "settings.json") => Path.Combine(_tempDir, name);

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public async Task LoadAsync_EnsuresDeviceId()
    {
        var service = new SettingsService(TempSettingsPath());
        await service.LoadAsync();

        Assert.NotNull(service.Data);
        Assert.NotNull(service.Data.DeviceId);
        Assert.Equal(32, service.Data.DeviceId.Length);
    }

    [Fact]
    public async Task LoadAsync_TwoInstances_ProduceSameDeviceId()
    {
        var path = TempSettingsPath();
        var a = new SettingsService(path);
        await a.LoadAsync();

        var b = new SettingsService(path);
        await b.LoadAsync();

        Assert.Equal(a.Data.DeviceId, b.Data.DeviceId);
    }

    [Fact]
    public async Task LoadAsync_PartialEnabledSensors_BackfillsNewDefaultSensors()
    {
        var path = TempSettingsPath("partial.json");
        await File.WriteAllTextAsync(path, """
        {
          "deviceId": "existingdeviceid1234567890abcdef",
          "enabledSensors": {
            "battery_level": false
          }
        }
        """);

        var service = new SettingsService(path);
        await service.LoadAsync();

        Assert.False(service.Data.EnabledSensors["battery_level"]);
        Assert.Equal(AppSettings.CreateDefaultEnabledSensors().Count, service.Data.EnabledSensors.Count);
        Assert.True(service.Data.EnabledSensors["storage_free"]);
        Assert.True(service.Data.EnabledSensors["system_theme"]);
    }

    [Fact]
    public async Task LoadAsync_CorruptJson_BacksUpAndRecoversDefaults()
    {
        var path = TempSettingsPath("corrupt.json");
        await File.WriteAllTextAsync(path, "{not valid json!!!");

        var service = new SettingsService(path);
        await service.LoadAsync();

        Assert.True(File.Exists(path + ".corrupt"));
        Assert.NotNull(service.Data.DeviceId);
        Assert.Equal(AppSettings.CreateDefaultEnabledSensors().Count, service.Data.EnabledSensors.Count);

        var reloaded = JsonSerializer.Deserialize(await File.ReadAllTextAsync(path), SettingsJsonContext.Default.AppSettings);
        Assert.NotNull(reloaded);
        Assert.Equal(service.Data.DeviceId, reloaded!.DeviceId);
    }

    [Fact]
    public async Task SaveAsync_ConcurrentCalls_WriteValidJsonAtomically()
    {
        var path = TempSettingsPath("concurrent.json");
        var service = new SettingsService(path);
        await service.LoadAsync();

        var tasks = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            service.Data.SensorUpdateIntervalSeconds = 15 + i;
            await service.SaveAsync();
        }));

        await Task.WhenAll(tasks);

        var json = await File.ReadAllTextAsync(path);
        var restored = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings);
        Assert.NotNull(restored);
        Assert.InRange(restored!.SensorUpdateIntervalSeconds, 15, 34);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public void IsAuthenticated_FalseWhenNoCredentials()
    {
        var service = new SettingsService(TempSettingsPath());

        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public async Task IsAuthenticated_TrueWithCredentials()
    {
        var service = new SettingsService(TempSettingsPath());
        await service.LoadAsync();
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "test-refresh-token";

        Assert.True(service.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_RequiresWebhookId()
    {
        var service = new SettingsService(TempSettingsPath());
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "token";

        Assert.False(service.IsRegistered);

        service.Data.WebhookId = "wh123";
        Assert.True(service.IsRegistered);
    }

    [Fact]
    public void DefaultFeatureFlags_AreCorrect()
    {
        var settings = new AppSettings();

        Assert.True(settings.MinimizeToTray);
        Assert.False(settings.StartMinimized);
        Assert.False(settings.LocationTrackingEnabled);
        Assert.True(settings.NotificationsEnabled);
        Assert.Equal(60, settings.SensorUpdateIntervalSeconds);
    }

    [Fact]
    public async Task SaveAsync_EncryptsSecretsOnDisk_AndRoundTripsInMemory()
    {
        var path = TempSettingsPath("encrypted.json");
        var svc = new SettingsService(path, Helpers.DpapiSecretProtector.Instance);
        await svc.LoadAsync();
        svc.Data.ServerUrl = "http://ha.local:8123";
        svc.Data.AccessToken = "secret-access-token-123";
        svc.Data.RefreshToken = "secret-refresh-token-456";
        svc.Data.WebhookId = "secret-webhook-id-789";
        svc.Data.WebhookSecret = "secret-webhook-key-000";
        await svc.SaveAsync();

        var rawJson = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("secret-access-token-123", rawJson);
        Assert.DoesNotContain("secret-refresh-token-456", rawJson);
        Assert.DoesNotContain("secret-webhook-id-789", rawJson);
        Assert.DoesNotContain("secret-webhook-key-000", rawJson);
        Assert.Contains("dpapi:", rawJson);

        var reloaded = new SettingsService(path, Helpers.DpapiSecretProtector.Instance);
        await reloaded.LoadAsync();
        Assert.Equal("secret-access-token-123", reloaded.Data.AccessToken);
        Assert.Equal("secret-refresh-token-456", reloaded.Data.RefreshToken);
        Assert.Equal("secret-webhook-id-789", reloaded.Data.WebhookId);
        Assert.Equal("secret-webhook-key-000", reloaded.Data.WebhookSecret);
    }

    [Fact]
    public async Task LoadAsync_MigratesLegacyPlaintextSecretsToDpapi()
    {
        var path = TempSettingsPath("legacy.json");
        await File.WriteAllTextAsync(path, """
        {
          "deviceId": "existingdeviceid1234567890abcdef",
          "serverUrl": "http://ha.local:8123",
          "refreshToken": "legacy-plaintext-refresh",
          "webhookId": "legacy-plaintext-webhook"
        }
        """);

        var svc = new SettingsService(path, Helpers.DpapiSecretProtector.Instance);
        await svc.LoadAsync();

        Assert.Equal("legacy-plaintext-refresh", svc.Data.RefreshToken);
        Assert.Equal("legacy-plaintext-webhook", svc.Data.WebhookId);

        var migratedJson = await File.ReadAllTextAsync(path);
        Assert.DoesNotContain("legacy-plaintext-refresh", migratedJson);
        Assert.DoesNotContain("legacy-plaintext-webhook", migratedJson);
        Assert.Contains("dpapi:", migratedJson);
    }
}
