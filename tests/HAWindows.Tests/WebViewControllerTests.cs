using HAWindows.Helpers;
using HAWindows.Services;
using HAWindows.ViewModels;
using HAWindows.WebView;
using Microsoft.Web.WebView2.Core;
using Xunit;

namespace HAWindows.Tests;

public class WebViewControllerTests : IDisposable
{
    private readonly string _tempDir;

    public WebViewControllerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.WebViewTests.{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    private sealed class FakeNavigationService : INavigationService
    {
        public bool NavigatedToDashboard { get; private set; }
        public void NavigateToSetup() { }
        public void NavigateToAddServer() { }
        public void NavigateToDashboard() => NavigatedToDashboard = true;
        public void NavigateToSensors() { }
        public void NavigateToSettings() { }
        public void NavigateToTroubleshooting() { }
        public Task SwitchServerAsync(string serverId) => Task.CompletedTask;
        public Task RemoveServerAsync(string serverId) => Task.CompletedTask;
        public Task DisconnectAsync() => Task.CompletedTask;
    }

    private sealed class FakeDashboardHost : IDashboardWebViewHost
    {
        public KioskEnvironmentState KioskState { get; set; } = KioskEnvironmentState.NormalDesktop;
        public int StatusChangedCount { get; private set; }
        public bool? AppliedDarkTheme { get; private set; }
        public bool OpenSettingsCalled { get; private set; }
        public bool? FullscreenSet { get; private set; }
        public bool FullscreenToggled { get; private set; }
        public (string? PipelineId, bool StartListening)? AssistOpened { get; private set; }
        public bool DisconnectRequested { get; private set; }

        public Task<CoreWebView2?> EnsureCoreWebView2Async(CoreWebView2Environment? environment) =>
            Task.FromResult<CoreWebView2?>(null);
        public void CloseWebViewControl() { }
        public void OnStatusChanged() => StatusChangedCount++;
        public void OnApplyHomeAssistantTheme(bool isDark) => AppliedDarkTheme = isDark;
        public void OnNavigateToSetup() { }
        public void OnOpenSettings() => OpenSettingsCalled = true;
        public void OnSetFullscreen(bool enabled) => FullscreenSet = enabled;
        public void OnToggleFullscreen() => FullscreenToggled = true;
        public void OnOpenAssist(string? pipelineId, bool startListening) => AssistOpened = (pipelineId, startListening);
        public Task OnDisconnectRequestedAsync()
        {
            DisconnectRequested = true;
            return Task.CompletedTask;
        }
        public Task<bool> OnConfirmExternalLinkAsync(Uri externalUri) => Task.FromResult(true);
        public void OnShowUntrustedCertificateError(string title, string guidance) { }
    }

    private sealed class FakeOAuthHost : IOAuthWebViewHost
    {
        public int ViewStateChangedCount { get; private set; }
        public void OnViewStateChanged() => ViewStateChangedCount++;
    }

    [Fact]
    public void ProcessRecoveryTracker_AppliesExponentialBackoffAndResetsAfterWindow()
    {
        var tracker = new WebViewProcessRecoveryTracker(maxAttempts: 3);
        var t0 = new DateTimeOffset(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        Assert.Equal(TimeSpan.FromSeconds(1), tracker.RecordFailure(t0));
        Assert.Equal(TimeSpan.FromSeconds(2), tracker.RecordFailure(t0.AddSeconds(10)));
        Assert.Equal(TimeSpan.FromSeconds(4), tracker.RecordFailure(t0.AddSeconds(20)));
        Assert.Null(tracker.RecordFailure(t0.AddSeconds(30)));

        // After 5+ minutes without failure, counter resets
        Assert.Equal(TimeSpan.FromSeconds(1), tracker.RecordFailure(t0.AddMinutes(6)));
        Assert.Equal(1, tracker.ConsecutiveFailures);
    }

    [Fact]
    public async Task DashboardWebViewController_IgnoresUntrustedOriginsAndRoutesExternalBusMessages()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.example.local:8123";
        settings.Data.RefreshToken = "ref";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(settings, handler);
        using var api = new HaApiService(settings, tokenSvc, handler);
        var logger = new AppLogger(paths);
        var webhook = new WebhookService(settings, api, logger);
        var quickControls = new QuickControlsService(settings, webhook, api, logger);
        var vm = new DashboardViewModel(settings, tokenSvc);
        var host = new FakeDashboardHost();
        using var controller = new DashboardWebViewController(
            vm, settings, quickControls, paths, new ImmediateDispatcher(), logger, host);

        var executedScripts = new List<string>();
        bool cacheCleared = false;

        Task<string?> Exec(string script)
        {
            executedScripts.Add(script);
            if (script == ExternalBusProtocol.DetectThemeDarkModeScript)
                return Task.FromResult<string?>("true");
            return Task.FromResult<string?>(null);
        }

        const string trustedUrl = "https://ha.example.local:8123/lovelace/0";

        // 1. Untrusted origin must be ignored
        await controller.HandleWebMessageCoreAsync(
            "https://evil.example.com/",
            """{"type":"externalBus","payload":{"type":"config_screen/show"}}""",
            () => trustedUrl,
            Exec,
            () => { cacheCleared = true; return Task.CompletedTask; });
        Assert.False(host.OpenSettingsCalled);
        Assert.Empty(executedScripts);

        // 2. config/get returns serialized response script
        await controller.HandleWebMessageCoreAsync(
            trustedUrl,
            """{"type":"externalBus","payload":{"id":7,"type":"config/get"}}""",
            () => trustedUrl,
            Exec,
            () => Task.CompletedTask);
        Assert.Contains(executedScripts, s => s.Contains("hasSettingsScreen", StringComparison.Ordinal));

        // 3. config_screen/show, kiosk_mode, assist/show, reload_and_clear_cache
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"config_screen/show"}}""", () => trustedUrl, Exec, () => Task.CompletedTask);
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"kiosk_mode/set","payload":{"enabled":true}}}""", () => trustedUrl, Exec, () => Task.CompletedTask);
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"kiosk_mode/toggle"}}""", () => trustedUrl, Exec, () => Task.CompletedTask);
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"assist/show","payload":{"pipeline_id":"p1","start_listening":true}}}""", () => trustedUrl, Exec, () => Task.CompletedTask);
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"frontend/reload_and_clear_cache"}}""", () => trustedUrl, Exec, () => { cacheCleared = true; return Task.CompletedTask; });

        Assert.True(host.OpenSettingsCalled);
        Assert.True(host.FullscreenSet);
        Assert.True(host.FullscreenToggled);
        Assert.Equal(("p1", true), host.AssistOpened);
        Assert.True(cacheCleared);

        // 4. frontend/loaded marks VM loaded and detects dark theme
        await controller.HandleWebMessageCoreAsync(trustedUrl, """{"type":"externalBus","payload":{"type":"frontend/loaded"}}""", () => trustedUrl, Exec, () => Task.CompletedTask);
        Assert.True(vm.IsFrontendLoaded);
        Assert.True(host.AppliedDarkTheme);

        // 5. entity/add_to adds quick control and sends ack
        await controller.HandleWebMessageCoreAsync(
            trustedUrl,
            """{"type":"externalBus","payload":{"id":9,"type":"entity/add_to","payload":{"entity_id":"light.desk","app_payload":"tray"}}}""",
            () => trustedUrl,
            Exec,
            () => Task.CompletedTask);
        Assert.Contains(quickControls.GetActions(), a => a.EntityId == "light.desk");
        Assert.Contains(executedScripts, s => s.Contains("\"id\":9", StringComparison.Ordinal));

        // 6. revokeExternalAuth blocked in kiosk lockdown, allowed on normal desktop
        const string revokeMsg = """{"type":"revokeExternalAuth","callback":"externalAuthRevokeToken"}""";
        host.KioskState = new KioskEnvironmentState(IsCliFlagSet: true, false, false, false);
        await controller.HandleWebMessageCoreAsync(trustedUrl, revokeMsg, () => trustedUrl, Exec, () => Task.CompletedTask);
        Assert.False(host.DisconnectRequested);

        host.KioskState = KioskEnvironmentState.NormalDesktop;
        await controller.HandleWebMessageCoreAsync(trustedUrl, revokeMsg, () => trustedUrl, Exec, () => Task.CompletedTask);
        Assert.True(host.DisconnectRequested);
    }

    [Fact]
    public async Task DashboardWebViewController_PendingExternalCommand_CompletesOnResultAndTimesOutOtherwise()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();
        settings.Data.ServerUrl = "https://ha.example.local:8123";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(settings, handler);
        using var api = new HaApiService(settings, tokenSvc, handler);
        var logger = new AppLogger(paths);
        var webhook = new WebhookService(settings, api, logger);
        var quickControls = new QuickControlsService(settings, webhook, api, logger);
        var vm = new DashboardViewModel(settings, tokenSvc);
        var host = new FakeDashboardHost();
        using var controller = new DashboardWebViewController(
            vm, settings, quickControls, paths, new ImmediateDispatcher(), logger, host);

        const string trustedUrl = "https://ha.example.local:8123/lovelace/0";

        // Command acknowledged via externalBus result message
        var ackTask = controller.SendExternalCommandCoreAsync(
            42,
            ExternalBusProtocol.SerializeNavigateCommand(42, "/config"),
            _ => Task.CompletedTask,
            TimeSpan.FromSeconds(2));

        await controller.HandleWebMessageCoreAsync(
            trustedUrl,
            """{"type":"externalBus","payload":{"id":42,"type":"result","success":true}}""",
            () => trustedUrl,
            _ => Task.FromResult<string?>(null),
            () => Task.CompletedTask);

        Assert.True(await ackTask);

        // Command without result times out cleanly
        var timedOut = await controller.SendExternalCommandCoreAsync(
            43,
            ExternalBusProtocol.SerializeNavigateCommand(43, "/config"),
            _ => Task.CompletedTask,
            TimeSpan.FromMilliseconds(30));
        Assert.False(timedOut);
    }

    [Fact]
    public async Task OAuthWebViewController_IgnoresNonCallbacksAndHandlesCallbackRedirect()
    {
        var paths = new AppStoragePaths(_tempDir);
        var settings = new SettingsService(paths);
        await settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath.EndsWith("/auth/providers", StringComparison.Ordinal))
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"providers":[{"type":"homeassistant"}]}"""));
            if (req.RequestUri.AbsolutePath.EndsWith("/auth/token", StringComparison.Ordinal))
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"at","refresh_token":"rt","token_type":"Bearer","expires_in":1800}"""));
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"webhook_id":"wh-oauth","secret":"sec"}"""));
        });

        using var tokenSvc = new TokenService(settings, handler);
        using var api = new HaApiService(settings, tokenSvc, handler);
        var webhook = new WebhookService(settings, api);
        var reg = new RegistrationService(settings, api, webhook);
        var nav = new FakeNavigationService();
        var vm = new SetupViewModel(
            tokenSvc,
            reg,
            nav,
            (_, _) => Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"providers":[{"type":"homeassistant"}]}""")),
            settings: settings)
        {
            ServerUrl = "https://ha.example.local:8123",
        };

        var authUrl = await vm.ValidateAndBuildAuthUrlAsync();
        Assert.NotNull(authUrl);
        var stateParam = System.Web.HttpUtility.ParseQueryString(new Uri(authUrl!).Query)["state"];
        Assert.False(string.IsNullOrEmpty(stateParam));

        var host = new FakeOAuthHost();
        using var controller = new OAuthWebViewController(vm, host);

        // Non-callback navigation is not intercepted
        bool cancelled = false;
        Assert.False(await controller.HandleNavigationStartingAsync("https://ha.example.local:8123/auth/authorize", () => cancelled = true));
        Assert.False(cancelled);

        var callbackBase = SetupViewModel.OAuthCallbackUri.AbsoluteUri;

        // Callback with mismatched state cancels navigation and opens error
        Assert.True(await controller.HandleNavigationStartingAsync(
            $"{callbackBase}?code=abc&state=wrong-state",
            () => cancelled = true));
        Assert.True(cancelled);
        Assert.True(vm.IsErrorOpen);

        // Start a fresh auth attempt (state is single-use) and verify valid callback completes auth
        var authUrl2 = await vm.ValidateAndBuildAuthUrlAsync();
        Assert.NotNull(authUrl2);
        var validState = System.Web.HttpUtility.ParseQueryString(new Uri(authUrl2!).Query)["state"];

        cancelled = false;
        Assert.True(await controller.HandleNavigationStartingAsync(
            $"{callbackBase}?code=good-code&state={Uri.EscapeDataString(validState!)}",
            () => cancelled = true));
        Assert.True(cancelled);
        Assert.True(nav.NavigatedToDashboard);
        Assert.True(host.ViewStateChangedCount >= 2);
    }
}
