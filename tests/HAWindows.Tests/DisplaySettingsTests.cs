using HAWindows.Helpers;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class DisplaySettingsTests
{
    [Fact]
    public void ExternalBusProtocol_ParsesKioskModeSetAndToggle()
    {
        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"kiosk_mode/set","payload":{"enabled":true}}}""",
            out var setMsg));
        var kioskSet = Assert.IsType<ExternalBusKioskModeSetMessage>(setMsg);
        Assert.True(kioskSet.Enabled);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"kiosk_mode/set","enabled":false}""",
            out var offMsg));
        Assert.False(Assert.IsType<ExternalBusKioskModeSetMessage>(offMsg).Enabled);

        Assert.True(ExternalBusProtocol.TryParse(
            """{"type":"externalBus","payload":{"type":"kiosk_mode/toggle"}}""",
            out var toggleMsg));
        Assert.IsType<ExternalBusKioskModeToggleMessage>(toggleMsg);

        var script = ExternalBusProtocol.BuildInjectionScript(["http://ha.local:8123"]);
        Assert.Contains("F11", script);
        Assert.Contains("kiosk_mode/toggle", script);
    }

    [Fact]
    public async Task SettingsService_PersistsDisplayAndKioskSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"HAWindows.Disp.{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var settings = new SettingsService(path);
            await settings.LoadAsync();

            settings.Data.PageZoomPercent = 125;
            settings.Data.LaunchInFullscreen = true;
            settings.Data.KeepScreenOn = true;
            settings.Data.RememberLastPage = false;
            settings.Data.LastVisitedPath = "/lovelace/kitchen";
            settings.Data.AutoRefreshOnResume = false;
            settings.Data.ConfirmExternalLinks = true;
            await settings.SaveAsync();

            var reloaded = new SettingsService(path);
            await reloaded.LoadAsync();

            Assert.Equal(125, reloaded.Data.PageZoomPercent);
            Assert.True(reloaded.Data.LaunchInFullscreen);
            Assert.True(reloaded.Data.KeepScreenOn);
            Assert.False(reloaded.Data.RememberLastPage);
            Assert.Equal("/lovelace/kitchen", reloaded.Data.LastVisitedPath);
            Assert.False(reloaded.Data.AutoRefreshOnResume);
            Assert.True(reloaded.Data.ConfirmExternalLinks);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task SettingsViewModel_ClampsZoomAndPersistsDisplayToggles()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var sensorMgr = new SensorManager(webhook, scope.Settings);
        var loc = new LocationService(webhook, scope.Settings);

        var vm = new SettingsViewModel(
            scope.Settings, sensorMgr, loc, webhook,
            new StubNotificationService(), new StubStartupTaskService(),
            new StubDialogService(), new StubNavigationService(),
            new StubAppInfoProvider(), new StubThemeService());

        await vm.InitializeAsync();
        await vm.SetPageZoomPercentAsync(300);
        Assert.Equal(200, vm.PageZoomPercent);
        await vm.SetPageZoomPercentAsync(10);
        Assert.Equal(50, vm.PageZoomPercent);

        await vm.SetLaunchInFullscreenAsync(true);
        await vm.SetKeepScreenOnAsync(true);
        await vm.SetRememberLastPageAsync(false);
        await vm.SetAutoRefreshOnResumeAsync(false);
        await vm.SetConfirmExternalLinksAsync(true);

        Assert.True(scope.Settings.Data.LaunchInFullscreen);
        Assert.True(scope.Settings.Data.KeepScreenOn);
        Assert.False(scope.Settings.Data.RememberLastPage);
        Assert.Null(scope.Settings.Data.LastVisitedPath);
        Assert.False(scope.Settings.Data.AutoRefreshOnResume);
        Assert.True(scope.Settings.Data.ConfirmExternalLinks);
    }

    private sealed class StubNotificationService : IAppNotificationService { public void ShowSimpleNotification(string title, string message) { } }
    private sealed class StubStartupTaskService : IStartupTaskService { public Task<AppStartupTaskState> GetStateAsync() => Task.FromResult(AppStartupTaskState.Disabled); public Task<AppStartupTaskState> SetEnabledAsync(bool enabled) => Task.FromResult(AppStartupTaskState.Disabled); }
    private sealed class StubDialogService : IDialogService { public Task ShowMessageAsync(string title, string content, string closeButtonText = "OK") => Task.CompletedTask; public Task<bool> ConfirmAsync(string title, string content, string primaryButtonText, string closeButtonText = "Cancel") => Task.FromResult(true); }
    private sealed class StubNavigationService : INavigationService { public void NavigateToDashboard() { } public void NavigateToSensors() { } public void NavigateToSettings() { } public void NavigateToTroubleshooting() { } public void NavigateToSetup() { } public void NavigateToAddServer() { } public Task SwitchServerAsync(string serverId) => Task.CompletedTask; public Task RemoveServerAsync(string serverId) => Task.CompletedTask; public Task DisconnectAsync() => Task.CompletedTask; }
    private sealed class StubAppInfoProvider : IAppInfoProvider { public string Version => "1.0.0"; public string AppName => "HA Windows"; }
    private sealed class StubThemeService : IThemeService { public void ApplyTheme(string theme) { } }
}
