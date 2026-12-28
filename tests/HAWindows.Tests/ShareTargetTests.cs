using HAWindows.Services;
using Xunit;

namespace HAWindows.Tests;

public class ShareTargetTests
{
    [Fact]
    public void Normalize_ExtractsUrlAndSanitizesFields()
    {
        var payload = ShareTargetService.Normalize(
            title: "  Living Room Camera  ",
            description: "Snapshot",
            text: "https://ha.local:8123/lovelace/cameras?tab=1",
            webLink: null,
            fileNames: [@"C:\Users\test\Pictures\front.png", "front.png", @"D:\notes\readme.txt"]);

        Assert.True(payload.HasContent);
        Assert.Equal("Living Room Camera", payload.Title);
        Assert.Equal("https://ha.local:8123/lovelace/cameras?tab=1", payload.Url);
        Assert.Equal(2, payload.FileNames.Count);
        Assert.Contains("front.png", payload.FileNames);
        Assert.Contains("readme.txt", payload.FileNames);

        Assert.True(ShareTargetService.TryGetTrustedDashboardPath(
            payload,
            ["https://ha.local:8123"],
            out var path));
        Assert.Equal("/lovelace/cameras?tab=1", path);

        Assert.False(ShareTargetService.TryGetTrustedDashboardPath(
            payload,
            ["https://other.example.com"],
            out _));
    }

    [Fact]
    public void BuildAssistPrompt_AndEventData_IncludeNonEmptyFields()
    {
        var payload = ShareTargetService.Normalize(
            title: "Article",
            description: null,
            text: "Turn off office lights",
            webLink: new Uri("https://example.com/page"));

        var prompt = ShareTargetService.BuildAssistPrompt(payload);
        Assert.Contains("Article", prompt);
        Assert.Contains("Turn off office lights", prompt);
        Assert.Contains("https://example.com/page", prompt);

        var eventData = ShareTargetService.BuildEventData(payload);
        Assert.Equal("windows_share_target", eventData["source"]);
        Assert.Equal("Article", eventData["title"]);
        Assert.Equal("Turn off office lights", eventData["text"]);
        Assert.Equal("https://example.com/page", eventData["url"]);
    }

    [Fact]
    public async Task FireShareEventAsync_SendsWebhookEvent()
    {
        using var scope = new TempSettingsScope();
        scope.Settings.Data.ServerUrl = "https://ha.example.com";
        scope.Settings.Data.WebhookId = "wh-share";
        scope.Settings.Data.RefreshToken = "rt";

        string? capturedBody = null;
        using var handler = new MockHttpMessageHandler(async (req, _, _) =>
        {
            capturedBody = req.Content != null ? await req.Content.ReadAsStringAsync() : null;
            return MockHttpMessageHandler.JsonResponse("""{}""");
        });
        using var tokenSvc = new TokenService(scope.Settings, handler);
        using var api = new HaApiService(scope.Settings, tokenSvc, handler);
        var webhook = new WebhookService(scope.Settings, api);

        var payload = ShareTargetService.Normalize("Note", null, "Hello HA", null);
        var sent = await ShareTargetService.FireShareEventAsync(webhook, payload);

        Assert.True(sent);
        Assert.NotNull(capturedBody);
        Assert.Contains("fire_event", capturedBody);
        Assert.Contains(ShareTargetService.DefaultEventType, capturedBody);
        Assert.Contains("Hello HA", capturedBody);
    }
}
