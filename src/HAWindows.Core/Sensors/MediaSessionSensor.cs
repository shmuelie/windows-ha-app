using Windows.Media;
using Windows.Media.Control;

namespace HAWindows.Sensors;

public sealed record MediaSessionSnapshot(
    string PlaybackStatus,
    string? Title = null,
    string? Artist = null,
    string? Album = null,
    string? SourceAppId = null,
    string? PlaybackType = null,
    int SessionsCount = 0,
    bool? IsShuffleActive = null,
    string? RepeatMode = null,
    double? PlaybackRate = null,
    double? PositionSeconds = null,
    double? DurationSeconds = null,
    IReadOnlyList<string>? AvailableSessions = null,
    Dictionary<string, bool>? SupportedControls = null);

public sealed class MediaSessionSensor : ISensor
{
    private readonly Func<Task<MediaSessionSnapshot?>> _probe;

    public MediaSessionSensor() : this(ProbeCurrentSessionAsync) { }

    internal MediaSessionSensor(Func<Task<MediaSessionSnapshot?>> probe)
    {
        _probe = probe;
    }

    public string UniqueId => "media_session";
    public string Name => "Media Session";
    public string SensorType => "sensor";
    public string? Icon => "mdi:play-circle";
    public string? DeviceClass => null;
    public string? UnitOfMeasurement => null;
    public string? StateClass => null;
    public string? EntityCategory => "diagnostic";

    public async Task<object?> GetStateAsync()
    {
        try
        {
            var snapshot = await _probe();
            return string.IsNullOrWhiteSpace(snapshot?.PlaybackStatus) ? "idle" : snapshot.PlaybackStatus;
        }
        catch
        {
            return "idle";
        }
    }

    public async Task<Dictionary<string, object>?> GetAttributesAsync()
    {
        try
        {
            var snapshot = await _probe();
            if (snapshot == null)
            {
                return new Dictionary<string, object>
                {
                    ["sessions_count"] = 0,
                };
            }

            var attrs = new Dictionary<string, object>
            {
                ["sessions_count"] = snapshot.SessionsCount,
            };

            if (!string.IsNullOrWhiteSpace(snapshot.Title))
                attrs["title"] = snapshot.Title;
            if (!string.IsNullOrWhiteSpace(snapshot.Artist))
                attrs["artist"] = snapshot.Artist;
            if (!string.IsNullOrWhiteSpace(snapshot.Album))
                attrs["album"] = snapshot.Album;
            if (!string.IsNullOrWhiteSpace(snapshot.SourceAppId))
                attrs["source_app_id"] = snapshot.SourceAppId;
            if (!string.IsNullOrWhiteSpace(snapshot.PlaybackType))
                attrs["playback_type"] = snapshot.PlaybackType;
            if (snapshot.IsShuffleActive.HasValue)
                attrs["shuffle"] = snapshot.IsShuffleActive.Value;
            if (!string.IsNullOrWhiteSpace(snapshot.RepeatMode))
                attrs["repeat_mode"] = snapshot.RepeatMode;
            if (snapshot.PlaybackRate.HasValue && !double.IsNaN(snapshot.PlaybackRate.Value) && !double.IsInfinity(snapshot.PlaybackRate.Value))
                attrs["playback_rate"] = Math.Round(snapshot.PlaybackRate.Value, 2);
            if (snapshot.PositionSeconds.HasValue && snapshot.PositionSeconds.Value >= 0)
                attrs["position_seconds"] = Math.Round(snapshot.PositionSeconds.Value, 1);
            if (snapshot.DurationSeconds.HasValue && snapshot.DurationSeconds.Value > 0)
                attrs["duration_seconds"] = Math.Round(snapshot.DurationSeconds.Value, 1);
            if (snapshot.AvailableSessions is { Count: > 0 })
                attrs["available_sessions"] = snapshot.AvailableSessions.ToList();
            if (snapshot.SupportedControls is { Count: > 0 })
                attrs["supported_controls"] = new Dictionary<string, bool>(snapshot.SupportedControls);

            return attrs;
        }
        catch
        {
            return null;
        }
    }

