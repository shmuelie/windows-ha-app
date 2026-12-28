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

    [Fact]
    public void RemoteCommandPolicy_DefaultsBlockPowerAndAppLaunch()
    {
        var defaults = new HAWindows.Models.AppSettings();
        Assert.True(defaults.RemoteCommandsEnabled);
        Assert.False(defaults.PowerRemoteCommandsEnabled);
        Assert.False(defaults.AppLaunchRemoteCommandsEnabled);

        Assert.True(RemoteCommandPolicy.IsAllowed(defaults, "command_audio_mute", "toggle", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_display_off", null, out var powerReason));
        Assert.NotNull(powerReason);
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_sleep", null, out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_hibernate", null, out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_shutdown", "10", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_restart", "10", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_launch_app", @"C:\Windows\System32\notepad.exe", out _));

        defaults.PowerRemoteCommandsEnabled = true;
        Assert.True(RemoteCommandPolicy.IsAllowed(defaults, "command_sleep", null, out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(defaults, "command_display_off", null, out _));

        defaults.RemoteCommandsEnabled = false;
        Assert.False(RemoteCommandPolicy.IsAllowed(defaults, "command_sleep", null, out _));
    }

    [Fact]
    public void RemoteCommandPolicy_EnforcesStrictAllowlistAndParsers()
    {
        var settings = new HAWindows.Models.AppSettings
        {
            RemoteCommandsEnabled = true,
            AppLaunchRemoteCommandsEnabled = true,
            AllowedRemoteLaunchApps = RemoteCommandPolicy.ParseAllowlistEntries(
                "notepad=C:\\Windows\\System32\\notepad.exe\nC:\\Tools\\calc.exe\nrelative.exe"),
        };

        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_launch_app", "notepad", out _));
        Assert.True(RemoteCommandPolicy.TryResolveAllowlistedApp(settings.AllowedRemoteLaunchApps, "NOTEPAD", out var resolved));
        Assert.Equal(@"C:\Windows\System32\notepad.exe", resolved);

        Assert.True(RemoteCommandPolicy.TryResolveAllowlistedApp(settings.AllowedRemoteLaunchApps, @"C:\Tools\calc.exe", out var calc));
        Assert.Equal(@"C:\Tools\calc.exe", calc);

        // Unlisted, relative, or shell metacharacters must be rejected
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_launch_app", @"C:\Windows\System32\cmd.exe", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_launch_app", "relative.exe", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_launch_app", "notepad && whoami", out _));

        Assert.Equal(true, RemoteCommandPolicy.ParseMuteAction("true"));
        Assert.Equal(false, RemoteCommandPolicy.ParseMuteAction("off"));
        Assert.Null(RemoteCommandPolicy.ParseMuteAction("toggle"));
        Assert.Equal(10, RemoteCommandPolicy.ParseShutdownDelaySeconds(null));
        Assert.Equal(300, RemoteCommandPolicy.ParseShutdownDelaySeconds("999"));
        Assert.Equal(0, RemoteCommandPolicy.ParseShutdownDelaySeconds("-5"));
    }

    [Fact]
    public async Task DynamicLighting_ParsesColorsCommandsAndGating()
    {
        Assert.True(DynamicLightingService.TryParseColor("#FF8000", out var r, out var g, out var b));
        Assert.Equal((255, 128, 0), (r, g, b));
        Assert.True(DynamicLightingService.TryParseColor("0,255,128", out r, out g, out b));
        Assert.Equal((0, 255, 128), (r, g, b));
        Assert.True(DynamicLightingService.TryParseColor("red", out r, out g, out b));
        Assert.Equal((255, 0, 0), (r, g, b));
        Assert.False(DynamicLightingService.TryParseColor("not-a-color", out _, out _, out _));

        using var doc = System.Text.Json.JsonDocument.Parse(
            """{"message":"command_dynamic_lighting","data":{"color":"#00FFAA","effect":"flash","brightness":80,"duration_ms":1500}}""");
        var parsed = NotificationPayloadParser.Parse(doc.RootElement);
        Assert.True(parsed.IsRemoteCommand);
        Assert.NotNull(parsed.DynamicLighting);
        Assert.Equal("flash", parsed.DynamicLighting!.Effect);
        Assert.Equal((byte)0, parsed.DynamicLighting.Red);
        Assert.Equal((byte)255, parsed.DynamicLighting.Green);
        Assert.Equal((byte)170, parsed.DynamicLighting.Blue);
        Assert.Equal(0.8, parsed.DynamicLighting.Brightness!.Value, 3);
        Assert.Equal(1500, parsed.DynamicLighting.DurationMs);

        var settings = new HAWindows.Models.AppSettings();
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_dynamic_lighting", null, out _));
        settings.DynamicLightingEnabled = true;
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_dynamic_lighting", null, out _));

        var sensor = new HAWindows.Sensors.DynamicLightingSensor(() => Task.FromResult<IReadOnlyList<string>>(["Keyboard", "Mouse"]));
        Assert.Equal(2, await sensor.GetStateAsync());
        var attrs = await sensor.GetAttributesAsync();
        Assert.NotNull(attrs);
        Assert.Equal("Keyboard, Mouse", attrs!["devices"]);
    }

    [Fact]
    public async Task TaskbarBadgeResolver_HandlesPrecedenceAndUnreadTransitions()
    {
        var disabled = TaskbarBadgeResolver.Resolve(false, true, false, 5);
        Assert.Equal(TaskbarBadgeKind.None, disabled.Kind);
        Assert.Null(TaskbarBadgeResolver.BuildBadgeXml(disabled));

        var unauth = TaskbarBadgeResolver.Resolve(true, false, false, 5);
        Assert.Equal(TaskbarBadgeKind.None, unauth.Kind);

        // Error takes precedence over unread count
        var disconnected = TaskbarBadgeResolver.Resolve(true, true, false, 7);
        Assert.Equal(TaskbarBadgeKind.Error, disconnected.Kind);
        Assert.Equal("<badge value=\"error\"/>", TaskbarBadgeResolver.BuildBadgeXml(disconnected));

        var unread = TaskbarBadgeResolver.Resolve(true, true, true, 120);
        Assert.Equal(TaskbarBadgeKind.Count, unread.Kind);
        Assert.Equal(99, unread.Count);
        Assert.Equal("<badge value=\"99\"/>", TaskbarBadgeResolver.BuildBadgeXml(unread));

        var clean = TaskbarBadgeResolver.Resolve(true, true, true, 0);
        Assert.Equal(TaskbarBadgeKind.None, clean.Kind);
        Assert.Equal(TaskbarBadgeResolver.DefaultTooltip, clean.TooltipText);

        var dir = Path.Combine(Path.GetTempPath(), $"HAWindows.Unread.{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var svc = new NotificationHistoryService(Path.Combine(dir, "h.json"));
            int lastObserved = -1;
            svc.UnreadCountChanged += c => lastObserved = c;
            svc.IncrementUnread();
            svc.IncrementUnread();
            Assert.Equal(2, svc.UnreadCount);
            Assert.Equal(2, lastObserved);

            svc.MarkAllRead();
            Assert.Equal(0, svc.UnreadCount);
            Assert.Equal(0, lastObserved);

            svc.IncrementUnread();
            await svc.ClearAsync();
            Assert.Equal(0, svc.UnreadCount);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
