using System.Net;
using System.Text.Json;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class ViewModelTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    private sealed class StubAppInfo(string version, string appName = "HA Windows") : IAppInfoProvider
    {
        public string AppName => appName;
        public string Version => version;
    }

    private sealed class FakeDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; } = true;
        public List<(string Title, string Message)> Messages { get; } = new();

        public Task ShowMessageAsync(string title, string message, string closeButtonText = "OK")
        {
            Messages.Add((title, message));
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string message, string primaryButtonText, string closeButtonText = "Cancel")
        {
            Messages.Add((title, message));
            return Task.FromResult(ConfirmResult);
        }
    }

    private sealed class FakeStartupTaskService : IStartupTaskService
    {
        public AppStartupTaskState State { get; set; } = AppStartupTaskState.Disabled;
        public Task<AppStartupTaskState> GetStateAsync() => Task.FromResult(State);

        public Task<AppStartupTaskState> SetEnabledAsync(bool enabled)
        {
            State = enabled ? AppStartupTaskState.Enabled : AppStartupTaskState.Disabled;
            return Task.FromResult(State);
        }
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public List<string> Events { get; } = new();
        public void NavigateToSetup() => Events.Add("setup");
        public void NavigateToAddServer() => Events.Add("add-server");
        public void NavigateToDashboard() => Events.Add("dashboard");
        public void NavigateToSensors() => Events.Add("sensors");
        public void NavigateToSettings() => Events.Add("settings");
        public void NavigateToTroubleshooting() => Events.Add("troubleshooting");
        public Task SwitchServerAsync(string serverId) { Events.Add($"switch:{serverId}"); return Task.CompletedTask; }
        public Task RemoveServerAsync(string serverId) { Events.Add($"remove:{serverId}"); return Task.CompletedTask; }
        public Task DisconnectAsync() { Events.Add("disconnect"); return Task.CompletedTask; }
    }

    private sealed class FakeNotificationService : IAppNotificationService
    {
        public List<(string Title, string Message)> Sent { get; } = new();
        public NotificationDeliveryResult NextResult { get; set; } = new(true);

        public NotificationDeliveryResult ShowSimpleNotification(string title, string message)
        {
            Sent.Add((title, message));
            return NextResult;
        }
    }

    private sealed class FakeThemeService : IThemeService
    {
        public string? LastTheme { get; private set; }
        public void ApplyTheme(string theme) => LastTheme = theme;
    }

    [Fact]
    public async Task RegistrationService_UsesInjectedAppInfoVersion()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","expires_in":1800,"token_type":"Bearer"}"""));

            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"webhook_id":"wh-1"}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var regService = new RegistrationService(scope.Settings, api, webhook, new StubAppInfo("2.4.7"));

        Assert.True(await regService.RegisterDeviceAsync());

        var regBody = handler.Requests.Last().Body!;
        using var doc = JsonDocument.Parse(regBody);
        Assert.Equal("2.4.7", doc.RootElement.GetProperty("app_version").GetString());
    }

    [Fact]
    public async Task SensorsViewModel_LoadsFiltersAndTogglesAll()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var manager = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        var vm = new SensorsViewModel(manager, new ImmediateDispatcher());
        await vm.InitializeAsync();

        var expectedTotal = manager.AllSensors.Count;
        Assert.Equal(expectedTotal, vm.FilteredSensors.Count);

        vm.ApplyFilter("battery");
        Assert.Equal(5, vm.FilteredSensors.Count);
        Assert.All(vm.FilteredSensors, s => Assert.True(
            s.UniqueId.Contains("battery", StringComparison.OrdinalIgnoreCase) ||
            s.Category.Contains("battery", StringComparison.OrdinalIgnoreCase)));

        vm.ApplyFilter("");
        Assert.Equal(expectedTotal, vm.FilteredSensors.Count);

        await vm.DisableAllCommand.ExecuteAsync(null);
        Assert.All(vm.FilteredSensors, s => Assert.False(s.IsEnabled));
        Assert.False(manager.IsSensorEnabled("battery_level"));

        await vm.EnableAllCommand.ExecuteAsync(null);
        Assert.All(vm.FilteredSensors, s => Assert.True(s.IsEnabled));
        Assert.True(manager.IsSensorEnabled("battery_level"));
    }

    [Fact]
    public async Task SettingsViewModel_ExposesDynamicVersionStartupStatesThemeAndDisconnect()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "https://ha.example.com";
        scope.Settings.Data.WebhookId = "abcdefgh1234";
        await scope.Settings.SaveAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var manager = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);
        var location = new LocationService(webhook, scope.Settings);
        var notifications = new FakeNotificationService();
        var startup = new FakeStartupTaskService { State = AppStartupTaskState.DisabledByUser };
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var nav = new FakeNavigationService();
        var theme = new FakeThemeService();

        var vm = new SettingsViewModel(
            scope.Settings, manager, location, webhook, notifications,
            startup, dialogs, nav, new StubAppInfo("3.1.4"), theme);

        await vm.InitializeAsync();

        Assert.Equal("HA Windows v3.1.4", vm.AppVersionDisplay);
        Assert.Equal("••••••1234", vm.MaskedWebhookId);
        Assert.False(vm.IsStartOnBootEnabled);
        Assert.True(vm.HasStartupTaskStatus);

        await vm.SetAppThemeAsync("Dark");
        Assert.Equal("Dark", vm.AppTheme);
        Assert.Equal("Dark", scope.Settings.Data.AppTheme);
        Assert.Equal("Dark", theme.LastTheme);

        await vm.SetAppThemeAsync("homeassistant");
        Assert.Equal("HomeAssistant", vm.AppTheme);
        Assert.Equal("HomeAssistant", scope.Settings.Data.AppTheme);
        Assert.Equal("HomeAssistant", theme.LastTheme);

        await vm.SetSensorUpdateIntervalAsync(5);
        Assert.Equal(15, scope.Settings.Data.SensorUpdateIntervalSeconds);

        await vm.SaveHomeWifiSsidAsync("  MyHomeWifi  ");
        Assert.Equal("MyHomeWifi", scope.Settings.Data.HomeWifiSsid);

        vm.SendTestNotificationCommand.Execute(null);
        Assert.Single(notifications.Sent);
        Assert.True(vm.TestNotificationSucceeded);
        Assert.True(vm.HasTestNotificationStatus);
        Assert.Contains("Test notification sent", vm.TestNotificationStatusMessage);

        notifications.NextResult = new NotificationDeliveryResult(false, "Notifications are disabled for HA Windows in Windows Settings.");
        vm.SendTestNotificationCommand.Execute(null);
        Assert.False(vm.TestNotificationSucceeded);
        Assert.Contains("Windows Settings", vm.TestNotificationStatusMessage);

        await vm.DisconnectCommand.ExecuteAsync(null);
        Assert.Contains("disconnect", nav.Events);
    }

    [Fact]
    public async Task SetupViewModel_ValidatesUrlOAuthStateAndCompletesAuth()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","refresh_token":"ref-1","expires_in":1800,"token_type":"Bearer"}"""));

            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"webhook_id":"wh-setup"}"""));
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var reg = new RegistrationService(scope.Settings, api, webhook, new StubAppInfo("1.2.3"));
        var nav = new FakeNavigationService();

        var probedUrls = new List<string>();
        var vm = new SetupViewModel(
            tokenSvc,
            reg,
            nav,
            (probeUrl, _) =>
            {
                probedUrls.Add(probeUrl);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
            });

        vm.ServerUrl = "   ";
        Assert.Null(await vm.ValidateAndBuildAuthUrlAsync());
        Assert.True(vm.IsErrorOpen);
        Assert.Empty(probedUrls);

        vm.ServerUrl = "ha.local:8123/";
        var authUrl = await vm.ValidateAndBuildAuthUrlAsync();
        Assert.NotNull(authUrl);
        Assert.Equal("http://ha.local:8123/auth/providers", probedUrls.Last());
        Assert.Equal("http://ha.local:8123", vm.NormalizedServerUrl);
        Assert.Equal(SetupStep.OAuth, vm.CurrentStep);

        var authQuery = SetupViewModel.ParseQueryString(new Uri(authUrl!).Query);
        var state = authQuery["state"];

        // Wrong state rejected
        Assert.False(vm.TryValidateOAuthCallback(new Uri($"{SetupViewModel.OAuthCallbackUri}?code=abc&state=wrong"), out _));
        Assert.True(vm.IsErrorOpen);

        // Fresh valid state accepted
        authUrl = await vm.ValidateAndBuildAuthUrlAsync();
        state = SetupViewModel.ParseQueryString(new Uri(authUrl!).Query)["state"];
        Assert.True(vm.TryValidateOAuthCallback(new Uri($"{SetupViewModel.OAuthCallbackUri}?code=goodcode&state={state}"), out var code));
        Assert.Equal("goodcode", code);

        Assert.True(await vm.CompleteAuthAsync(code!, delayBeforeNavigate: false));
        Assert.Contains("dashboard", nav.Events);
    }

    [Fact]
    public async Task SetupViewModel_ShowsHttpStatusErrorWhenProbeFails()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var reg = new RegistrationService(scope.Settings, api, webhook, new StubAppInfo("1.2.3"));
        var nav = new FakeNavigationService();

        string? probedUrl = null;
        var vm = new SetupViewModel(
            tokenSvc,
            reg,
            nav,
            (url, _) =>
            {
                probedUrl = url;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
            });

        vm.ServerUrl = "https://ha.example.com";
        var authUrl = await vm.ValidateAndBuildAuthUrlAsync();

        Assert.Null(authUrl);
        Assert.Equal("https://ha.example.com/auth/providers", probedUrl);
        Assert.True(vm.IsErrorOpen);
        Assert.Contains("HTTP 502", vm.ErrorMessage);
        Assert.Equal(SetupStep.ServerEntry, vm.CurrentStep);
    }

    [Fact]
    public void DashboardViewModel_ResolvesOriginsAndHomeWifiFallback()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RemoteUiUrl = "https://remote.ui.nabu.casa";
        scope.Settings.Data.HomeWifiSsid = "HomeNet";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);

        var awayVm = new DashboardViewModel(scope.Settings, tokenSvc, _ => false, new StubAppInfo("2.5.0"));
        Assert.Equal("https://remote.ui.nabu.casa", awayVm.ResolveDashboardBaseUrl());
        Assert.Equal("2.5.0", awayVm.CreateConfigResponse(1).Result.AppVersion);

        var homeVm = new DashboardViewModel(scope.Settings, tokenSvc, _ => true, new StubAppInfo("2.5.0"));
        Assert.Equal("http://ha.local:8123", homeVm.ResolveDashboardBaseUrl());

        Assert.True(homeVm.IsTrustedHaOrigin("http://ha.local:8123/lovelace/0"));
        Assert.True(homeVm.IsTrustedHaOrigin("https://remote.ui.nabu.casa/config"));
        Assert.False(homeVm.IsTrustedHaOrigin("https://evil.example.com/"));
        Assert.Equal("http://ha.local:8123/?external_auth=1", DashboardViewModel.BuildDashboardUrl("http://ha.local:8123"));
        Assert.True(DashboardViewModel.IsValidJsIdentifier("externalAuthSetToken"));
        Assert.False(DashboardViewModel.IsValidJsIdentifier("evil();alert(1)"));

        homeVm.OnNavigationStarted();
        Assert.True(homeVm.IsLoading);
        Assert.False(homeVm.IsFrontendLoaded);

        homeVm.OnNavigationCompleted(true);
        Assert.True(homeVm.IsLoading); // Waits for frontend/loaded (or fallback timeout)

        homeVm.OnFrontendLoaded();
        Assert.False(homeVm.IsLoading);
        Assert.True(homeVm.IsFrontendLoaded);
        Assert.Equal("Connected", homeVm.ConnectionStatus);
        Assert.False(homeVm.IsConnectionBannerOpen);

        homeVm.HandleConnectionStatus("disconnected");
        Assert.True(homeVm.IsDisconnected);
        Assert.True(homeVm.IsConnectionBannerOpen);
        Assert.Equal("Disconnected", homeVm.ConnectionStatus);

        homeVm.HandleConnectionStatus("connected");
        Assert.False(homeVm.IsDisconnected);
        Assert.False(homeVm.IsConnectionBannerOpen);
        Assert.Equal("Connected", homeVm.ConnectionStatus);

        homeVm.OnNavigationCompleted(false, "HostNameNotResolved");
        Assert.False(homeVm.IsLoading);
        Assert.True(homeVm.IsConnectionBannerOpen);
        Assert.Equal("Error: HostNameNotResolved", homeVm.ConnectionStatus);
    }
}
