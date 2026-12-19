using System.Net;
using System.Text.Json;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class RegistrationServiceTests
{
    [Fact]
    public async Task RegisterDeviceAsync_PersistsDeviceIdAndRegistrationMetadata()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";
        scope.Settings.Data.DeviceId = null;

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","expires_in":1800,"token_type":"Bearer"}"""));

            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""
            {
              "webhook_id": "wh-registered",
              "secret": "sec-123",
              "cloudhook_url": "https://hooks.nabu.casa/reg",
              "remote_ui_url": "https://reg.ui.nabu.casa"
            }
            """));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var regService = new RegistrationService(scope.Settings, api, webhook);

        var ok = await regService.RegisterDeviceAsync();

        Assert.True(ok);
        Assert.False(string.IsNullOrEmpty(scope.Settings.Data.DeviceId));
        Assert.Equal("wh-registered", scope.Settings.Data.WebhookId);
        Assert.Equal("sec-123", scope.Settings.Data.WebhookSecret);
        Assert.Equal("https://hooks.nabu.casa/reg", scope.Settings.Data.CloudhookUrl);
        Assert.Equal("https://reg.ui.nabu.casa", scope.Settings.Data.RemoteUiUrl);

        var regReq = handler.Requests.Last();
        Assert.Equal("http://ha.local:8123/api/mobile_app/registrations", regReq.Url);
        using var doc = JsonDocument.Parse(regReq.Body!);
        Assert.Equal(scope.Settings.Data.DeviceId, doc.RootElement.GetProperty("device_id").GetString());
        Assert.True(doc.RootElement.GetProperty("app_data").GetProperty("push_websocket_channel").GetBoolean());
    }

    [Fact]
    public async Task RegisterDeviceAsync_ServerError_ReturnsFalse()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","expires_in":1800,"token_type":"Bearer"}"""));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var regService = new RegistrationService(scope.Settings, api, webhook);

        Assert.False(await regService.RegisterDeviceAsync());
        Assert.Null(scope.Settings.Data.WebhookId);
    }

    [Fact]
    public async Task UpdateRegistrationAsync_SendsUpdateRegistrationWebhook()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";
        scope.Settings.Data.WebhookId = "wh-1";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(MockHttpMessageHandler.JsonResponse("""{}""")));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);
        var regService = new RegistrationService(scope.Settings, api, webhook);

        await regService.UpdateRegistrationAsync();

        var req = Assert.Single(handler.Requests);
        using var doc = JsonDocument.Parse(req.Body!);
        Assert.Equal("update_registration", doc.RootElement.GetProperty("type").GetString());
        Assert.True(doc.RootElement.GetProperty("data").GetProperty("app_data").GetProperty("push_websocket_channel").GetBoolean());
    }
}