    internal static string MapPlaybackStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus status) => status switch
    {
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "playing",
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "paused",
        GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => "stopped",
        _ => "idle",
    };

    internal static string? MapPlaybackType(MediaPlaybackType? type) => type switch
    {
        MediaPlaybackType.Music => "music",
        MediaPlaybackType.Video => "video",
        MediaPlaybackType.Image => "image",
        _ => null,
    };

    internal static string? MapRepeatMode(MediaPlaybackAutoRepeatMode? mode) => mode switch
    {
        MediaPlaybackAutoRepeatMode.None => "none",
        MediaPlaybackAutoRepeatMode.Track => "track",
        MediaPlaybackAutoRepeatMode.List => "list",
        _ => null,
    };

    private static async Task<MediaSessionSnapshot?> ProbeCurrentSessionAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (manager == null)
            return new MediaSessionSnapshot("idle", SessionsCount: 0);

        var rawSessions = manager.GetSessions();
        var sessionsCount = rawSessions?.Count ?? 0;
        var availableSessions = rawSessions?
            .Select(s => s?.SourceAppUserModelId)
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var session = manager.GetCurrentSession();
        if (session == null)
            return new MediaSessionSnapshot("idle", SessionsCount: sessionsCount, AvailableSessions: availableSessions);

        var playbackInfo = session.GetPlaybackInfo();
        var status = playbackInfo != null
            ? MapPlaybackStatus(playbackInfo.PlaybackStatus)
            : "idle";
        var playbackType = MapPlaybackType(playbackInfo?.PlaybackType);
        var shuffleActive = playbackInfo?.IsShuffleActive;
        var repeatMode = MapRepeatMode(playbackInfo?.AutoRepeatMode);
        var playbackRate = playbackInfo?.PlaybackRate;

        Dictionary<string, bool>? supportedControls = null;
        if (playbackInfo?.Controls is { } c)
        {
            supportedControls = new Dictionary<string, bool>
            {
                ["play"] = c.IsPlayEnabled,
                ["pause"] = c.IsPauseEnabled,
                ["play_pause"] = c.IsPlayPauseToggleEnabled,
                ["stop"] = c.IsStopEnabled,
                ["next"] = c.IsNextEnabled,
                ["previous"] = c.IsPreviousEnabled,
                ["fast_forward"] = c.IsFastForwardEnabled,
                ["rewind"] = c.IsRewindEnabled,
                ["seek"] = c.IsPlaybackPositionEnabled,
                ["shuffle"] = c.IsShuffleEnabled,
                ["repeat"] = c.IsRepeatEnabled,
                ["playback_rate"] = c.IsPlaybackRateEnabled,
            };
        }

        double? positionSeconds = null;
        double? durationSeconds = null;
        try
        {
            var timeline = session.GetTimelineProperties();
            if (timeline != null)
            {
                var duration = timeline.EndTime - timeline.StartTime;
                if (duration > TimeSpan.Zero)
                    durationSeconds = duration.TotalSeconds;
                if (timeline.Position >= TimeSpan.Zero)
                    positionSeconds = timeline.Position.TotalSeconds;
            }
        }
        catch { }

        string? title = null;
        string? artist = null;
        string? album = null;
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (props != null)
            {
                title = string.IsNullOrWhiteSpace(props.Title) ? null : props.Title.Trim();
                artist = string.IsNullOrWhiteSpace(props.Artist) ? null : props.Artist.Trim();
                album = string.IsNullOrWhiteSpace(props.AlbumTitle) ? null : props.AlbumTitle.Trim();
            }
        }
        catch { }

        return new MediaSessionSnapshot(
            PlaybackStatus: status,
            Title: title,
            Artist: artist,
            Album: album,
            SourceAppId: string.IsNullOrWhiteSpace(session.SourceAppUserModelId) ? null : session.SourceAppUserModelId,
            PlaybackType: playbackType,
            SessionsCount: sessionsCount,
            IsShuffleActive: shuffleActive,
            RepeatMode: repeatMode,
            PlaybackRate: playbackRate,
            PositionSeconds: positionSeconds,
            DurationSeconds: durationSeconds,
            AvailableSessions: availableSessions,
            SupportedControls: supportedControls);
    }
}
