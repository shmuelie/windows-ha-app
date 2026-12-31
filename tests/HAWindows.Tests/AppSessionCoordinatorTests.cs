using System.Net;
using System.Text.Json;
using HAWindows.DependencyInjection;
using HAWindows.Models;
using HAWindows.Sensors;
using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace HAWindows.Tests;

public class AppSessionCoordinatorTests : IDisposable
{
    private readonly string _tempDir;

    public AppSessionCoordinatorTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.SessionTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class StubNotificationHandler : INotificationHandler
    {
        public void ShowNotification(JsonElement eventData) { }
    }

    private sealed class StubUiDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    private sealed class StubDialogService : IDialogService
    {
        public Task ShowMessageAsync(string title, string message, string closeButtonText = "OK") => Task.CompletedTask;
        public Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText = "Cancel") => Task.FromResult(true);
    }

    private sealed class StubStartupTaskService : IStartupTaskService
    {
        public Task<AppStartupTaskState> GetStateAsync() => Task.FromResult(AppStartupTaskState.Disabled);
        public Task<AppStartupTaskState> SetEnabledAsync(bool enabled) => Task.FromResult(AppStartupTaskState.Disabled);
    }

    private sealed class StubNavigationService : INavigationService
    {
        public void NavigateToSetup() { }
        public void NavigateToAddServer() { }
        public void NavigateToDashboard() { }
        public void NavigateToSensors() { }
        public void NavigateToSettings() { }
        public void NavigateToTroubleshooting() { }
        public Task SwitchServerAsync(string serverId) => Task.CompletedTask;
        public Task RemoveServerAsync(string serverId) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
    }

    private sealed class StubThemeService : IThemeService
    {
        public void ApplyTheme(string theme) { }
    }

    private sealed class StubAppNotificationService : IAppNotificationService
    {
        public NotificationDeliveryResult ShowSimpleNotification(string title, string message) => new(true);
    }

    private sealed class StubTroubleshootingPlatformService : ITroubleshootingPlatformService
    {
        public void CopyToClipboard(string text) { }
        public Task<bool> ExportTextFileAsync(string suggestedFileName, string content) => Task.FromResult(true);
        public Task<bool> OpenFolderAsync(string path) => Task.FromResult(true);
        public Task<bool> ClearWebViewCacheAsync() => Task.FromResult(true);
        public Task<bool> ForceReRegisterAndSyncAsync() => Task.FromResult(true);
    }

    private AppSessionCoordinator CreateCoordinator(
        SettingsService settings,
        HttpMessageHandler httpHandler,
        AppLogger? logger = null)
    {
        var paths = new AppStoragePaths(_tempDir);
        var log = logger ?? new AppLogger(paths);
        var history = new NotificationHistoryService(paths);
        var appLock = new AppLockService(settings);
        var tokenService = new TokenService(settings, httpHandler);
        var api = new HaApiService(settings, tokenService, httpHandler);
        var webhook = new WebhookService(settings, api, log);
        var registration = new RegistrationService(settings, api, webhook);
        var sensorManager = new SensorManager(webhook, settings, [new AppVersionSensor()], log);
        var webSocket = new WebSocketService(settings, tokenService, log);
        var location = new LocationService(webhook, settings, log);
        var dynamicLighting = new DynamicLightingService(settings, log);

        return new AppSessionCoordinator(
            settings,
            history,
            log,
            appLock,
            tokenService,
            webhook,
            registration,
            sensorManager,
            webSocket,
            location,
            dynamicLighting);
    }

    [Fact]
    public void SharedDiExtensions_DesktopComposition_ResolvesAllServicesSensorsAndViewModels()
    {
        var services = new ServiceCollection();
        services.AddHAWindowsDesktopPlatform();
        // Override storage root to temp directory so test does not touch real %LocalAppData%
        services.AddSingleton<IAppStoragePaths>(new AppStoragePaths(_tempDir));
        services.AddHAWindowsCoreSensors();
        services.AddHAWindowsDesktopSensors();
        services.AddHAWindowsCore();
        services.AddSingleton<IUiDispatcher, StubUiDispatcher>();
        services.AddSingleton<IDialogService, StubDialogService>();
        services.AddSingleton<IStartupTaskService, StubStartupTaskService>();
        services.AddSingleton<INavigationService, StubNavigationService>();
        services.AddSingleton<IThemeService, StubThemeService>();
        services.AddSingleton<IAppNotificationService, StubAppNotificationService>();
        services.AddSingleton<ITroubleshootingPlatformService, StubTroubleshootingPlatformService>();
        services.AddHAWindowsViewModels();

        using var provider = services.BuildServiceProvider();

        var coordinator = provider.GetRequiredService<AppSessionCoordinator>();
        Assert.Equal(40, coordinator.SensorManager.AllSensors.Count);

        Assert.NotNull(provider.GetRequiredService<SetupViewModel>());
        Assert.NotNull(provider.GetRequiredService<DashboardViewModel>());
        Assert.NotNull(provider.GetRequiredService<SensorsViewModel>());
        Assert.NotNull(provider.GetRequiredService<SensorDetailViewModel>());
        Assert.NotNull(provider.GetRequiredService<NotificationHistoryViewModel>());
        Assert.NotNull(provider.GetRequiredService<AssistViewModel>());
        Assert.NotNull(provider.GetRequiredService<QuickControlsViewModel>());
        Assert.NotNull(provider.GetRequiredService<SettingsViewModel>());
        Assert.NotNull(provider.GetRequiredService<TroubleshootingViewModel>());
    }

    [Fact]
    public void SharedDiExtensions_CoreOnlyComposition_Resolves19AppContainerSensors()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAppStoragePaths>(new AppStoragePaths(_tempDir));
        services.AddHAWindowsCoreSensors();
        services.AddHAWindowsCore(CoreSensorCatalog.SensorIds);

        using var provider = services.BuildServiceProvider();

        var sensorManager = provider.GetRequiredService<SensorManager>();
        Assert.Equal(19, sensorManager.AllSensors.Count);
        Assert.NotNull(provider.GetRequiredService<AppSessionCoordinator>());
    }

    [Fact]
    public async Task InitializeAsync_LoadsSettingsAndRegistersSecretsForRedaction()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.local:8123";
        settings.Data.AccessToken = "secret-tok-alpha";
        settings.Data.RefreshToken = "secret-ref-beta";
        settings.Data.WebhookId = "secret-wh-gamma";
        await settings.SaveAsync();

        var reloaded = new SettingsService(paths);
        var logger = new AppLogger(paths);
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        var coordinator = CreateCoordinator(reloaded, handler, logger);

        await coordinator.InitializeAsync();
        logger.Info("Test", "Leaked secret-tok-alpha and secret-ref-beta and secret-wh-gamma");

        var text = logger.FormatExportText();
        Assert.DoesNotContain("secret-tok-alpha", text);
        Assert.DoesNotContain("secret-ref-beta", text);
        Assert.DoesNotContain("secret-wh-gamma", text);
        Assert.Contains("[REDACTED]", text);

        await coordinator.ShutdownAsync();
    }

    [Fact]
    public async Task StartAuthenticatedSessionAsync_WhenUnauthenticated_ReturnsNotAuthenticated()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        var coordinator = CreateCoordinator(settings, handler);

        var result = await coordinator.StartAuthenticatedSessionAsync(new StubNotificationHandler());
        Assert.Equal(SessionStartStatus.NotAuthenticated, result.Status);

        await coordinator.ShutdownAsync();
    }

    [Fact]
    public async Task StartAuthenticatedSessionAsync_WhenRegistrationFails_ReturnsRegistrationFailed()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.local:8123";
        settings.Data.RefreshToken = "ref-token";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        var coordinator = CreateCoordinator(settings, handler);

        var result = await coordinator.StartAuthenticatedSessionAsync(new StubNotificationHandler());
        Assert.Equal(SessionStartStatus.RegistrationFailed, result.Status);

        await coordinator.ShutdownAsync();
    }

    [Fact]
    public async Task SwitchRemoveAndDisconnect_CoordinateSettingsAndTeardown()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.Servers.Add(new ServerProfile
        {
            Id = "srv-1",
            Name = "Home",
            ServerUrl = "https://home.local:8123",
            RefreshToken = "ref-1",
            WebhookId = "wh-1",
        });
        settings.Data.Servers.Add(new ServerProfile
        {
            Id = "srv-2",
            Name = "Cabin",
            ServerUrl = "https://cabin.local:8123",
            RefreshToken = "ref-2",
            WebhookId = "wh-2",
        });
        await settings.SwitchActiveServerAsync("srv-1");

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        var coordinator = CreateCoordinator(settings, handler);

        Assert.True(await coordinator.SwitchServerAsync("srv-2"));
        Assert.Equal("srv-2", settings.Data.ActiveServerId);

        // Removing inactive server returns WasActive = false
        var removeInactive = await coordinator.RemoveServerAsync("srv-1");
        Assert.True(removeInactive.Removed);
        Assert.False(removeInactive.WasActive);
        Assert.True(removeInactive.RemainsAuthenticated);

        // Removing last active server leaves unauthenticated
        var removeLast = await coordinator.RemoveServerAsync("srv-2");
        Assert.True(removeLast.Removed);
        Assert.True(removeLast.WasActive);
        Assert.False(removeLast.RemainsAuthenticated);

        // ShutdownAsync is idempotent
        await coordinator.ShutdownAsync();
        await coordinator.ShutdownAsync();
    }

    [Fact]
    public async Task HandleRegistrationExpiredAsync_WhenReRegistrationFails_ReturnsFailed()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.local:8123";
        settings.Data.RefreshToken = "ref-token";
        settings.Data.WebhookId = "old-wh";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));
        var coordinator = CreateCoordinator(settings, handler);

        var result = await coordinator.HandleRegistrationExpiredAsync(new StubNotificationHandler());
        Assert.NotNull(result);
        Assert.Equal(RegistrationRecoveryStatus.Failed, result!.Status);

        await coordinator.ShutdownAsync();
    }
}
