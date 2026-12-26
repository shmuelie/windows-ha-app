using System.Text.Json;
using HAWindows.Services;
using HAWindows.ViewModels;
using Xunit;

namespace HAWindows.Tests;

public class NotificationTests
{
    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public void TryEnqueue(Action action) => action();
    }

    [Fact]
    public void PayloadParser_ParsesSubtitleReplyPrioritySilentAndSticky()
    {
        var json = """
        {
          "title": "Front Door",
          "message": "Someone is at the door",
          "hass_confirm_id": "conf-123",
          "data": {
            "subtitle": "Driveway Camera",
            "tag": "door-tag",
            "group": "security",
            "priority": "urgent",
            "silent": true,
            "persistent": true,
            "url": "/lovelace/cameras",
            "actions": [
              { "action": "REPLY", "title": "Reply", "reply_placeholder": "Say something..." },
              { "action": "URI", "title": "View", "uri": "/lovelace/security" },
              { "action": "UNLOCK", "title": "Unlock" }
            ]
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var parsed = NotificationPayloadParser.Parse(doc.RootElement);

        Assert.Equal("Front Door", parsed.Title);
        Assert.Equal("Driveway Camera", parsed.Subtitle);
        Assert.Equal("Someone is at the door", parsed.Message);
        Assert.Equal("conf-123", parsed.ConfirmId);
        Assert.Equal("door-tag", parsed.Tag);
        Assert.Equal("security", parsed.Group);
        Assert.Equal(NotificationPriority.High, parsed.Priority);
        Assert.True(parsed.IsSilent);
        Assert.True(parsed.IsSticky);
        Assert.Equal("/lovelace/cameras", parsed.ClickUrl);
        Assert.False(parsed.IsRemoteCommand);
        Assert.Equal(3, parsed.Actions.Count);
        Assert.True(parsed.Actions[0].IsReply);
        Assert.Equal("Say something...", parsed.Actions[0].ReplyPlaceholder);
        Assert.Equal("/lovelace/security", parsed.Actions[1].Uri);
    }

    [Fact]
    public void PayloadParser_ClassifiesRemoteCommandsAndVolumeNormalization()
    {
        using var volDoc = JsonDocument.Parse("""{"message":"command_volume_level","data":{"command":0.45}}""");
        var vol = NotificationPayloadParser.Parse(volDoc.RootElement);
        Assert.True(vol.IsRemoteCommand);
        Assert.Equal(45, vol.VolumeLevel);

        using var volPctDoc = JsonDocument.Parse("""{"message":"command_volume_level","data":{"command":80}}""");
        var volPct = NotificationPayloadParser.Parse(volPctDoc.RootElement);
        Assert.Equal(80, volPct.VolumeLevel);

        using var locDoc = JsonDocument.Parse("""{"message":"request_location_update"}""");
        Assert.True(NotificationPayloadParser.Parse(locDoc.RootElement).IsRemoteCommand);

        using var webviewDoc = JsonDocument.Parse("""{"message":"command_webview","data":{"command":"/lovelace/energy"}}""");
        var wv = NotificationPayloadParser.Parse(webviewDoc.RootElement);
        Assert.True(wv.IsRemoteCommand);
        Assert.Equal("/lovelace/energy", wv.CommandArg);

        using var mediaDoc = JsonDocument.Parse("""{"message":"command_media","data":{"media_command":"play_pause"}}""");
        var media = NotificationPayloadParser.Parse(mediaDoc.RootElement);
        Assert.True(media.IsRemoteCommand);
        Assert.Equal("play_pause", media.MediaCommand);
    }

    [Fact]
    public async Task NotificationHistoryService_PersistsCapsAndClearsEntries()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"HAWindows.NotifHist.{Guid.NewGuid():N}");
        var path = Path.Combine(dir, "history.json");
        try
        {
            var svc = new NotificationHistoryService(path);
            for (int i = 0; i < NotificationHistoryService.MaxEntries + 15; i++)
            {
                await svc.RecordAsync(new NotificationHistoryEntry
                {
                    Title = $"Alert {i}",
                    Message = $"Body {i}",
                    Kind = i % 2 == 0 ? "notification" : "command",
                });
            }

            Assert.Equal(NotificationHistoryService.MaxEntries, svc.GetEntries().Count);
            Assert.Equal($"Alert {NotificationHistoryService.MaxEntries + 14}", svc.GetEntries()[0].Title);

            // Reload from disk
            var reloaded = new NotificationHistoryService(path);
            await reloaded.LoadAsync();
            Assert.Equal(NotificationHistoryService.MaxEntries, reloaded.GetEntries().Count);

            // ViewModel filter & clear
            var vm = new NotificationHistoryViewModel(reloaded, new ImmediateDispatcher());
            vm.Attach();
            Assert.False(vm.IsEmpty);
            vm.SearchQuery = $"Alert {NotificationHistoryService.MaxEntries + 14}";
            vm.Refresh();
            Assert.Single(vm.Entries);

            await vm.ClearCommand.ExecuteAsync(null);
            Assert.True(vm.IsEmpty);
            Assert.Empty(reloaded.GetEntries());
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
