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
    int SessionsCount = 0);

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

    private static async Task<MediaSessionSnapshot?> ProbeCurrentSessionAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        if (manager == null)
            return new MediaSessionSnapshot("idle", SessionsCount: 0);

        var sessionsCount = manager.GetSessions()?.Count ?? 0;
        var session = manager.GetCurrentSession();
        if (session == null)
            return new MediaSessionSnapshot("idle", SessionsCount: sessionsCount);

        var playbackInfo = session.GetPlaybackInfo();
        var status = playbackInfo != null
            ? MapPlaybackStatus(playbackInfo.PlaybackStatus)
            : "idle";
        var playbackType = MapPlaybackType(playbackInfo?.PlaybackType);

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
            SessionsCount: sessionsCount);
    }
}
