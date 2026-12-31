using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class SecurityTests
{
    private sealed class FakeLockVerifier : IAppLockVerifier
    {
        public AppLockAvailability Availability { get; set; } = AppLockAvailability.Available;
        public bool VerifyResult { get; set; } = true;
        public int VerifyCalls { get; private set; }

        public Task<AppLockAvailability> CheckAvailabilityAsync() => Task.FromResult(Availability);

        public Task<bool> RequestVerificationAsync(string message)
        {
            VerifyCalls++;
            return Task.FromResult(VerifyResult);
        }
    }

    [Fact]
    public void ClientCertificateService_NormalizesThumbprintsAndBuildsGuidance()
    {
        Assert.Equal("A1B2C3D4E5", ClientCertificateService.NormalizeThumbprint("a1:b2 c3-d4 e5"));
        Assert.Null(ClientCertificateService.NormalizeThumbprint("   "));
        Assert.Null(ClientCertificateService.NormalizeThumbprint(null));

        var guidance = ClientCertificateService.BuildTrustedRootGuidance("ha.home.arpa", "CertificateAuthorityInvalid");
        Assert.Contains("ha.home.arpa", guidance);
        Assert.Contains("CertificateAuthorityInvalid", guidance);
        Assert.Contains("Trusted Root Certification Authorities", guidance);
    }

    [Fact]
    public async Task ServerProfile_PersistsClientCertificateThumbprintPerServer()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"HAWindows.Sec.{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "settings.json");
        try
        {
            var settings = new SettingsService(path);
            await settings.LoadAsync();
            settings.Data.ServerUrl = "https://home-a.local:8123";
            settings.Data.RefreshToken = "tok-a";
            settings.Data.ClientCertificateThumbprint = "AABBCCDD";
            await settings.SaveNewServerProfileAsync("Home A");

            settings.Data.ServerUrl = "https://home-b.local:8123";
            settings.Data.RefreshToken = "tok-b";
            settings.Data.ClientCertificateThumbprint = null;
            await settings.SaveNewServerProfileAsync("Home B");

            var idA = settings.Data.Servers.First(s => s.Name == "Home A").Id;
            var idB = settings.Data.Servers.First(s => s.Name == "Home B").Id;

            Assert.Null(settings.Data.ClientCertificateThumbprint);
            Assert.True(await settings.SwitchActiveServerAsync(idA));
            Assert.Equal("AABBCCDD", settings.Data.ClientCertificateThumbprint);

            Assert.True(await settings.SwitchActiveServerAsync(idB));
            Assert.Null(settings.Data.ClientCertificateThumbprint);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async Task AppLockService_EnforcesStartupInactivityMinimizeAndUnlock()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "https://ha.local:8123";
        scope.Settings.Data.RefreshToken = "refresh-token";
        scope.Settings.Data.AppLockEnabled = true;
        scope.Settings.Data.AppLockTimeoutMinutes = 5;

        var now = new DateTimeOffset(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);
        var verifier = new FakeLockVerifier { VerifyResult = false };
        var svc = new AppLockService(scope.Settings, verifier, () => now);

        svc.InitializeForStartup();
        Assert.True(svc.IsLocked);

        // Failed verification keeps app locked
        Assert.False(await svc.UnlockAsync());
        Assert.True(svc.IsLocked);

        // Successful verification unlocks
        verifier.VerifyResult = true;
        Assert.True(await svc.UnlockAsync());
        Assert.False(svc.IsLocked);

        // Before timeout -> stays unlocked
        now = now.AddMinutes(4);
        Assert.False(svc.EvaluateInactivityLock());
        Assert.False(svc.IsLocked);

        // At/past timeout -> locks
        now = now.AddMinutes(2);
        Assert.True(svc.EvaluateInactivityLock());
        Assert.True(svc.IsLocked);

        // Unlock again and test immediate lock on minimize (timeout = 0)
        Assert.True(await svc.UnlockAsync());
        scope.Settings.Data.AppLockTimeoutMinutes = 0;
        svc.OnWindowHiddenOrMinimized();
        Assert.True(svc.IsLocked);
    }

    [Fact]
    public async Task SettingsViewModel_RejectsAppLockWhenWindowsHelloUnavailable()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        var verifier = new FakeLockVerifier { Availability = AppLockAvailability.NotConfiguredForUser };
        var appLock = new AppLockService(scope.Settings, verifier);

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var sensorMgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);
        var loc = new LocationService(webhook, scope.Settings);

        var vm = new SettingsViewModel(
            scope.Settings, sensorMgr, loc, webhook,
            new StubNotificationService(), new StubStartupTaskService(),
            new StubDialogService(), new StubNavigationService(),
            new StubAppInfoProvider(), new StubThemeService(),
            appLock);

        await vm.InitializeAsync();
        Assert.Contains("not configured", vm.WindowsHelloStatus, StringComparison.OrdinalIgnoreCase);

        var result = await vm.SetAppLockEnabledAsync(true);
        Assert.False(result);
        Assert.False(scope.Settings.Data.AppLockEnabled);

        verifier.Availability = AppLockAvailability.Available;
        verifier.VerifyResult = true;
        Assert.True(await vm.SetAppLockEnabledAsync(true));
        Assert.True(scope.Settings.Data.AppLockEnabled);
    }

    private sealed class StubNotificationService : IAppNotificationService { public NotificationDeliveryResult ShowSimpleNotification(string title, string message) => new(true); }
    private sealed class StubStartupTaskService : IStartupTaskService { public Task<AppStartupTaskState> GetStateAsync() => Task.FromResult(AppStartupTaskState.Disabled); public Task<AppStartupTaskState> SetEnabledAsync(bool enabled) => Task.FromResult(AppStartupTaskState.Disabled); }
    private sealed class StubDialogService : IDialogService { public Task ShowMessageAsync(string title, string content, string closeButtonText = "OK") => Task.CompletedTask; public Task<bool> ConfirmAsync(string title, string content, string primaryButtonText, string closeButtonText = "Cancel") => Task.FromResult(true); }
    private sealed class StubNavigationService : INavigationService { public void NavigateToDashboard() { } public void NavigateToSensors() { } public void NavigateToSettings() { } public void NavigateToTroubleshooting() { } public void NavigateToSetup() { } public void NavigateToAddServer() { } public Task SwitchServerAsync(string serverId) => Task.CompletedTask; public Task RemoveServerAsync(string serverId) => Task.CompletedTask; public Task DisconnectAsync() => Task.CompletedTask; }
    private sealed class StubAppInfoProvider : IAppInfoProvider { public string Version => "1.0.0"; public string AppName => "HA Windows"; }
    private sealed class StubThemeService : IThemeService { public void ApplyTheme(string theme) { } }
}
