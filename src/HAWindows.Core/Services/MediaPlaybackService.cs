using System.Net.Http.Headers;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace HAWindows.Services;

public enum MediaPlaybackState
{
    Idle = 0,
    Playing = 1,
    Paused = 2,
    Stopped = 3,
    Failed = 4,
}

public sealed record PlayMediaCommand(
    string? MediaUrl,
    string? ControlAction,
    double? VolumeFraction,
    bool Loop,
    string? Title);

public sealed record TtsCommand(
    string? Text,
    string? MediaUrl,
    double? VolumeFraction,
    string? Voice);

public sealed record MediaPlaybackResult(
    bool Succeeded,
    MediaPlaybackState State,
    string? ErrorMessage = null);

/// <summary>
/// AppContainer-safe, Native AOT-safe device media playback and local Windows TTS service.
/// Operates independently of any XAML window so announcements play even when minimized to tray.
/// </summary>
public interface IMediaPlaybackService : IDisposable
{
    MediaPlaybackState State { get; }
    event Action<MediaPlaybackState>? StateChanged;

    Task<MediaPlaybackResult> PlayMediaAsync(PlayMediaCommand command, CancellationToken ct = default);
    Task<MediaPlaybackResult> SpeakTtsAsync(TtsCommand command, CancellationToken ct = default);
    Task<MediaPlaybackResult> PlayDirectUriAsync(
        Uri uri,
        double? volumeFraction = null,
        string? title = null,
        bool loop = false,
        CancellationToken ct = default);
    Task PauseAsync(CancellationToken ct = default);
    Task ResumeAsync(CancellationToken ct = default);
    Task StopAsync(CancellationToken ct = default);
}

internal interface IMediaPlaybackBackend : IDisposable
{
    event Action? PlaybackEnded;
    event Action<string>? PlaybackFailed;

    Task PlayUriAsync(Uri uri, double? volumeFraction, bool loop, string? title, CancellationToken ct);
    Task SpeakTextAsync(string text, double? volumeFraction, string? voice, CancellationToken ct);
    void Pause();
    void Resume();
    void Stop();
}

public sealed partial class MediaPlaybackService : IMediaPlaybackService
{
    private const int MaxCachedMediaFiles = 10;

    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly AppLogger _logger;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly IMediaPlaybackBackend _backend;
    private readonly SemaphoreSlim _playbackLock = new(1, 1);
    private bool _disposed;

    public MediaPlaybackState State { get; private set; } = MediaPlaybackState.Idle;
    public event Action<MediaPlaybackState>? StateChanged;

