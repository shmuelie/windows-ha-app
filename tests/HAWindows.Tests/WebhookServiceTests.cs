using System.Net;
using System.Text.Json;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class WebhookServiceTests
{
    [Fact]
    public async Task SendAsync_CachesWorkingUrl_AndFallsBackOnTimeoutOrNetworkError()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.WebhookId = "wh-1";
        scope.Settings.Data.CloudhookUrl = "https://cloud.invalid/hook";
        scope.Settings.Data.RemoteUiUrl = "https://remote.invalid";
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            var url = req.RequestUri!.ToString();
            if (url.StartsWith("https://cloud.invalid", StringComparison.Ordinal))
                throw new TaskCanceledException("Simulated timeout");
            if (url.StartsWith("https://remote.invalid", StringComparison.Ordinal))
                throw new HttpRequestException("Simulated DNS failure");
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"ok":true}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);

        var r1 = await webhook.SendAsync("get_config");
        Assert.Equal("""{"ok":true}""", r1);
        Assert.Equal(3, handler.Requests.Count);

        // Second call uses cached local URL directly (1 request instead of 3)
        var r2 = await webhook.SendAsync("get_config");
        Assert.Equal("""{"ok":true}""", r2);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal("http://ha.local:8123/api/webhook/wh-1", handler.Requests.Last().Url);

        // After Reset(), priority order is re-evaluated from cloudhook
        webhook.Reset();
        var r3 = await webhook.SendAsync("get_config");
        Assert.Equal("""{"ok":true}""", r3);
        Assert.Equal(7, handler.Requests.Count);
    }

    [Fact]
    public async Task SendAsync_On410Gone_ClearsRegistrationAndFiresEvent()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "rt";
        scope.Settings.Data.WebhookId = "wh-gone";
        scope.Settings.Data.WebhookSecret = "sec";
        scope.Settings.Data.CloudhookUrl = "https://hooks.nabu.casa/gone";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Gone)));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);

        int expiredCount = 0;
        webhook.RegistrationExpired += () => expiredCount++;

        await Assert.ThrowsAsync<InvalidOperationException>(() => webhook.SendAsync("get_config"));

        Assert.Equal(1, expiredCount);
        Assert.Null(scope.Settings.Data.WebhookId);
        Assert.Null(scope.Settings.Data.WebhookSecret);
        Assert.Null(scope.Settings.Data.CloudhookUrl);
    }

    [Fact]
    public async Task SendAsync_Stale410AfterReRegistration_DoesNotEraseNewWebhookId()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.WebhookId = "wh-old";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
        {
            // Simulate a concurrent re-registration replacing WebhookId before 410 arrives
            scope.Settings.Data.WebhookId = "wh-new";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Gone));
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);

        int expiredCount = 0;
        webhook.RegistrationExpired += () => expiredCount++;

        await Assert.ThrowsAsync<InvalidOperationException>(() => webhook.SendAsync("get_config"));

        Assert.Equal(0, expiredCount);
        Assert.Equal("wh-new", scope.Settings.Data.WebhookId);
    }

    [Fact]
    public async Task UpdateSensorsAsync_AndCallServiceAsync_SerializeWithAppJsonContext()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.WebhookId = "wh-1";

        using var handler = new MockHttpMessageHandler((_, body, _) =>
        {
            using var doc = JsonDocument.Parse(body!);
            var type = doc.RootElement.GetProperty("type").GetString();
            var respJson = type == "update_sensor_states"
                ? """{"cpu_usage":{"success":true}}"""
                : """{}""";
            return Task.FromResult(MockHttpMessageHandler.JsonResponse(respJson));
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);

        var results = await webhook.UpdateSensorsAsync([new SensorUpdate { UniqueId = "cpu_usage", Type = "sensor", State = 42 }]);
        Assert.NotNull(results);
        Assert.True(results!["cpu_usage"].Success);

        await webhook.CallServiceAsync("light", "turn_on", new Dictionary<string, object> { ["entity_id"] = "light.desk" });
        var lastBody = handler.Requests.Last().Body!;
        using var callDoc = JsonDocument.Parse(lastBody);
        Assert.Equal("call_service", callDoc.RootElement.GetProperty("type").GetString());
        Assert.Equal("light", callDoc.RootElement.GetProperty("data").GetProperty("domain").GetString());
    }
}
