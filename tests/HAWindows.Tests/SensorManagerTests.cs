using System.Net;
using System.Text.Json;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class SensorManagerTests
{
    private static void ConfigureRegistered(TempSettingsScope scope, params string[] enabledOnly)
    {
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "rt";
        scope.Settings.Data.WebhookId = "wh-1";
        foreach (var key in scope.Settings.Data.EnabledSensors.Keys.ToList())
        {
            scope.Settings.Data.EnabledSensors[key] = enabledOnly.Contains(key, StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task InitializeAsync_SyncsGetConfigDisabledState_AndRegistersOnlyEnabledSensors()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        ConfigureRegistered(scope, "current_user", "system_theme");

        var registeredIds = new List<string>();
        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            var type = doc.RootElement.GetProperty("type").GetString();
            if (type == "get_config")
            {
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""
                {
                  "entities": {
                    "system_theme": { "disabled": true }
                  }
                }
                """));
            }
            if (type == "register_sensor")
            {
                registeredIds.Add(doc.RootElement.GetProperty("data").GetProperty("unique_id").GetString()!);
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
            }
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        await mgr.InitializeAsync();

        Assert.False(mgr.IsSensorEnabled("system_theme"));
        Assert.True(mgr.IsSensorEnabled("current_user"));
        Assert.Equal(["current_user"], registeredIds);
    }

    [Fact]
    public async Task InitializeAsync_FailedRegisterSensor_IsNotCachedAsRegistered()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        ConfigureRegistered(scope, "current_user");

        int registerAttempts = 0;
        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            var type = doc.RootElement.GetProperty("type").GetString();
            if (type == "get_config")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
            if (type == "register_sensor")
            {
                var attempt = Interlocked.Increment(ref registerAttempts);
                return Task.FromResult(attempt == 1
                    ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                    : MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
            }
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"current_user":{"success":true}}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        await mgr.InitializeAsync();
        Assert.Equal(1, registerAttempts);

        // Next update cycle must retry register_sensor because attempt 1 failed
        await mgr.UpdateAllSensorsAsync();
        Assert.Equal(2, registerAttempts);
    }

    [Fact]
    public async Task UpdateAllSensorsAsync_HandlesIsDisabledAndNotRegisteredResponses()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        ConfigureRegistered(scope, "current_user", "system_theme");

        var registerCounts = new Dictionary<string, int>();
        int updateCalls = 0;

        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            var type = doc.RootElement.GetProperty("type").GetString();
            if (type == "get_config")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
            if (type == "register_sensor")
            {
                var id = doc.RootElement.GetProperty("data").GetProperty("unique_id").GetString()!;
                registerCounts[id] = registerCounts.GetValueOrDefault(id) + 1;
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
            }
            if (type == "update_sensor_states")
            {
                var call = Interlocked.Increment(ref updateCalls);
                if (call == 1)
                {
                    return Task.FromResult(MockHttpMessageHandler.JsonResponse("""
                    {
                      "current_user": { "success": false, "error": { "code": "not_registered", "message": "Removed" } },
                      "system_theme": { "success": true, "is_disabled": true }
                    }
                    """));
                }
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"current_user":{"success":true}}"""));
            }
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        await mgr.InitializeAsync();
        await mgr.UpdateAllSensorsAsync();

        // system_theme was disabled by HA; current_user was evicted for re-registration
        Assert.False(mgr.IsSensorEnabled("system_theme"));
        Assert.True(mgr.IsSensorEnabled("current_user"));

        await mgr.UpdateAllSensorsAsync();
        Assert.Equal(2, registerCounts["current_user"]);
        Assert.Equal(1, registerCounts["system_theme"]);
    }

    [Fact]
    public async Task SetSensorEnabledAsync_AndSetAllSensorsEnabledAsync_SyncDisabledFlag()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        ConfigureRegistered(scope, "current_user");

        var sentDisabledStates = new List<(string Id, bool Disabled)>();
        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            if (doc.RootElement.GetProperty("type").GetString() == "register_sensor")
            {
                var data = doc.RootElement.GetProperty("data");
                sentDisabledStates.Add((
                    data.GetProperty("unique_id").GetString()!,
                    data.TryGetProperty("disabled", out var d) && d.GetBoolean()));
            }
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        await using var disposableHolder = new AsyncSensorManagerHolder(TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings));
        var mgr = disposableHolder.Manager;

        await mgr.SetSensorEnabledAsync("current_user", false);
        Assert.False(mgr.IsSensorEnabled("current_user"));
        Assert.Contains(("current_user", true), sentDisabledStates);

        sentDisabledStates.Clear();
        await mgr.SetAllSensorsEnabledAsync(true);
        Assert.Equal(mgr.AllSensors.Count, sentDisabledStates.Count);
        Assert.All(sentDisabledStates, x => Assert.False(x.Disabled));
    }

    [Fact]
    public async Task UpdateAllSensorsAsync_ChangeOnlyDiffing_SkipsUnchangedUntilForceAll()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        ConfigureRegistered(scope, "current_user", "app_version");

        int updateCalls = 0;
        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            var type = doc.RootElement.GetProperty("type").GetString();
            if (type == "get_config")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
            if (type == "register_sensor")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
            if (type == "update_sensor_states")
            {
                Interlocked.Increment(ref updateCalls);
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"current_user":{"success":true},"app_version":{"success":true}}"""));
            }
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        using var mgr = TempSettingsScope.CreateDesktopSensorManager(webhook, scope.Settings);

        await mgr.InitializeAsync();
        await mgr.UpdateAllSensorsAsync(forceAll: false);
        Assert.Equal(1, updateCalls);

        // Second call with unchanged sensor values should not POST again
        await mgr.UpdateAllSensorsAsync(forceAll: false);
        Assert.Equal(1, updateCalls);

        // ForceAll bypasses diffing and sends all enabled sensors
        await mgr.UpdateAllSensorsAsync(forceAll: true);
        Assert.Equal(2, updateCalls);
    }

    [Fact]
    public async Task SensorManager_SupportsCustomSubsetInjection_AndScopedSettingsDefaults()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"HAWindows.SubsetTest.{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "settings.json");
            var settings = new SettingsService(settingsPath, defaultEnabledSensorIds: Sensors.CoreSensorCatalog.SensorIds);
            await settings.LoadAsync();

            Assert.Equal(Sensors.CoreSensorCatalog.SensorIds.Count, settings.Data.EnabledSensors.Count);
            Assert.DoesNotContain("active_window", settings.Data.EnabledSensors.Keys);
            Assert.Contains("app_version", settings.Data.EnabledSensors.Keys);

            settings.Data.ServerUrl = "http://ha.local:8123";
            settings.Data.RefreshToken = "rt";
            settings.Data.WebhookId = "wh-subset";

            var registered = new List<string>();
            using var handler = new MockHttpMessageHandler((_, body, _) =>
            {
                using var doc = JsonDocument.Parse(body!);
                var type = doc.RootElement.GetProperty("type").GetString();
                if (type == "register_sensor")
                {
                    registered.Add(doc.RootElement.GetProperty("data").GetProperty("unique_id").GetString()!);
                    return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"success":true}"""));
                }
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}"""));
            });

            using var tokenSvc = new TokenService(settings, handler);
            using var api = new HaApiService(settings, tokenSvc, handler);
            var webhook = new WebhookService(settings, api);

            Sensors.ISensor[] subset = [new Sensors.AppVersionSensor(), new Sensors.UptimeSensor()];
            using var mgr = new SensorManager(webhook, settings, subset);
            Assert.Equal(2, mgr.AllSensors.Count);

            await mgr.InitializeAsync();
            Assert.Equal(["app_version", "uptime"], registered);
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task StorageSensors_UseInjectedStorageSpaceProbe()
    {
        var probe = new StubStorageSpaceProbe(
            availableFreeBytes: 50L * 1073741824L,
            totalBytes: 200L * 1073741824L);

        var freeSensor = new Sensors.StorageFreeSensor(probe);
        var pctSensor = new Sensors.StorageUsedPercentSensor(probe);

        Assert.Equal(50.0, await freeSensor.GetStateAsync());
        Assert.Equal(75, await pctSensor.GetStateAsync());
        var attrs = await freeSensor.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.True(attrs!.ContainsKey("drives"));
    }

    [Fact]
    public void SensorCatalogs_PartitionCoreAndDesktopSensorsWithoutOverlap()
    {
        var coreIds = Sensors.CoreSensorCatalog.SensorIds;
        var desktopIds = Sensors.DesktopSensorCatalog.DesktopSensorIds;
        var allIds = Sensors.DesktopSensorCatalog.AllSensorIds;

        Assert.Equal(19, coreIds.Count);
        Assert.Equal(21, desktopIds.Count);
        Assert.Equal(40, allIds.Count);
        Assert.Empty(coreIds.Intersect(desktopIds, StringComparer.Ordinal));
        Assert.Equal(
            Models.AppSettings.CreateDefaultEnabledSensors().Keys.OrderBy(k => k, StringComparer.Ordinal),
            allIds.OrderBy(k => k, StringComparer.Ordinal));
    }

    private sealed class StubStorageSpaceProbe(long availableFreeBytes, long totalBytes) : Sensors.IStorageSpaceProbe
    {
        public Task<Sensors.StorageSpaceSnapshot?> GetPrimaryStorageAsync() =>
            Task.FromResult<Sensors.StorageSpaceSnapshot?>(new Sensors.StorageSpaceSnapshot(availableFreeBytes, totalBytes));

        public Task<IReadOnlyList<Sensors.DriveStorageInfo>?> GetFixedDrivesAsync() =>
            Task.FromResult<IReadOnlyList<Sensors.DriveStorageInfo>?>([new Sensors.DriveStorageInfo("C:\\", 200.0, 50.0, "OS")]);
    }

    private sealed class AsyncSensorManagerHolder(SensorManager manager) : IAsyncDisposable
    {
        public SensorManager Manager { get; } = manager;
        public ValueTask DisposeAsync() => new(Manager.DisposeAsync());
    }
}