    public MediaPlaybackService(
        SettingsService settings,
        TokenService tokenService,
        AppLogger? logger = null)
        : this(
            settings,
            tokenService,
            new WindowsMediaPlaybackBackend(),
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) },
            ownsHttpClient: true,
            logger)
    {
    }

    internal MediaPlaybackService(
        SettingsService settings,
        TokenService tokenService,
        IMediaPlaybackBackend backend,
        HttpClient? httpClient = null,
        bool ownsHttpClient = false,
        AppLogger? logger = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tokenService = tokenService ?? throw new ArgumentNullException(nameof(tokenService));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _httpClient = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _ownsHttpClient = httpClient == null || ownsHttpClient;
        _logger = logger ?? AppLogger.Shared;

        _backend.PlaybackEnded += OnBackendPlaybackEnded;
        _backend.PlaybackFailed += OnBackendPlaybackFailed;
    }

    public async Task<MediaPlaybackResult> PlayMediaAsync(PlayMediaCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_disposed)
            return new MediaPlaybackResult(false, MediaPlaybackState.Stopped, "MediaPlaybackService is disposed.");

        if (!string.IsNullOrWhiteSpace(command.ControlAction))
        {
            switch (command.ControlAction.Trim().ToLowerInvariant())
            {
                case "stop":
                    await StopAsync(ct);
                    return new MediaPlaybackResult(true, State);
                case "pause":
                    await PauseAsync(ct);
                    return new MediaPlaybackResult(true, State);
                case "resume":
                    await ResumeAsync(ct);
                    return new MediaPlaybackResult(true, State);
            }
        }

        if (!RemoteCommandPolicy.TryValidateMediaUrl(command.MediaUrl, out var urlError))
        {
            _logger.Warning("MediaPlayback", $"Rejected command_play_media URL: {urlError}");
            return new MediaPlaybackResult(false, State, urlError);
        }

        var resolvedUri = await ResolvePlayableUriAsync(command.MediaUrl!, ct);
        if (resolvedUri == null)
        {
            const string err = "Failed to resolve or fetch media URL.";
            _logger.Warning("MediaPlayback", err);
            SetState(MediaPlaybackState.Failed);
            return new MediaPlaybackResult(false, State, err);
        }

        return await PlayResolvedUriInternalAsync(
            resolvedUri,
            RemoteCommandPolicy.NormalizeVolumeFraction(command.VolumeFraction),
            command.Loop,
            command.Title ?? "Home Assistant Media",
            ct);
    }

    public async Task<MediaPlaybackResult> SpeakTtsAsync(TtsCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (_disposed)
            return new MediaPlaybackResult(false, MediaPlaybackState.Stopped, "MediaPlaybackService is disposed.");

        var volume = RemoteCommandPolicy.NormalizeVolumeFraction(command.VolumeFraction);

        if (!string.IsNullOrWhiteSpace(command.MediaUrl))
        {
            if (!RemoteCommandPolicy.TryValidateMediaUrl(command.MediaUrl, out var urlError))
            {
                _logger.Warning("MediaPlayback", $"Rejected TTS audio URL: {urlError}");
                return new MediaPlaybackResult(false, State, urlError);
            }

            var resolvedUri = await ResolvePlayableUriAsync(command.MediaUrl, ct);
            if (resolvedUri != null)
            {
                return await PlayResolvedUriInternalAsync(
                    resolvedUri,
                    volume,
                    loop: false,
                    title: "Home Assistant Announcement",
                    ct);
            }
        }

        if (string.IsNullOrWhiteSpace(command.Text))
        {
            const string err = "TTS announcement text is empty.";
            _logger.Warning("MediaPlayback", err);
            return new MediaPlaybackResult(false, State, err);
        }

        await _playbackLock.WaitAsync(ct);
        try
        {
            if (_disposed)
                return new MediaPlaybackResult(false, MediaPlaybackState.Stopped, "MediaPlaybackService is disposed.");

            await _backend.SpeakTextAsync(command.Text.Trim(), volume, command.Voice, ct);
            SetState(MediaPlaybackState.Playing);
            return new MediaPlaybackResult(true, State);
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaPlayback", $"TTS speech synthesis failed: {ex.Message}");
            SetState(MediaPlaybackState.Failed);
            return new MediaPlaybackResult(false, State, ex.Message);
        }
        finally
        {
            _playbackLock.Release();
        }
    }

    public async Task<MediaPlaybackResult> PlayDirectUriAsync(
        Uri uri,
        double? volumeFraction = null,
        string? title = null,
        bool loop = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (_disposed)
            return new MediaPlaybackResult(false, MediaPlaybackState.Stopped, "MediaPlaybackService is disposed.");

        if (!RemoteCommandPolicy.TryValidateMediaUrl(uri.AbsoluteUri, out var urlError))
        {
            _logger.Warning("MediaPlayback", $"Rejected direct playback URI: {urlError}");
            return new MediaPlaybackResult(false, State, urlError);
        }

        var resolvedUri = await ResolvePlayableUriAsync(uri.AbsoluteUri, ct);
        if (resolvedUri == null)
        {
            SetState(MediaPlaybackState.Failed);
            return new MediaPlaybackResult(false, State, "Unable to resolve playback URI.");
        }

        return await PlayResolvedUriInternalAsync(
            resolvedUri,
            RemoteCommandPolicy.NormalizeVolumeFraction(volumeFraction),
            loop,
            title ?? "Home Assistant Assist",
            ct);
    }

    public async Task PauseAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        await _playbackLock.WaitAsync(ct);
        try
        {
            if (_disposed) return;
            _backend.Pause();
            if (State == MediaPlaybackState.Playing)
                SetState(MediaPlaybackState.Paused);
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaPlayback", $"Pause failed: {ex.Message}");
        }
        finally
        {
            _playbackLock.Release();
        }
    }

    public async Task ResumeAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        await _playbackLock.WaitAsync(ct);
        try
        {
            if (_disposed) return;
            _backend.Resume();
            if (State == MediaPlaybackState.Paused)
                SetState(MediaPlaybackState.Playing);
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaPlayback", $"Resume failed: {ex.Message}");
        }
        finally
        {
            _playbackLock.Release();
        }
    }

    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_disposed) return;
        await _playbackLock.WaitAsync(ct);
        try
        {
            if (_disposed) return;
            _backend.Stop();
            SetState(MediaPlaybackState.Stopped);
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaPlayback", $"Stop failed: {ex.Message}");
        }
        finally
        {
            _playbackLock.Release();
        }
    }

    private async Task<MediaPlaybackResult> PlayResolvedUriInternalAsync(
        Uri uri,
        double? volumeFraction,
        bool loop,
        string? title,
        CancellationToken ct)
    {
        await _playbackLock.WaitAsync(ct);
        try
        {
            if (_disposed)
                return new MediaPlaybackResult(false, MediaPlaybackState.Stopped, "MediaPlaybackService is disposed.");

            await _backend.PlayUriAsync(uri, volumeFraction, loop, title, ct);
            SetState(MediaPlaybackState.Playing);
            return new MediaPlaybackResult(true, State);
        }
        catch (Exception ex)
        {
            _logger.Warning("MediaPlayback", $"Media playback failed: {ex.Message}");
            SetState(MediaPlaybackState.Failed);
            return new MediaPlaybackResult(false, State, ex.Message);
        }
        finally
        {
            _playbackLock.Release();
        }
    }

    internal async Task<Uri?> ResolvePlayableUriAsync(string rawUrl, CancellationToken ct)
    {
        var trimmed = rawUrl.Trim();
        var serverUrl = _settings.Data.ServerUrl?.TrimEnd('/');
        var remoteUiUrl = _settings.Data.RemoteUiUrl?.TrimEnd('/');
        bool isHaRelative = trimmed.StartsWith('/');
        Uri? targetUri;

        if (isHaRelative)
        {
            var baseUrl = !string.IsNullOrEmpty(serverUrl) ? serverUrl : remoteUiUrl;
            if (string.IsNullOrEmpty(baseUrl) || !Uri.TryCreate($"{baseUrl}{trimmed}", UriKind.Absolute, out targetUri))
                return null;
        }
        else if (!Uri.TryCreate(trimmed, UriKind.Absolute, out targetUri))
        {
            return null;
        }

        if (targetUri.Scheme is not ("http" or "https"))
            return null;

        bool isSameOriginAsHa = MatchesOrigin(targetUri, serverUrl) || MatchesOrigin(targetUri, remoteUiUrl);
        if (!isHaRelative && !isSameOriginAsHa)
            return targetUri;

        // Download authenticated HA-hosted audio to a bounded local temp file so WinRT MediaPlayer can play it reliably
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, targetUri);
            var token = await _tokenService.GetAccessTokenAsync();
            if (!string.IsNullOrEmpty(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!resp.IsSuccessStatusCode)
            {
                _logger.Warning("MediaPlayback", $"Authenticated media fetch returned HTTP {(int)resp.StatusCode}.");
                return null;
            }

            var ext = resp.Content.Headers.ContentType?.MediaType switch
            {
                "audio/mpeg" or "audio/mp3" => ".mp3",
                "audio/wav" or "audio/x-wav" or "audio/wave" => ".wav",
                "audio/ogg" or "application/ogg" => ".ogg",
                "audio/flac" => ".flac",
                "audio/mp4" or "audio/aac" or "audio/x-m4a" => ".m4a",
                _ => Path.GetExtension(targetUri.AbsolutePath) is { Length: > 0 and <= 8 } pathExt ? pathExt : ".mp3",
            };

            var cacheDir = Path.Combine(Path.GetTempPath(), "HAWindows", "media");
            Directory.CreateDirectory(cacheDir);
            PruneMediaCache(cacheDir);

            var filePath = Path.Combine(cacheDir, $"{Guid.NewGuid():N}{ext}");
            try
            {
                await using var fs = File.Create(filePath);
                await resp.Content.CopyToAsync(fs, ct);
            }
            catch
            {
                try { File.Delete(filePath); } catch { }
                throw;
            }

            return new Uri(filePath);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.Warning("MediaPlayback", $"Failed to download HA-hosted media: {ex.Message}");
            return null;
        }
    }

    private static bool MatchesOrigin(Uri targetUri, string? baseUrl)
    {
        if (string.IsNullOrEmpty(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var haUri))
            return false;

        return string.Equals(targetUri.Scheme, haUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(targetUri.Host, haUri.Host, StringComparison.OrdinalIgnoreCase) &&
               targetUri.Port == haUri.Port;
    }

    private static void PruneMediaCache(string cacheDir)
    {
        try
        {
            var files = new DirectoryInfo(cacheDir)
                .GetFiles()
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            var cutoff = DateTime.UtcNow.AddHours(-24);
            for (int i = 0; i < files.Count; i++)
            {
                if (i >= MaxCachedMediaFiles - 1 || files[i].LastWriteTimeUtc < cutoff)
                {
                    try { files[i].Delete(); } catch { }
                }
            }
        }
        catch { }
    }

    private void OnBackendPlaybackEnded() => SetState(MediaPlaybackState.Idle);

    private void OnBackendPlaybackFailed(string error)
    {
        _logger.Warning("MediaPlayback", $"MediaPlayer reported playback failure: {error}");
        SetState(MediaPlaybackState.Failed);
    }

    private void SetState(MediaPlaybackState next)
    {
        if (State == next) return;
        State = next;
        StateChanged?.Invoke(next);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _backend.PlaybackEnded -= OnBackendPlaybackEnded;
        _backend.PlaybackFailed -= OnBackendPlaybackFailed;
        try { _backend.Dispose(); } catch { }
        if (_ownsHttpClient)
        {
            try { _httpClient.Dispose(); } catch { }
        }
        _playbackLock.Dispose();
    }

    private sealed partial class WindowsMediaPlaybackBackend : IMediaPlaybackBackend
    {
        private MediaPlayer? _player;
        private SpeechSynthesizer? _synthesizer;
        private SpeechSynthesisStream? _activeTtsStream;
        private bool _disposed;

        public event Action? PlaybackEnded;
        public event Action<string>? PlaybackFailed;

        private MediaPlayer EnsurePlayer()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_player != null)
                return _player;

            var player = new MediaPlayer
            {
                AutoPlay = false,
                AudioCategory = MediaPlayerAudioCategory.Communications,
            };
            player.MediaEnded += OnMediaEnded;
            player.MediaFailed += OnMediaFailed;
            _player = player;
            return player;
        }

        public Task PlayUriAsync(Uri uri, double? volumeFraction, bool loop, string? title, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var player = EnsurePlayer();
            DisposeActiveTtsStream();

            player.IsLoopingEnabled = loop;
            if (volumeFraction.HasValue)
                player.Volume = Math.Clamp(volumeFraction.Value, 0.0, 1.0);

            var source = MediaSource.CreateFromUri(uri);
            var item = new MediaPlaybackItem(source);
            ApplySmtcTitle(item, title);
            player.Source = item;
            player.Play();
            return Task.CompletedTask;
        }

        public async Task SpeakTextAsync(string text, double? volumeFraction, string? voice, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var player = EnsurePlayer();
            _synthesizer ??= new SpeechSynthesizer();

            if (!string.IsNullOrWhiteSpace(voice))
            {
                var matched = SpeechSynthesizer.AllVoices.FirstOrDefault(v =>
                    string.Equals(v.DisplayName, voice, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(v.Language, voice, StringComparison.OrdinalIgnoreCase) ||
                    v.DisplayName.Contains(voice, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                    _synthesizer.Voice = matched;
            }

            var stream = await _synthesizer.SynthesizeTextToStreamAsync(text).AsTask(ct);
            DisposeActiveTtsStream();
            _activeTtsStream = stream;

            player.IsLoopingEnabled = false;
            if (volumeFraction.HasValue)
                player.Volume = Math.Clamp(volumeFraction.Value, 0.0, 1.0);

            var source = MediaSource.CreateFromStream(stream, stream.ContentType);
            var item = new MediaPlaybackItem(source);
            ApplySmtcTitle(item, "Home Assistant Announcement");
            player.Source = item;
            player.Play();
        }

        public void Pause() => _player?.Pause();

        public void Resume() => _player?.Play();

        public void Stop()
        {
            if (_player == null) return;
            _player.Pause();
            _player.Source = null;
            DisposeActiveTtsStream();
        }

        private static void ApplySmtcTitle(MediaPlaybackItem item, string? title)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            try
            {
                var props = item.GetDisplayProperties();
                props.Type = MediaPlaybackType.Music;
                props.MusicProperties.Title = title.Trim();
                props.MusicProperties.Artist = "Home Assistant";
                item.ApplyDisplayProperties(props);
            }
            catch { }
        }

        private void OnMediaEnded(MediaPlayer sender, object args) => PlaybackEnded?.Invoke();

        private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args) =>
            PlaybackFailed?.Invoke(args.ErrorMessage ?? args.Error.ToString());

        private void DisposeActiveTtsStream()
        {
            try { _activeTtsStream?.Dispose(); } catch { }
            _activeTtsStream = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_player != null)
            {
                _player.MediaEnded -= OnMediaEnded;
                _player.MediaFailed -= OnMediaFailed;
                try { _player.Pause(); } catch { }
                try { _player.Source = null; } catch { }
                try { _player.Dispose(); } catch { }
                _player = null;
            }
            DisposeActiveTtsStream();
            try { _synthesizer?.Dispose(); } catch { }
            _synthesizer = null;
        }
    }
}
