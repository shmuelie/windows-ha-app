using System.Text.Json;
using System.Xml.Linq;
using HAWindows.Helpers;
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

    private sealed partial class FakeMediaPlaybackBackend : IMediaPlaybackBackend
    {
        public event Action? PlaybackEnded;
        public event Action<string>? PlaybackFailed;

        public List<string> Events { get; } = new();
        public Uri? LastPlayedUri { get; private set; }
        public double? LastVolume { get; private set; }
        public bool LastLoop { get; private set; }
        public string? LastTitle { get; private set; }
        public string? LastTtsText { get; private set; }
        public string? LastVoice { get; private set; }
        public bool IsDisposed { get; private set; }

        public Task PlayUriAsync(Uri uri, double? volumeFraction, bool loop, string? title, CancellationToken ct)
        {
            LastPlayedUri = uri;
            LastVolume = volumeFraction;
            LastLoop = loop;
            LastTitle = title;
            Events.Add($"play:{uri.Scheme}");
            return Task.CompletedTask;
        }

        public Task SpeakTextAsync(string text, double? volumeFraction, string? voice, CancellationToken ct)
        {
            LastTtsText = text;
            LastVolume = volumeFraction;
            LastVoice = voice;
            Events.Add($"tts:{text}");
            return Task.CompletedTask;
        }

        public void Pause() => Events.Add("pause");
        public void Resume() => Events.Add("resume");
        public void Stop() => Events.Add("stop");
        public void RaiseEnded() => PlaybackEnded?.Invoke();
        public void RaiseFailed(string error) => PlaybackFailed?.Invoke(error);
        public void Dispose() => IsDisposed = true;
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            return Task.FromResult(responder(request));
        }
    }

    [Fact]
    public void PayloadParser_ParsesCommandPlayMediaAndTtsPayloads()
    {
        using var playDoc = JsonDocument.Parse("""
        {
          "message": "command_play_media",
          "data": {
            "media_url": "/local/sounds/doorbell.mp3",
            "volume": 75,
            "loop": true,
            "title": "Doorbell"
          }
        }
        """);
        var play = NotificationPayloadParser.Parse(playDoc.RootElement);
        Assert.True(play.IsRemoteCommand);
        Assert.Equal("/local/sounds/doorbell.mp3", play.CommandArg);
        Assert.NotNull(play.PlayMedia);
        Assert.Equal("/local/sounds/doorbell.mp3", play.PlayMedia!.MediaUrl);
        Assert.Null(play.PlayMedia.ControlAction);
        Assert.Equal(0.75, play.PlayMedia.VolumeFraction!.Value, 3);
        Assert.True(play.PlayMedia.Loop);
        Assert.Equal("Doorbell", play.PlayMedia.Title);

        using var stopDoc = JsonDocument.Parse("""
        {
          "message": "command_play_media",
          "data": { "command": "stop" }
        }
        """);
        var stop = NotificationPayloadParser.Parse(stopDoc.RootElement);
        Assert.True(stop.IsRemoteCommand);
        Assert.Equal("stop", stop.PlayMedia!.ControlAction);
        Assert.Null(stop.PlayMedia.MediaUrl);

        using var ttsDoc = JsonDocument.Parse("""
        {
          "message": "TTS",
          "data": {
            "tts_text": "Front door left open",
            "volume": 0.6,
            "voice": "en-US"
          }
        }
        """);
        var tts = NotificationPayloadParser.Parse(ttsDoc.RootElement);
        Assert.True(tts.IsRemoteCommand);
        Assert.Equal("Front door left open", tts.CommandArg);
        Assert.NotNull(tts.Tts);
        Assert.Equal("Front door left open", tts.Tts!.Text);
        Assert.Equal(0.6, tts.Tts.VolumeFraction!.Value, 3);
        Assert.Equal("en-US", tts.Tts.Voice);
    }

    [Fact]
    public void RemoteCommandPolicy_MediaPlayback_RequiresOptInAndValidatesUrls()
    {
        var settings = new HAWindows.Models.AppSettings();
        Assert.False(settings.MediaPlaybackRemoteCommandsEnabled);
        Assert.Equal(RemoteCommandTier.MediaPlayback, RemoteCommandPolicy.Classify("command_play_media"));
        Assert.Equal(RemoteCommandTier.MediaPlayback, RemoteCommandPolicy.Classify("TTS"));

        // Blocked by default until opted in
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "https://example.com/chime.mp3", out var optInReason));
        Assert.Contains("disabled", optInReason);
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "TTS", "Hello", out _));

        // Opt in
        settings.MediaPlaybackRemoteCommandsEnabled = true;

        // Allowed URLs and control verbs
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "https://example.com/chime.mp3", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "http://192.168.1.10:8123/local/chime.mp3", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "/api/tts_proxy/abc.mp3", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "stop", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "pause", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "resume", out _));
        Assert.True(RemoteCommandPolicy.IsAllowed(settings, "TTS", "Front door open", out _));

        // Disallowed schemes, traversal, UNC paths, and empty arguments
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "file:///C:/Windows/Media/chimes.wav", out var fileReason));
        Assert.Contains("disallowed", fileReason);
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "ms-appx:///Assets/sound.wav", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "/local/../../secret.txt", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "//evil.example/a.mp3", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", @"\\server\share\a.mp3", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", @"C:\Windows\Media\chimes.wav", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "TTS", "file:///C:/secret.wav", out _));
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "TTS", "   ", out _));

        // Master RemoteCommandsEnabled=false still blocks even when opted in
        settings.RemoteCommandsEnabled = false;
        Assert.False(RemoteCommandPolicy.IsAllowed(settings, "command_play_media", "https://example.com/a.mp3", out _));

        // Volume clamping
        Assert.Equal(0.0, RemoteCommandPolicy.NormalizeVolumeFraction(-10));
        Assert.Equal(0.5, RemoteCommandPolicy.NormalizeVolumeFraction(0.5));
        Assert.Equal(0.8, RemoteCommandPolicy.NormalizeVolumeFraction(80));
        Assert.Equal(1.0, RemoteCommandPolicy.NormalizeVolumeFraction(250));
    }

    [Fact]
    public async Task MediaPlaybackService_PlaysPublicAuthenticatedAndTtsWithStateTransitionsAndCleanup()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"HAWindows.Playback.{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var settings = new SettingsService(Path.Combine(dir, "settings.json"));
            settings.Data.ServerUrl = "https://ha.local:8123";
            settings.Data.RefreshToken = "test-refresh-token";
            var tokenHandler = new StubHttpHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"access_token":"test-access-token","token_type":"Bearer","expires_in":1800}""")
            });
            using var tokenService = new TokenService(settings, tokenHandler);

            var handler = new StubHttpHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new ByteArrayContent([0x49, 0x44, 0x33, 0x03]) // minimal MP3 header bytes
                {
                    Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/mpeg") }
                }
            });
            using var http = new HttpClient(handler);
            var backend = new FakeMediaPlaybackBackend();
            var states = new List<MediaPlaybackState>();

            using var service = new MediaPlaybackService(settings, tokenService, backend, http, ownsHttpClient: false, AppLogger.Shared);
            service.StateChanged += s => states.Add(s);

            // Public HTTP(S) URL plays directly without downloading through HA auth
            var pubResult = await service.PlayMediaAsync(new PlayMediaCommand("https://cdn.example.com/chime.mp3", null, 0.7, true, "Chime"));
            Assert.True(pubResult.Succeeded);
            Assert.Equal(MediaPlaybackState.Playing, service.State);
            Assert.Equal("https://cdn.example.com/chime.mp3", backend.LastPlayedUri!.AbsoluteUri);
            Assert.Equal(0.7, backend.LastVolume!.Value, 3);
            Assert.True(backend.LastLoop);
            Assert.Null(handler.LastRequest);

            // Pause / Resume / Stop transitions
            await service.PlayMediaAsync(new PlayMediaCommand(null, "pause", null, false, null));
            Assert.Equal(MediaPlaybackState.Paused, service.State);
            await service.PlayMediaAsync(new PlayMediaCommand(null, "resume", null, false, null));
            Assert.Equal(MediaPlaybackState.Playing, service.State);
            await service.PlayMediaAsync(new PlayMediaCommand(null, "stop", null, false, null));
            Assert.Equal(MediaPlaybackState.Stopped, service.State);

            // Authenticated HA-relative URL fetches with Bearer token and plays local cached temp file
            var haResult = await service.PlayMediaAsync(new PlayMediaCommand("/api/tts_proxy/hello.mp3", null, 120, false, "Alert"));
            Assert.True(haResult.Succeeded);
            Assert.NotNull(handler.LastRequest);
            Assert.Equal("https://ha.local:8123/api/tts_proxy/hello.mp3", handler.LastRequest!.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization?.Scheme);
            Assert.Equal("test-access-token", handler.LastRequest.Headers.Authorization?.Parameter);
            Assert.True(backend.LastPlayedUri!.IsFile);
            Assert.True(File.Exists(backend.LastPlayedUri.LocalPath));
            Assert.Equal(1.0, backend.LastVolume!.Value, 3); // clamped

            // Local TTS synthesis
            var ttsResult = await service.SpeakTtsAsync(new TtsCommand("Garage door is open", null, 0.85, "en-US"));
            Assert.True(ttsResult.Succeeded);
            Assert.Equal("Garage door is open", backend.LastTtsText);
            Assert.Equal("en-US", backend.LastVoice);

            // Disallowed scheme rejected cleanly
            var blocked = await service.PlayMediaAsync(new PlayMediaCommand("file:///C:/Windows/Media/chimes.wav", null, null, false, null));
            Assert.False(blocked.Succeeded);

            // Backend ended / failed callbacks update state
            backend.RaiseEnded();
            Assert.Equal(MediaPlaybackState.Idle, service.State);
            backend.RaiseFailed("codec error");
            Assert.Equal(MediaPlaybackState.Failed, service.State);

            service.Dispose();
            Assert.True(backend.IsDisposed);
            Assert.NotEmpty(states);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private sealed class FakeMediaSessionAdapter : IMediaSessionAdapter
    {
        public string SourceAppUserModelId { get; init; } = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify";
        public bool? IsShuffleActive { get; set; }
        public MediaControlCapabilities Controls { get; init; } = new(
            IsPlayEnabled: true,
            IsPauseEnabled: true,
            IsPlayPauseToggleEnabled: true,
            IsStopEnabled: true,
            IsNextEnabled: true,
            IsPreviousEnabled: true,
            IsFastForwardEnabled: true,
            IsRewindEnabled: true,
            IsPlaybackPositionEnabled: true,
            IsShuffleEnabled: true,
            IsRepeatEnabled: true,
            IsPlaybackRateEnabled: true);

        public bool ReturnValue { get; set; } = true;
        public Exception? ThrowOnCall { get; set; }
        public List<string> Calls { get; } = new();

        private Task<bool> Record(string name)
        {
            if (ThrowOnCall != null) throw ThrowOnCall;
            Calls.Add(name);
            return Task.FromResult(ReturnValue);
        }

        public Task<bool> TryTogglePlayPauseAsync() => Record("toggle");
        public Task<bool> TryPlayAsync() => Record("play");
        public Task<bool> TryPauseAsync() => Record("pause");
        public Task<bool> TryStopAsync() => Record("stop");
        public Task<bool> TrySkipNextAsync() => Record("next");
        public Task<bool> TrySkipPreviousAsync() => Record("previous");
        public Task<bool> TryFastForwardAsync() => Record("fast_forward");
        public Task<bool> TryRewindAsync() => Record("rewind");
        public Task<bool> TryChangePlaybackPositionAsync(long requestedPlaybackPositionTicks) => Record($"seek:{requestedPlaybackPositionTicks}");
        public Task<bool> TryChangeShuffleActiveAsync(bool requestedShuffleState)
        {
            IsShuffleActive = requestedShuffleState;
            return Record($"shuffle:{requestedShuffleState}");
        }
        public Task<bool> TryChangeAutoRepeatModeAsync(Windows.Media.MediaPlaybackAutoRepeatMode requestedAutoRepeatMode) =>
            Record($"repeat:{requestedAutoRepeatMode}");
        public Task<bool> TryChangePlaybackRateAsync(double requestedPlaybackRate) =>
            Record($"rate:{requestedPlaybackRate.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    private sealed class FakeMediaSessionManagerAdapter(
        IMediaSessionAdapter? current,
        params IMediaSessionAdapter[] sessions) : IMediaSessionManagerAdapter
    {
        public IMediaSessionAdapter? GetCurrentSession() => current;
        public IReadOnlyList<IMediaSessionAdapter> GetSessions() => sessions;
    }

    [Fact]
    public void PayloadParser_ParsesExtendedCommandMediaAndTargeting()
    {
        using var seekDoc = JsonDocument.Parse("""
        {
          "message": "command_media",
          "data": {
            "media_command": "seek",
            "media_package_name": "Spotify.exe",
            "position_ms": 92500
          }
        }
        """);
        var seek = NotificationPayloadParser.Parse(seekDoc.RootElement);
        Assert.True(seek.IsRemoteCommand);
        Assert.Equal("seek", seek.MediaCommand);
        Assert.NotNull(seek.MediaCommandRequest);
        Assert.Equal("Spotify.exe", seek.MediaCommandRequest!.TargetAppId);
        Assert.Equal(92.5, seek.MediaCommandRequest.PositionSeconds!.Value, 3);

        using var shuffleDoc = JsonDocument.Parse("""
        {
          "message": "command_media",
          "data": {
            "source_app_id": "MSEdge",
            "shuffle": true
          }
        }
        """);
        var shuffle = NotificationPayloadParser.Parse(shuffleDoc.RootElement);
        Assert.NotNull(shuffle.MediaCommandRequest);
        Assert.Equal("shuffle", shuffle.MediaCommandRequest!.Action);
        Assert.Equal("MSEdge", shuffle.MediaCommandRequest.TargetAppId);
        Assert.Equal("true", shuffle.MediaCommandRequest.ShuffleMode);

        using var repeatDoc = JsonDocument.Parse("""
        {
          "message": "command_media",
          "data": {
            "media_command": "repeat",
            "repeat_mode": "track"
          }
        }
        """);
        var repeat = NotificationPayloadParser.Parse(repeatDoc.RootElement);
        Assert.Equal("repeat", repeat.MediaCommandRequest!.Action);
        Assert.Equal("track", repeat.MediaCommandRequest.RepeatMode);

        using var rateDoc = JsonDocument.Parse("""
        {
          "message": "command_media",
          "data": {
            "media_command": "playback_rate",
            "value": 1.5
          }
        }
        """);
        var rate = NotificationPayloadParser.Parse(rateDoc.RootElement);
        Assert.Equal("playback_rate", rate.MediaCommandRequest!.Action);
        Assert.Equal(1.5, rate.MediaCommandRequest.PlaybackRate!.Value, 3);

        // Command-only shuffle toggle shouldn't confuse "shuffle" with an invalid boolean argument
        using var shuffleToggleDoc = JsonDocument.Parse("""
        {
          "message": "command_media",
          "data": {
            "command": "shuffle"
          }
        }
        """);
        var shuffleToggle = NotificationPayloadParser.Parse(shuffleToggleDoc.RootElement);
        Assert.Equal("shuffle", shuffleToggle.MediaCommandRequest!.Action);
        Assert.Null(shuffleToggle.MediaCommandRequest.ShuffleMode);
    }

    [Fact]
    public async Task MediaSessionController_TargetsSpecificAppAndDispatchesExtendedActions()
    {
        var spotify = new FakeMediaSessionAdapter
        {
            SourceAppUserModelId = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify",
            IsShuffleActive = false,
        };
        var edge = new FakeMediaSessionAdapter
        {
            SourceAppUserModelId = "MSEdge",
            IsShuffleActive = true,
        };
        var manager = new FakeMediaSessionManagerAdapter(edge, edge, spotify);
        int notifyCount = 0;
        var controller = new MediaSessionController(
            () => Task.FromResult<IMediaSessionManagerAdapter?>(manager),
            AppLogger.Shared,
            () => notifyCount++);

        // Default (no target) routes to current session (MSEdge)
        var r1 = await controller.ExecuteAsync(new MediaCommandRequest("play_pause"));
        Assert.True(r1.Succeeded);
        Assert.Equal("MSEdge", r1.TargetAppId);
        Assert.Contains("toggle", edge.Calls);

        // Targeting by friendly name / exe matches Spotify even when Edge is current
        var r2 = await controller.ExecuteAsync(new MediaCommandRequest("seek", TargetAppId: "Spotify.exe", PositionSeconds: 30));
        Assert.True(r2.Succeeded);
        Assert.Equal(spotify.SourceAppUserModelId, r2.TargetAppId);
        Assert.Contains($"seek:{TimeSpan.FromSeconds(30).Ticks}", spotify.Calls);

        // Shuffle toggle flips false -> true
        var r3 = await controller.ExecuteAsync(new MediaCommandRequest("shuffle", TargetAppId: "spotify", ShuffleMode: "toggle"));
        Assert.True(r3.Succeeded);
        Assert.Contains("shuffle:True", spotify.Calls);

        // Repeat, playback rate, fast_forward, rewind
        Assert.True((await controller.ExecuteAsync(new MediaCommandRequest("repeat", TargetAppId: "spotify", RepeatMode: "list"))).Succeeded);
        Assert.Contains("repeat:List", spotify.Calls);

        Assert.True((await controller.ExecuteAsync(new MediaCommandRequest("playback_rate", TargetAppId: "spotify", PlaybackRate: 1.25))).Succeeded);
        Assert.Contains("rate:1.25", spotify.Calls);

        Assert.True((await controller.ExecuteAsync(new MediaCommandRequest("fast_forward", TargetAppId: "spotify"))).Succeeded);
        Assert.Contains("fast_forward", spotify.Calls);

        Assert.True((await controller.ExecuteAsync(new MediaCommandRequest("rewind", TargetAppId: "spotify"))).Succeeded);
        Assert.Contains("rewind", spotify.Calls);

        Assert.Equal(7, notifyCount);
    }

    [Fact]
    public async Task MediaSessionController_DegradesGracefullyOnMissingTargetUnsupportedControlOrFailure()
    {
        var restricted = new FakeMediaSessionAdapter
        {
            SourceAppUserModelId = "VLC.exe",
            Controls = new MediaControlCapabilities(
                IsPlayEnabled: true,
                IsPauseEnabled: false,
                IsPlayPauseToggleEnabled: false,
                IsStopEnabled: false,
                IsNextEnabled: false,
                IsPreviousEnabled: false,
                IsFastForwardEnabled: false,
                IsRewindEnabled: false,
                IsPlaybackPositionEnabled: false,
                IsShuffleEnabled: false,
                IsRepeatEnabled: false,
                IsPlaybackRateEnabled: false),
        };
        var manager = new FakeMediaSessionManagerAdapter(restricted, restricted);
        int notifyCount = 0;
        var controller = new MediaSessionController(
            () => Task.FromResult<IMediaSessionManagerAdapter?>(manager),
            AppLogger.Shared,
            () => notifyCount++);

        var missing = await controller.ExecuteAsync(new MediaCommandRequest("play", TargetAppId: "NonExistentApp"));
        Assert.False(missing.Succeeded);
        Assert.Contains("NonExistentApp", missing.Reason);

        var unsupported = await controller.ExecuteAsync(new MediaCommandRequest("seek", PositionSeconds: 10));
        Assert.False(unsupported.Succeeded);
        Assert.Contains("does not support", unsupported.Reason);

        var unknown = await controller.ExecuteAsync(new MediaCommandRequest("explode"));
        Assert.False(unknown.Succeeded);

        restricted.ThrowOnCall = new InvalidOperationException("COM disconnected");
        var failed = await controller.ExecuteAsync(new MediaCommandRequest("play"));
        Assert.False(failed.Succeeded);
        Assert.Contains("COM disconnected", failed.Reason);

        Assert.Equal(0, notifyCount);
    }

    [Fact]
    public void ToastNotificationXmlBuilder_BuildsRichToastWithActionsReplyPriorityAndEscaping()
    {
        var json = """
        {
          "title": "Front Door & Porch <Cam>",
          "message": "Visitor detected & bell pressed",
          "hass_confirm_id": "conf-42",
          "data": {
            "subtitle": "Driveway",
            "tag": "door-tag",
            "group": "security",
            "priority": "urgent",
            "silent": true,
            "persistent": true,
            "url": "/lovelace/cameras?cam=front&live=1",
            "actions": [
              { "action": "UNLOCK", "title": "Unlock" },
              { "action": "REPLY", "title": "Reply", "reply_placeholder": "Say hi..." },
              { "action": "URI", "title": "Open View", "uri": "/lovelace/security" }
            ]
          }
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var parsed = NotificationPayloadParser.Parse(doc.RootElement);
        var xmlText = ToastNotificationXmlBuilder.Build(
            parsed,
            new Uri("file:///C:/app/Assets/AppLogo.png"),
            new Uri("file:///C:/temp/snapshot.jpg"));

        var xdoc = XDocument.Parse(xmlText);
        var toast = xdoc.Root!;
        Assert.Equal("toast", toast.Name.LocalName);
        Assert.Equal("urgent", toast.Attribute("scenario")?.Value);
        Assert.Equal("long", toast.Attribute("duration")?.Value);

        var launchParsed = ToastActivationArguments.Parse(toast.Attribute("launch")?.Value);
        Assert.Equal("/lovelace/cameras?cam=front&live=1", launchParsed.Url);
        Assert.Equal("conf-42", launchParsed.ConfirmId);

        var binding = toast.Element("visual")!.Element("binding")!;
        Assert.Equal("ToastGeneric", binding.Attribute("template")?.Value);
        var texts = binding.Elements("text").Select(e => e.Value).ToList();
        Assert.Equal(["Front Door & Porch <Cam>", "Driveway", "Visitor detected & bell pressed"], texts);

        var images = binding.Elements("image").ToList();
        Assert.Equal(2, images.Count);
        Assert.Equal("appLogoOverride", images[0].Attribute("placement")?.Value);
        Assert.Equal("file:///C:/app/Assets/AppLogo.png", images[0].Attribute("src")?.Value);
        Assert.Null(images[1].Attribute("placement"));
        Assert.Equal("file:///C:/temp/snapshot.jpg", images[1].Attribute("src")?.Value);

        // Windows Toast XML requires <input> before <action> elements
        var actionsElem = toast.Element("actions")!;
        var actionChildren = actionsElem.Elements().ToList();
        Assert.Equal("input", actionChildren[0].Name.LocalName);
        Assert.Equal(ToastActivationArguments.ReplyTextInputId, actionChildren[0].Attribute("id")?.Value);
        Assert.Equal("Say hi...", actionChildren[0].Attribute("placeHolderContent")?.Value);

        var buttons = actionsElem.Elements("action").ToList();
        Assert.Equal(3, buttons.Count);
        Assert.Equal("UNLOCK", ToastActivationArguments.Parse(buttons[0].Attribute("arguments")?.Value).Action);
        Assert.Equal(ToastActivationArguments.ReplyTextInputId, buttons[1].Attribute("hint-inputId")?.Value);
        Assert.Equal("REPLY", ToastActivationArguments.Parse(buttons[1].Attribute("arguments")?.Value).Action);
        Assert.Equal("/lovelace/security", ToastActivationArguments.Parse(buttons[2].Attribute("arguments")?.Value).Url);

        var audio = toast.Element("audio")!;
        Assert.Equal("true", audio.Attribute("silent")?.Value);
    }

    [Fact]
    public void ToastNotificationXmlBuilder_SimpleAndTagNormalization()
    {
        var xml = ToastNotificationXmlBuilder.BuildSimple("HA Windows", "Test <toast> & check");
        var xdoc = XDocument.Parse(xml);
        var texts = xdoc.Root!.Element("visual")!.Element("binding")!.Elements("text").Select(e => e.Value).ToList();
        Assert.Equal(["HA Windows", "Test <toast> & check"], texts);
        Assert.Null(xdoc.Root.Attribute("launch"));
        Assert.Null(xdoc.Root.Element("actions"));

        Assert.Null(ToastNotificationXmlBuilder.NormalizeTagOrGroup("   "));
        var longTag = new string('a', 100);
        Assert.Equal(ToastNotificationXmlBuilder.MaxTagOrGroupLength, ToastNotificationXmlBuilder.NormalizeTagOrGroup(longTag)!.Length);
    }

    [Fact]
    public void ToastActivationArguments_RoundTripsAndReadsUserInput()
    {
        var encoded = ToastActivationArguments.Encode(
            action: "REPLY",
            url: "/lovelace/default?a=1&b=2",
            confirmId: "cid-9");

        var parsed = ToastActivationArguments.Parse(
            encoded,
            new Dictionary<string, string> { [ToastActivationArguments.ReplyTextInputId] = "On my way" });

        Assert.Equal("REPLY", parsed.Action);
        Assert.Equal("/lovelace/default?a=1&b=2", parsed.Url);
        Assert.Equal("cid-9", parsed.ConfirmId);
        Assert.Equal("On my way", parsed.ReplyText);
        Assert.True(parsed.HasActionOrUrl);
    }
}
