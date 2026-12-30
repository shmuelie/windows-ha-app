using Windows.Media;
using Windows.Media.Control;

namespace HAWindows.Services;

public sealed record MediaCommandRequest(
    string Action,
    string? TargetAppId = null,
    double? PositionSeconds = null,
    string? ShuffleMode = null,
    string? RepeatMode = null,
    double? PlaybackRate = null);

public sealed record MediaCommandResult(
    bool Succeeded,
    string? TargetAppId,
    string? Reason = null);

/// <summary>
/// AppContainer-safe, Native AOT-safe controller for Windows Global System Media Transport Controls (GSMTC).
/// </summary>
public interface IMediaSessionController
{
    Task<MediaCommandResult> ExecuteAsync(MediaCommandRequest request, CancellationToken ct = default);
}

internal readonly record struct MediaControlCapabilities(
    bool IsPlayEnabled,
    bool IsPauseEnabled,
    bool IsPlayPauseToggleEnabled,
    bool IsStopEnabled,
    bool IsNextEnabled,
    bool IsPreviousEnabled,
    bool IsFastForwardEnabled,
    bool IsRewindEnabled,
    bool IsPlaybackPositionEnabled,
    bool IsShuffleEnabled,
    bool IsRepeatEnabled,
    bool IsPlaybackRateEnabled);

internal interface IMediaSessionAdapter
{
    string SourceAppUserModelId { get; }
    bool? IsShuffleActive { get; }
    MediaControlCapabilities Controls { get; }
    Task<bool> TryTogglePlayPauseAsync();
    Task<bool> TryPlayAsync();
    Task<bool> TryPauseAsync();
    Task<bool> TryStopAsync();
    Task<bool> TrySkipNextAsync();
    Task<bool> TrySkipPreviousAsync();
    Task<bool> TryFastForwardAsync();
    Task<bool> TryRewindAsync();
    Task<bool> TryChangePlaybackPositionAsync(long requestedPlaybackPositionTicks);
    Task<bool> TryChangeShuffleActiveAsync(bool requestedShuffleState);
    Task<bool> TryChangeAutoRepeatModeAsync(MediaPlaybackAutoRepeatMode requestedAutoRepeatMode);
    Task<bool> TryChangePlaybackRateAsync(double requestedPlaybackRate);
}

internal interface IMediaSessionManagerAdapter
{
    IMediaSessionAdapter? GetCurrentSession();
    IReadOnlyList<IMediaSessionAdapter> GetSessions();
}

public sealed class MediaSessionController : IMediaSessionController
{
    private const double MinPlaybackRate = 0.05;
    private const double MaxPlaybackRate = 16.0;

    private readonly Func<Task<IMediaSessionManagerAdapter?>> _managerFactory;
    private readonly AppLogger _logger;
    private readonly Action? _onMediaStateChanged;

    public MediaSessionController(AppLogger logger, Action? onMediaStateChanged = null)
        : this(RequestWindowsManagerAsync, logger, onMediaStateChanged)
    {
    }

    internal MediaSessionController(
        Func<Task<IMediaSessionManagerAdapter?>> managerFactory,
        AppLogger? logger = null,
        Action? onMediaStateChanged = null)
    {
        _managerFactory = managerFactory ?? throw new ArgumentNullException(nameof(managerFactory));
        _logger = logger ?? AppLogger.Shared;
        _onMediaStateChanged = onMediaStateChanged;
    }

