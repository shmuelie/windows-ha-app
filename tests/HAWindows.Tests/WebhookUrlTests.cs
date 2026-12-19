using HAWindows.Models;
using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class WebhookUrlTests
{
    private static List<string> GetWebhookUrls(AppSettings settings)
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"HAWindows.UrlTest.{Guid.NewGuid():N}.json");
        var svc = new SettingsService(tempPath);
        svc.Data.WebhookId = settings.WebhookId;
        svc.Data.CloudhookUrl = settings.CloudhookUrl;
        svc.Data.RemoteUiUrl = settings.RemoteUiUrl;
        svc.Data.ServerUrl = settings.ServerUrl;
        svc.Data.HomeWifiSsid = settings.HomeWifiSsid;
        using var tokenSvc = new TokenService(svc);
        using var api = new HaApiService(svc, tokenSvc);
        var webhook = new WebhookService(svc, api);
        return webhook.GetWebhookUrls();
    }

    [Fact]
    public void WebhookUrls_AllAvailable_ReturnsInPriorityOrder()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh123",
            CloudhookUrl = "https://hooks.nabu.casa/abc",
            RemoteUiUrl = "https://abc.ui.nabu.casa",
            ServerUrl = "http://192.168.1.100:8123",
        };

        var urls = GetWebhookUrls(settings);

        Assert.Equal(3, urls.Count);
        Assert.Equal("https://hooks.nabu.casa/abc", urls[0]);
        Assert.Equal("https://abc.ui.nabu.casa/api/webhook/wh123", urls[1]);
        Assert.Equal("http://192.168.1.100:8123/api/webhook/wh123", urls[2]);
    }

    [Fact]
    public void WebhookUrls_OnlyLocal_ReturnsSingleUrl()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh456",
            ServerUrl = "http://homeassistant.local:8123",
        };

        var urls = GetWebhookUrls(settings);

        Assert.Single(urls);
        Assert.Equal("http://homeassistant.local:8123/api/webhook/wh456", urls[0]);
    }

    [Fact]
    public void WebhookUrls_NoWebhookId_ReturnsEmpty()
    {
        var settings = new AppSettings
        {
            ServerUrl = "http://localhost:8123",
        };

        var urls = GetWebhookUrls(settings);

        Assert.Empty(urls);
    }

    [Fact]
    public void WebhookUrls_CloudhookAndLocal_SkipsRemote()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh789",
            CloudhookUrl = "https://hooks.nabu.casa/xyz",
            ServerUrl = "http://192.168.1.50:8123",
        };

        var urls = GetWebhookUrls(settings);

        Assert.Equal(2, urls.Count);
        Assert.Equal("https://hooks.nabu.casa/xyz", urls[0]);
        Assert.Equal("http://192.168.1.50:8123/api/webhook/wh789", urls[1]);
    }

    [Fact]
    public void WebhookUrls_TrailingSlash_Normalized()
    {
        var settings = new AppSettings
        {
            WebhookId = "wh1",
            ServerUrl = "http://ha.local:8123/",
        };

        var urls = GetWebhookUrls(settings);
        Assert.Single(urls);
        Assert.Equal("http://ha.local:8123/api/webhook/wh1", urls[0]);
    }
}
