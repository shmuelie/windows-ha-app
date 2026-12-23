using System.Net;
using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class HaApiServiceTests
{
    [Fact]
    public async Task GetRawAsync_SendsBearerHeader_AndReturnsBody()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123/";
        scope.Settings.Data.RefreshToken = "ref-1";

        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
                return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","expires_in":1800,"token_type":"Bearer"}"""));
            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"version":"2026.4.0"}"""));
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);

        var body = await api.GetRawAsync("/api/config");

        Assert.Contains("2026.4.0", body);
        var apiReq = handler.Requests.Last();
        Assert.Equal("http://ha.local:8123/api/config", apiReq.Url);
        Assert.Equal("Bearer tok-1", apiReq.Authorization);
    }

    [Fact]
    public async Task GetRawAsync_NoValidToken_ThrowsInvalidOperationException()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() => api.GetRawAsync("/api/config"));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task PostAsync_On401_ForceRefreshesOnceAndRetries()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";

        int tokenCalls = 0;
        int apiCalls = 0;
        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
            {
                var n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(MockHttpMessageHandler.JsonResponse(
                    $$"""{"access_token":"tok-{{n}}","expires_in":1800,"token_type":"Bearer"}"""));
            }

            var attempt = Interlocked.Increment(ref apiCalls);
            if (attempt == 1)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));

            return Task.FromResult(MockHttpMessageHandler.JsonResponse("""{"webhook_id":"wh-after-retry"}"""));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);

        var resp = await api.PostAsync(
            "/api/mobile_app/registrations",
            new RegistrationRequest { DeviceId = "dev-1" },
            AppJsonContext.Default.RegistrationRequest,
            AppJsonContext.Default.RegistrationResponse);

        Assert.NotNull(resp);
        Assert.Equal("wh-after-retry", resp!.WebhookId);
        Assert.Equal(2, tokenCalls);
        Assert.Equal(2, apiCalls);
        Assert.Equal("Bearer tok-2", handler.Requests.Last().Authorization);
    }

    [Fact]
    public async Task GetRawAsync_On401WithFailedRefresh_ThrowsHttpRequestException()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref-1";

        int tokenCalls = 0;
        using var handler = new MockHttpMessageHandler((req, _, _) =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/token")
            {
                var n = Interlocked.Increment(ref tokenCalls);
                return Task.FromResult(n == 1
                    ? MockHttpMessageHandler.JsonResponse("""{"access_token":"tok-1","expires_in":1800,"token_type":"Bearer"}""")
                    : new HttpResponseMessage(HttpStatusCode.BadRequest));
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });

        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => api.GetRawAsync("/api/config"));
        Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
    }
}