    public async Task<MediaCommandResult> ExecuteAsync(MediaCommandRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();

        var action = (request.Action ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(action))
        {
            _logger.Warning("MediaSession", "Ignored empty command_media action.");
            return new MediaCommandResult(false, null, "Media command action is empty.");
        }

        IMediaSessionManagerAdapter? manager;
        try
        {
            manager = await _managerFactory();
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaSession", $"Failed to access Windows GSMTC session manager: {ex.Message}");
            return new MediaCommandResult(false, null, $"GSMTC unavailable: {ex.Message}");
        }

        if (manager == null)
        {
            _logger.Warning("MediaSession", "Windows GSMTC session manager is unavailable.");
            return new MediaCommandResult(false, null, "GSMTC session manager is unavailable.");
        }

        var session = SelectSession(manager, request.TargetAppId);
        if (session == null)
        {
            var available = manager.GetSessions()
                .Select(s => s.SourceAppUserModelId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToArray();
            var reason = string.IsNullOrWhiteSpace(request.TargetAppId)
                ? "No active Windows media session found."
                : $"No Windows media session matched '{request.TargetAppId}' (available: {(available.Length > 0 ? string.Join(", ", available) : "none")}).";
            _logger.Warning("MediaSession", reason);
            return new MediaCommandResult(false, null, reason);
        }

        var targetId = session.SourceAppUserModelId;
        var controls = session.Controls;

        try
        {
            bool succeeded;
            switch (action)
            {
                case "play_pause":
                case "toggle":
                    if (!controls.IsPlayPauseToggleEnabled && !controls.IsPlayEnabled && !controls.IsPauseEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryTogglePlayPauseAsync();
                    break;

                case "play":
                    if (!controls.IsPlayEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryPlayAsync();
                    break;

                case "pause":
                    if (!controls.IsPauseEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryPauseAsync();
                    break;

                case "stop":
                    if (!controls.IsStopEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryStopAsync();
                    break;

                case "next":
                    if (!controls.IsNextEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TrySkipNextAsync();
                    break;

                case "previous":
                    if (!controls.IsPreviousEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TrySkipPreviousAsync();
                    break;

                case "fast_forward":
                    if (!controls.IsFastForwardEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryFastForwardAsync();
                    break;

                case "rewind":
                    if (!controls.IsRewindEnabled)
                        return Unsupported(action, targetId);
                    succeeded = await session.TryRewindAsync();
                    break;

                case "seek":
                case "position":
                    if (!controls.IsPlaybackPositionEnabled)
                        return Unsupported(action, targetId);
                    if (request.PositionSeconds is not double posSeconds ||
                        double.IsNaN(posSeconds) ||
                        double.IsInfinity(posSeconds) ||
                        posSeconds < 0)
                    {
                        var reason = $"Invalid seek position for '{targetId}'. Expected a non-negative number of seconds.";
                        _logger.Warning("MediaSession", reason);
                        return new MediaCommandResult(false, targetId, reason);
                    }
                    var ticks = TimeSpan.FromSeconds(posSeconds).Ticks;
                    succeeded = await session.TryChangePlaybackPositionAsync(ticks);
                    break;

                case "shuffle":
                    if (!controls.IsShuffleEnabled)
                        return Unsupported(action, targetId);
                    if (!TryResolveShuffleState(request.ShuffleMode, session.IsShuffleActive, out var desiredShuffle))
                    {
                        var reason = $"Invalid shuffle value '{request.ShuffleMode}' for '{targetId}'. Expected true, false, or toggle.";
                        _logger.Warning("MediaSession", reason);
                        return new MediaCommandResult(false, targetId, reason);
                    }
                    succeeded = await session.TryChangeShuffleActiveAsync(desiredShuffle);
                    break;

                case "repeat":
                    if (!controls.IsRepeatEnabled)
                        return Unsupported(action, targetId);
                    if (!TryParseRepeatMode(request.RepeatMode, out var repeatMode))
                    {
                        var reason = $"Invalid repeat mode '{request.RepeatMode}' for '{targetId}'. Expected none, track, or list.";
                        _logger.Warning("MediaSession", reason);
                        return new MediaCommandResult(false, targetId, reason);
                    }
                    succeeded = await session.TryChangeAutoRepeatModeAsync(repeatMode);
                    break;

                case "playback_rate":
                case "rate":
                    if (!controls.IsPlaybackRateEnabled)
                        return Unsupported(action, targetId);
                    if (request.PlaybackRate is not double rate ||
                        double.IsNaN(rate) ||
                        double.IsInfinity(rate) ||
                        rate < MinPlaybackRate ||
                        rate > MaxPlaybackRate)
                    {
                        var reason = $"Invalid playback rate '{request.PlaybackRate}' for '{targetId}'. Expected a number between {MinPlaybackRate} and {MaxPlaybackRate}.";
                        _logger.Warning("MediaSession", reason);
                        return new MediaCommandResult(false, targetId, reason);
                    }
                    succeeded = await session.TryChangePlaybackRateAsync(rate);
                    break;

                default:
                {
                    var reason = $"Unknown command_media action '{request.Action}'.";
                    _logger.Warning("MediaSession", reason);
                    return new MediaCommandResult(false, targetId, reason);
                }
            }

            if (succeeded)
            {
                _onMediaStateChanged?.Invoke();
                return new MediaCommandResult(true, targetId);
            }

            var rejectReason = $"Media session '{targetId}' rejected action '{action}'.";
            _logger.Warning("MediaSession", rejectReason);
            return new MediaCommandResult(false, targetId, rejectReason);
        }
        catch (Exception ex)
        {
            var reason = $"Media action '{action}' failed on '{targetId}': {ex.Message}";
            _logger.Warning("MediaSession", reason);
            return new MediaCommandResult(false, targetId, reason);
        }
    }

    private MediaCommandResult Unsupported(string action, string targetId)
    {
        var reason = $"Media session '{targetId}' does not support '{action}'.";
        _logger.Warning("MediaSession", reason);
        return new MediaCommandResult(false, targetId, reason);
    }

    internal static IMediaSessionAdapter? SelectSession(IMediaSessionManagerAdapter manager, string? targetAppId)
    {
        if (string.IsNullOrWhiteSpace(targetAppId))
            return manager.GetCurrentSession();

        var needle = targetAppId.Trim();
        var sessions = manager.GetSessions();
        if (sessions.Count == 0)
            return null;

        // 1. Exact case-insensitive match on full SourceAppUserModelId
        foreach (var s in sessions)
        {
            if (string.Equals(s.SourceAppUserModelId, needle, StringComparison.OrdinalIgnoreCase))
                return s;
        }

        // 2. Executable filename or AUMID suffix match (e.g. "Spotify" / "Spotify.exe" matches "...!Spotify" or "Spotify.exe")
        var normalizedNeedle = StripExeSuffix(needle);
        foreach (var s in sessions)
        {
            var id = s.SourceAppUserModelId;
            if (string.IsNullOrWhiteSpace(id)) continue;

            var tail = ExtractAppToken(id);
            if (string.Equals(tail, needle, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(StripExeSuffix(tail), normalizedNeedle, StringComparison.OrdinalIgnoreCase))
            {
                return s;
            }
        }

        // 3. Substring match on SourceAppUserModelId (e.g. "spotify" inside "SpotifyAB.SpotifyMusic_...!App")
        foreach (var s in sessions)
        {
            if (!string.IsNullOrWhiteSpace(s.SourceAppUserModelId) &&
                s.SourceAppUserModelId.Contains(normalizedNeedle, StringComparison.OrdinalIgnoreCase))
            {
                return s;
            }
        }

        return null;
    }

    private static string ExtractAppToken(string sourceAppId)
    {
        var bang = sourceAppId.LastIndexOf('!');
        if (bang >= 0 && bang + 1 < sourceAppId.Length)
            return sourceAppId[(bang + 1)..];

        var slash = sourceAppId.LastIndexOfAny(['\\', '/']);
        if (slash >= 0 && slash + 1 < sourceAppId.Length)
            return sourceAppId[(slash + 1)..];

        return sourceAppId;
    }

    private static string StripExeSuffix(string value) =>
        value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && value.Length > 4
            ? value[..^4]
            : value;

    internal static bool TryResolveShuffleState(string? shuffleArg, bool? currentShuffle, out bool desiredState)
    {
        var normalized = (shuffleArg ?? "").Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "" or "toggle":
                desiredState = !(currentShuffle ?? false);
                return true;
            case "true" or "on" or "1":
                desiredState = true;
                return true;
            case "false" or "off" or "0":
                desiredState = false;
                return true;
            default:
                desiredState = false;
                return false;
        }
    }

    internal static bool TryParseRepeatMode(string? repeatArg, out MediaPlaybackAutoRepeatMode mode)
    {
        switch ((repeatArg ?? "").Trim().ToLowerInvariant())
        {
            case "none" or "off":
                mode = MediaPlaybackAutoRepeatMode.None;
                return true;
            case "track" or "one" or "single":
                mode = MediaPlaybackAutoRepeatMode.Track;
                return true;
            case "list" or "all" or "playlist":
                mode = MediaPlaybackAutoRepeatMode.List;
                return true;
            default:
                mode = MediaPlaybackAutoRepeatMode.None;
                return false;
        }
    }

    private static async Task<IMediaSessionManagerAdapter?> RequestWindowsManagerAsync()
    {
        var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
        return manager != null ? new WindowsMediaSessionManagerAdapter(manager) : null;
    }

    private sealed class WindowsMediaSessionManagerAdapter(GlobalSystemMediaTransportControlsSessionManager inner)
        : IMediaSessionManagerAdapter
    {
        public IMediaSessionAdapter? GetCurrentSession()
        {
            var current = inner.GetCurrentSession();
            return current != null ? new WindowsMediaSessionAdapter(current) : null;
        }

        public IReadOnlyList<IMediaSessionAdapter> GetSessions()
        {
            var raw = inner.GetSessions();
            if (raw == null || raw.Count == 0)
                return [];

            var list = new List<IMediaSessionAdapter>(raw.Count);
            foreach (var session in raw)
            {
                if (session != null)
                    list.Add(new WindowsMediaSessionAdapter(session));
            }
            return list;
        }
    }

    private sealed class WindowsMediaSessionAdapter(GlobalSystemMediaTransportControlsSession inner)
        : IMediaSessionAdapter
    {
        public string SourceAppUserModelId => inner.SourceAppUserModelId ?? "";

        public bool? IsShuffleActive
        {
            get
            {
                try { return inner.GetPlaybackInfo()?.IsShuffleActive; }
                catch { return null; }
            }
        }

        public MediaControlCapabilities Controls
        {
            get
            {
                try
                {
                    var c = inner.GetPlaybackInfo()?.Controls;
                    if (c == null)
                        return default;

                    return new MediaControlCapabilities(
                        IsPlayEnabled: c.IsPlayEnabled,
                        IsPauseEnabled: c.IsPauseEnabled,
                        IsPlayPauseToggleEnabled: c.IsPlayPauseToggleEnabled,
                        IsStopEnabled: c.IsStopEnabled,
                        IsNextEnabled: c.IsNextEnabled,
                        IsPreviousEnabled: c.IsPreviousEnabled,
                        IsFastForwardEnabled: c.IsFastForwardEnabled,
                        IsRewindEnabled: c.IsRewindEnabled,
                        IsPlaybackPositionEnabled: c.IsPlaybackPositionEnabled,
                        IsShuffleEnabled: c.IsShuffleEnabled,
                        IsRepeatEnabled: c.IsRepeatEnabled,
                        IsPlaybackRateEnabled: c.IsPlaybackRateEnabled);
                }
                catch
                {
                    return default;
                }
            }
        }

        public async Task<bool> TryTogglePlayPauseAsync() => await inner.TryTogglePlayPauseAsync();
        public async Task<bool> TryPlayAsync() => await inner.TryPlayAsync();
        public async Task<bool> TryPauseAsync() => await inner.TryPauseAsync();
        public async Task<bool> TryStopAsync() => await inner.TryStopAsync();
        public async Task<bool> TrySkipNextAsync() => await inner.TrySkipNextAsync();
        public async Task<bool> TrySkipPreviousAsync() => await inner.TrySkipPreviousAsync();
        public async Task<bool> TryFastForwardAsync() => await inner.TryFastForwardAsync();
        public async Task<bool> TryRewindAsync() => await inner.TryRewindAsync();
        public async Task<bool> TryChangePlaybackPositionAsync(long requestedPlaybackPositionTicks) =>
            await inner.TryChangePlaybackPositionAsync(requestedPlaybackPositionTicks);
        public async Task<bool> TryChangeShuffleActiveAsync(bool requestedShuffleState) =>
            await inner.TryChangeShuffleActiveAsync(requestedShuffleState);
        public async Task<bool> TryChangeAutoRepeatModeAsync(MediaPlaybackAutoRepeatMode requestedAutoRepeatMode) =>
            await inner.TryChangeAutoRepeatModeAsync(requestedAutoRepeatMode);
        public async Task<bool> TryChangePlaybackRateAsync(double requestedPlaybackRate) =>
            await inner.TryChangePlaybackRateAsync(requestedPlaybackRate);
    }
}
