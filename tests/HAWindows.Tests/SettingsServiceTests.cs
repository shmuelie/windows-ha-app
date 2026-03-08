using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class SettingsServiceTests
{
    [Fact]
    public async Task LoadAsync_EnsuresDeviceId()
    {
        var service = new SettingsService();
        await service.LoadAsync();

        Assert.NotNull(service.Data);
        Assert.NotNull(service.Data.DeviceId);
        Assert.Equal(32, service.Data.DeviceId.Length);
    }

    [Fact]
    public async Task LoadAsync_TwoInstances_ProduceSameDeviceId()
    {
        var a = new SettingsService();
        await a.LoadAsync();

        var b = new SettingsService();
        await b.LoadAsync();

        Assert.Equal(a.Data.DeviceId, b.Data.DeviceId);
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
