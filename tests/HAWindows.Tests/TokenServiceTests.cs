using System.Net;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class TokenServiceTests
{
    [Fact]
    public async Task ExchangeCodeAsync_Success_PersistsTokensAndTrimmedServerUrl()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) => Task.FromResult(
            MockHttpMessageHandler.JsonResponse("""
            {
              "access_token": "access-1",
              "refresh_token": "refresh-1",
              "expires_in": 1800,
              "token_type": "Bearer"
            }
            """)));
        using var svc = new TokenService(scope.Settings, handler);

        var resp = await svc.ExchangeCodeAsync("http://ha.local:8123/", "code-xyz");

        Assert.NotNull(resp);
        Assert.Equal("access-1", resp!.AccessToken);
        Assert.Equal("http://ha.local:8123", scope.Settings.Data.ServerUrl);
        Assert.Equal("access-1", scope.Settings.Data.AccessToken);
        Assert.Equal("refresh-1", scope.Settings.Data.RefreshToken);
        Assert.InRange(svc.GetRemainingExpirySeconds(), 1700, 1775);

        var req = Assert.Single(handler.Requests);
        Assert.Equal("http://ha.local:8123/auth/token", req.Url);
        Assert.Contains("grant_type=authorization_code", req.Body);
        Assert.Contains("code=code-xyz", req.Body);
    }

    [Fact]
    public async Task ExchangeCodeAsync_NonSuccessStatus_ReturnsNull()
    {
        using var scope = new TempSettingsScope();
        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)));
        using var svc = new TokenService(scope.Settings, handler);

        var resp = await svc.ExchangeCodeAsync("http://ha.local:8123", "bad-code");

        Assert.Null(resp);
        Assert.Null(scope.Settings.Data.AccessToken);
    }

    [Fact]
    public async Task GetAccessTokenAsync_ReturnsCachedToken_WithoutExtraHttpCall()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();

        using var handler = new MockHttpMessageHandler((_, _, _) => Task.FromResult(
            MockHttpMessageHandler.JsonResponse("""{"access_token":"cached-tok","refresh_token":"ref-1","expires_in":1800,"token_type":"Bearer"}""")));
        using var svc = new TokenService(scope.Settings, handler);

        await svc.ExchangeCodeAsync("http://ha.local:8123", "code-1");
        var tok1 = await svc.GetAccessTokenAsync();
        var tok2 = await svc.GetAccessTokenAsync();

        Assert.Equal("cached-tok", tok1);
        Assert.Equal("cached-tok", tok2);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task RefreshAccessTokenAsync_CoalescesConcurrentRefreshes_AndRotatesRefreshToken()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "old-refresh";

        int calls = 0;
        using var handler = new MockHttpMessageHandler(async (_, _, _) =>
        {
            Interlocked.Increment(ref calls);
            await Task.Delay(50);
            return MockHttpMessageHandler.JsonResponse(
                """{"access_token":"new-access","refresh_token":"rotated-refresh","expires_in":1800,"token_type":"Bearer"}""");
        });
        using var svc = new TokenService(scope.Settings, handler);

        var results = await Task.WhenAll(
            svc.GetAccessTokenAsync(),
            svc.GetAccessTokenAsync(),
            svc.GetAccessTokenAsync(),
            svc.GetAccessTokenAsync());

        Assert.Equal(1, calls);
        Assert.All(results, t => Assert.Equal("new-access", t));
        Assert.Equal("rotated-refresh", scope.Settings.Data.RefreshToken);
    }

    [Fact]
    public async Task RefreshAccessTokenAsync_ShortOrZeroTtl_ClampsRemainingExpiryToAtLeastOne()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.RefreshToken = "ref";

        using var handler = new MockHttpMessageHandler((_, _, _) => Task.FromResult(
            MockHttpMessageHandler.JsonResponse("""{"access_token":"short-tok","expires_in":15,"token_type":"Bearer"}""")));
        using var svc = new TokenService(scope.Settings, handler);

        var tok = await svc.RefreshAccessTokenAsync();
        Assert.Equal("short-tok", tok);
        Assert.InRange(svc.GetRemainingExpirySeconds(), 1, 15);
    }

    [Fact]
    public async Task RevokeAsync_PostsToAuthRevoke_AndClearsAllAuthAndRegistrationState()
    {
        using var scope = new TempSettingsScope();
        await scope.Settings.LoadAsync();
        scope.Settings.Data.ServerUrl = "http://ha.local:8123";
        scope.Settings.Data.AccessToken = "at";
        scope.Settings.Data.RefreshToken = "rt-secret";
        scope.Settings.Data.WebhookId = "wh-1";
        scope.Settings.Data.WebhookSecret = "wh-sec";
        scope.Settings.Data.CloudhookUrl = "https://hooks.nabu.casa/1";
        scope.Settings.Data.RemoteUiUrl = "https://ui.nabu.casa";

        using var handler = new MockHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var svc = new TokenService(scope.Settings, handler);

        await svc.RevokeAsync();

        var req = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, req.Method);
        Assert.Equal("http://ha.local:8123/auth/revoke", req.Url);
        Assert.Equal("token=rt-secret", req.Body);

        Assert.Null(scope.Settings.Data.ServerUrl);
        Assert.Null(scope.Settings.Data.AccessToken);
        Assert.Null(scope.Settings.Data.RefreshToken);
        Assert.Null(scope.Settings.Data.WebhookId);
        Assert.Null(scope.Settings.Data.WebhookSecret);
        Assert.Null(scope.Settings.Data.CloudhookUrl);
        Assert.Null(scope.Settings.Data.RemoteUiUrl);
        Assert.False(scope.Settings.IsAuthenticated);
    }
}
