using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class SettingsServiceTests : IDisposable
{
    private readonly string _testDir;
    private readonly string _testFile;

    public SettingsServiceTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"HAWindows_Tests_{Guid.NewGuid():N}");
        _testFile = Path.Combine(_testDir, "settings.json");
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_testDir, true); } catch { }
    }

    [Fact]
    public async Task LoadAsync_NoFile_CreatesDefaults()
    {
        var service = new SettingsService();
        await service.LoadAsync();

        Assert.NotNull(service.Data);
        Assert.NotNull(service.Data.DeviceId);
        Assert.NotEmpty(service.Data.DeviceId);
        Assert.Null(service.Data.ServerUrl);
        Assert.Null(service.Data.RefreshToken);
        Assert.True(service.Data.MinimizeToTray);
        Assert.Equal(60, service.Data.SensorUpdateIntervalSeconds);
    }

    [Fact]
    public async Task LoadAsync_GeneratesDeviceId_OnFirstRun()
    {
        var service = new SettingsService();
        await service.LoadAsync();

        Assert.NotNull(service.Data.DeviceId);
        Assert.Equal(32, service.Data.DeviceId.Length); // GUID without hyphens
    }

    [Fact]
    public void IsAuthenticated_FalseWhenNoCredentials()
    {
        var service = new SettingsService();

        Assert.False(service.IsAuthenticated);
    }

    [Fact]
    public async Task IsAuthenticated_TrueWithCredentials()
    {
        var service = new SettingsService();
        await service.LoadAsync();
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "test-refresh-token";

        Assert.True(service.IsAuthenticated);
    }

    [Fact]
    public void IsRegistered_RequiresWebhookId()
    {
        var service = new SettingsService();
        service.Data.ServerUrl = "http://localhost:8123";
        service.Data.RefreshToken = "token";

        Assert.False(service.IsRegistered);

        service.Data.WebhookId = "wh123";
        Assert.True(service.IsRegistered);
    }

    [Fact]
    public void EnabledSensors_HasDefaults()
    {
        var settings = new AppSettings();

        Assert.True(settings.EnabledSensors.ContainsKey("battery_level"));
        Assert.True(settings.EnabledSensors.ContainsKey("cpu_usage"));
        Assert.True(settings.EnabledSensors.ContainsKey("memory_usage"));
        Assert.True(settings.EnabledSensors["battery_level"]);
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
}
