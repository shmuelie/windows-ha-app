using System.Text.Json;
using System.Text.Json.Serialization;

namespace HAWindows.Services;

public enum NotificationPriority
{
    Default = 0,
    High = 1,
    Alarm = 2,
    Reminder = 3,
}

public sealed record ParsedNotificationAction(
    string Action,
    string Title,
    string? Uri,
    bool IsReply,
    string? ReplyPlaceholder);

public sealed record ParsedNotification(
    string Message,
    string Title,
    string? Subtitle,
    string? ConfirmId,
    string? Tag,
    string? Group,
    string? ImageUrl,
    string? ClickUrl,
    NotificationPriority Priority,
    bool IsSilent,
    bool IsSticky,
    string? CommandArg,
    int? VolumeLevel,
    int? BrightnessLevel,
    string? MediaCommand,
    DynamicLightingCommand? DynamicLighting,
    bool IsClearCommand,
    bool IsRemoteCommand,
    IReadOnlyList<ParsedNotificationAction> Actions,
    MediaCommandRequest? MediaCommandRequest = null,
    PlayMediaCommand? PlayMedia = null,
    TtsCommand? Tts = null);

public sealed class NotificationHistoryEntry
{
    [JsonPropertyName("timestamp_utc")]
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "notification";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("subtitle")]
    public string? Subtitle { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";

    [JsonPropertyName("tag")]
    public string? Tag { get; set; }

    [JsonPropertyName("group")]
    public string? Group { get; set; }

    [JsonPropertyName("priority")]
    public string Priority { get; set; } = "default";

    [JsonPropertyName("was_blocked")]
    public bool WasBlocked { get; set; }

    [JsonIgnore]
    public string FormattedTime => TimestampUtc.ToLocalTime().ToString("g");

    [JsonIgnore]
    public string BadgeText => WasBlocked ? "Blocked" : (Kind == "command" ? "Command" : Priority);
}

public static class NotificationPayloadParser
{
    public static ParsedNotification Parse(JsonElement eventData)
    {
        var message = GetString(eventData, "message") ?? "";
        var title = GetString(eventData, "title") ?? "Home Assistant";
        var confirmId = GetString(eventData, "hass_confirm_id");

        string? subtitle = null;
        string? tag = null;
        string? group = null;
        string? imageUrl = null;
        string? clickUrl = null;
        string? commandArg = null;
        int? volumeLevel = null;
        int? brightnessLevel = null;
        string? mediaCommand = null;
        MediaCommandRequest? mediaCommandRequest = null;
        DynamicLightingCommand? dynamicLighting = null;
        PlayMediaCommand? playMedia = null;
        TtsCommand? tts = null;
        var priority = NotificationPriority.Default;
        bool isSilent = false;
        bool isSticky = false;
        var actions = new List<ParsedNotificationAction>();

        if (eventData.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            subtitle = GetString(data, "subtitle");
            tag = GetString(data, "tag");
            group = GetString(data, "group");
            imageUrl = GetString(data, "image");
            clickUrl = GetString(data, "url") ?? GetString(data, "clickAction");
            commandArg = GetString(data, "command");
            mediaCommand = GetString(data, "media_command") ?? commandArg;

            if (data.TryGetProperty("media_stream", out _) || data.TryGetProperty("command", out _))
            {
                volumeLevel = TryParseVolumeLevel(data);
            }
            else if (data.TryGetProperty("volume_level", out _))
            {
                volumeLevel = TryParseVolumeLevel(data);
            }

            brightnessLevel = TryParseBrightnessLevel(data);
            if (string.Equals(message, "command_media", StringComparison.OrdinalIgnoreCase))
            {
                mediaCommandRequest = TryParseMediaCommandRequest(data, mediaCommand);
                mediaCommand ??= mediaCommandRequest?.Action;
            }
            if (string.Equals(message, "command_dynamic_lighting", StringComparison.OrdinalIgnoreCase))
            {
                dynamicLighting = DynamicLightingService.ParseCommand(data);
            }
            if (string.Equals(message, "command_play_media", StringComparison.OrdinalIgnoreCase))
            {
                playMedia = TryParsePlayMediaCommand(data);
                if (playMedia != null)
                {
                    commandArg = playMedia.ControlAction ?? playMedia.MediaUrl ?? commandArg;
                }
            }
            if (string.Equals(message, "TTS", StringComparison.OrdinalIgnoreCase))
            {
                tts = TryParseTtsCommand(data);
                if (tts != null)
                {
                    commandArg = tts.MediaUrl ?? tts.Text ?? commandArg;
                }
            }

            // Priority / importance
            var imp = (GetString(data, "importance") ?? GetString(data, "priority") ?? "").ToLowerInvariant();
            var interruption = "";
            if (data.TryGetProperty("push", out var push) && push.ValueKind == JsonValueKind.Object)
            {
                interruption = (GetString(push, "interruption-level") ?? "").ToLowerInvariant();
                var sound = GetString(push, "sound");
                if (string.Equals(sound, "none", StringComparison.OrdinalIgnoreCase))
                    isSilent = true;
            }

            if (imp is "alarm" || interruption == "critical")
                priority = NotificationPriority.Alarm;
            else if (imp is "high" or "urgent" or "max" || interruption == "time-sensitive")
                priority = NotificationPriority.High;
            else if (imp is "reminder")
                priority = NotificationPriority.Reminder;

            if (GetBool(data, "silent") || string.Equals(GetString(data, "notification_sound"), "none", StringComparison.OrdinalIgnoreCase))
                isSilent = true;

            if (GetBool(data, "persistent") || GetBool(data, "sticky"))
                isSticky = true;

            if (data.TryGetProperty("actions", out var actionsElem) && actionsElem.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in actionsElem.EnumerateArray())
                {
                    if (a.ValueKind != JsonValueKind.Object) continue;
                    var actionKey = GetString(a, "action") ?? "";
                    var actionTitle = GetString(a, "title") ?? "Action";
                    var uri = GetString(a, "uri");
                    var isReply = string.Equals(actionKey, "REPLY", StringComparison.OrdinalIgnoreCase);
                    var placeholder = GetString(a, "reply_placeholder") ?? GetString(a, "textInputPlaceholder") ?? "Type a reply...";
                    actions.Add(new ParsedNotificationAction(actionKey, actionTitle, uri, isReply, placeholder));
                }
            }
        }

        bool isClear = string.Equals(message, "clear_notification", StringComparison.OrdinalIgnoreCase);
        bool isRemoteCommand =
            message.StartsWith("command_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(message, "request_location_update", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(message, "TTS", StringComparison.OrdinalIgnoreCase);

        return new ParsedNotification(
            message,
            title,
            subtitle,
            confirmId,
            tag,
            group,
            imageUrl,
            clickUrl,
            priority,
            isSilent,
            isSticky,
            commandArg,
            volumeLevel,
            brightnessLevel,
            mediaCommand,
            dynamicLighting,
            isClear,
            isRemoteCommand,
            actions,
            mediaCommandRequest,
            playMedia,
            tts);
    }

    internal static PlayMediaCommand? TryParsePlayMediaCommand(JsonElement data)
    {
        var rawTarget = GetString(data, "media_url") ?? GetString(data, "url") ?? GetString(data, "command");
        if (string.IsNullOrWhiteSpace(rawTarget))
            return null;

        var trimmed = rawTarget.Trim();
        var controlAction = RemoteCommandPolicy.IsMediaPlaybackControlVerb(trimmed)
            ? trimmed.ToLowerInvariant()
            : null;
        var mediaUrl = controlAction == null ? trimmed : null;
        var volume = TryParseOptionalVolumeFraction(data);
        var loop = GetBool(data, "loop");
        var title = GetString(data, "title");

        return new PlayMediaCommand(mediaUrl, controlAction, volume, loop, title);
    }

    internal static TtsCommand? TryParseTtsCommand(JsonElement data)
    {
        var text = GetString(data, "tts_text") ?? GetString(data, "message");
        var mediaUrl = GetString(data, "tts_url") ?? GetString(data, "media_url") ?? GetString(data, "url");
        if (string.IsNullOrWhiteSpace(text) && string.IsNullOrWhiteSpace(mediaUrl))
            return null;

        var volume = TryParseOptionalVolumeFraction(data);
        var voice = GetString(data, "voice");
        return new TtsCommand(
            Text: string.IsNullOrWhiteSpace(text) ? null : text.Trim(),
            MediaUrl: string.IsNullOrWhiteSpace(mediaUrl) ? null : mediaUrl.Trim(),
            VolumeFraction: volume,
            Voice: string.IsNullOrWhiteSpace(voice) ? null : voice.Trim());
    }

    private static double? TryParseOptionalVolumeFraction(JsonElement data)
    {
        foreach (var propName in new[] { "volume", "volume_level" })
        {
            if (!data.TryGetProperty(propName, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
                return RemoteCommandPolicy.NormalizeVolumeFraction(d);
            if (prop.ValueKind == JsonValueKind.String &&
                double.TryParse(prop.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                return RemoteCommandPolicy.NormalizeVolumeFraction(parsed);
        }
        return null;
    }

    internal static MediaCommandRequest? TryParseMediaCommandRequest(JsonElement data, string? explicitAction)
    {
        var targetAppId = GetString(data, "media_package_name") ?? GetString(data, "source_app_id");

        double? positionSeconds =
            TryGetDouble(data, "position_seconds") ??
            TryGetDouble(data, "position") ??
            TryGetDouble(data, "seek");
        if (positionSeconds == null && TryGetDouble(data, "position_ms") is double posMs)
        {
            positionSeconds = posMs / 1000.0;
        }

        var shuffleMode = GetScalarAsString(data, "shuffle");
        var repeatMode = GetString(data, "repeat") ?? GetString(data, "repeat_mode");
        var playbackRate = TryGetDouble(data, "playback_rate") ?? TryGetDouble(data, "rate");

        var action = explicitAction?.Trim();
        if (string.IsNullOrEmpty(action))
        {
            if (positionSeconds.HasValue)
                action = "seek";
            else if (shuffleMode != null)
                action = "shuffle";
            else if (repeatMode != null)
                action = "repeat";
            else if (playbackRate.HasValue)
                action = "playback_rate";
        }

        if (string.IsNullOrEmpty(action))
            return null;

        var normalizedAction = action.ToLowerInvariant();
        var commandArg = GetScalarAsString(data, "command");
        var paramFromCommand = !string.Equals(commandArg?.Trim(), normalizedAction, StringComparison.OrdinalIgnoreCase)
            ? commandArg
            : null;

        if (normalizedAction is "seek" or "position" && positionSeconds == null)
        {
            positionSeconds = TryGetDouble(data, "value") ??
                (paramFromCommand != null && double.TryParse(paramFromCommand, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cmdPos)
                    ? cmdPos
                    : null);
        }
        else if (normalizedAction == "shuffle" && shuffleMode == null)
        {
            shuffleMode = GetScalarAsString(data, "value") ?? paramFromCommand;
        }
        else if (normalizedAction == "repeat" && repeatMode == null)
        {
            repeatMode = GetScalarAsString(data, "value") ?? paramFromCommand;
        }
        else if (normalizedAction is "playback_rate" or "rate" && playbackRate == null)
        {
            playbackRate = TryGetDouble(data, "value") ??
                (paramFromCommand != null && double.TryParse(paramFromCommand, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var cmdRate)
                    ? cmdRate
                    : null);
        }

        return new MediaCommandRequest(
            Action: normalizedAction,
            TargetAppId: string.IsNullOrWhiteSpace(targetAppId) ? null : targetAppId.Trim(),
            PositionSeconds: positionSeconds,
            ShuffleMode: shuffleMode,
            RepeatMode: repeatMode,
            PlaybackRate: playbackRate);
    }

    private static double? TryGetDouble(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var val)) return null;
        if (val.ValueKind == JsonValueKind.Number && val.TryGetDouble(out var d))
            return d;
        if (val.ValueKind == JsonValueKind.String &&
            double.TryParse(val.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }

    private static string? GetScalarAsString(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var val)) return null;
        return val.ValueKind switch
        {
            JsonValueKind.String => val.GetString(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => val.GetRawText(),
            _ => null,
        };
    }

    internal static int? TryParseBrightnessLevel(JsonElement data)
    {
        foreach (var propName in new[] { "brightness", "brightness_level", "command" })
        {
            if (!data.TryGetProperty(propName, out var prop)) continue;

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
                return Math.Clamp((int)Math.Round(d), 0, 100);

            if (prop.ValueKind == JsonValueKind.String &&
                double.TryParse(prop.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                return Math.Clamp((int)Math.Round(parsed), 0, 100);
        }
        return null;
    }

    internal static int? TryParseVolumeLevel(JsonElement data)
    {
        foreach (var propName in new[] { "command", "volume_level" })
        {
            if (!data.TryGetProperty(propName, out var prop)) continue;

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out var d))
                return NormalizeVolume(d);

            if (prop.ValueKind == JsonValueKind.String &&
                double.TryParse(prop.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                return NormalizeVolume(parsed);
        }
        return null;
    }

    private static int NormalizeVolume(double value)
    {
        if (value is > 0.0 and <= 1.0)
            return Math.Clamp((int)Math.Round(value * 100.0), 0, 100);
        return Math.Clamp((int)Math.Round(value), 0, 100);
    }

    private static string? GetString(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var val) && val.ValueKind == JsonValueKind.String)
            return val.GetString();
        return null;
    }

    private static bool GetBool(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var val)) return false;
        if (val.ValueKind == JsonValueKind.True) return true;
        if (val.ValueKind == JsonValueKind.String && bool.TryParse(val.GetString(), out var b)) return b;
        return false;
    }
}

/// <summary>
/// Persisted bounded ring buffer of received notifications and remote commands.
/// </summary>
public sealed class NotificationHistoryService
{
    public const int MaxEntries = 100;

    private readonly string _filePath;
    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly List<NotificationHistoryEntry> _entries = new();
    private int _unreadCount;

    public event Action? HistoryChanged;
    public event Action<int>? UnreadCountChanged;

    public int UnreadCount => Volatile.Read(ref _unreadCount);

    public void IncrementUnread()
    {
        var next = Interlocked.Increment(ref _unreadCount);
        UnreadCountChanged?.Invoke(next);
    }

    public void MarkAllRead()
    {
        if (Interlocked.Exchange(ref _unreadCount, 0) != 0)
        {
            UnreadCountChanged?.Invoke(0);
        }
    }

    public NotificationHistoryService(IAppStoragePaths storagePaths)
        : this(storagePaths.NotificationHistoryFilePath)
    {
    }

    public NotificationHistoryService(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new ArgumentException("Notification history file path must not be empty.", nameof(filePath));

        _filePath = filePath;
    }

    public IReadOnlyList<NotificationHistoryEntry> GetEntries()
    {
        lock (_entries)
        {
            return _entries.ToList();
        }
    }

    public async Task LoadAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            if (!File.Exists(_filePath)) return;
            var json = await File.ReadAllTextAsync(_filePath);
            var loaded = JsonSerializer.Deserialize(json, AppJsonContext.Default.ListNotificationHistoryEntry);
            if (loaded != null)
            {
                lock (_entries)
                {
                    _entries.Clear();
                    _entries.AddRange(loaded.Take(MaxEntries));
                }
            }
        }
        catch { }
        finally
        {
            _ioLock.Release();
        }
    }

    public async Task RecordAsync(NotificationHistoryEntry entry)
    {
        List<NotificationHistoryEntry> snapshot;
        lock (_entries)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > MaxEntries)
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            snapshot = _entries.ToList();
        }

        await SaveSnapshotAsync(snapshot);
        HistoryChanged?.Invoke();
    }

    public async Task ClearAsync()
    {
        lock (_entries)
        {
            _entries.Clear();
        }

        MarkAllRead();
        await SaveSnapshotAsync([]);
        HistoryChanged?.Invoke();
    }

    private async Task SaveSnapshotAsync(List<NotificationHistoryEntry> snapshot)
    {
        await _ioLock.WaitAsync();
        try
        {
            var dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(snapshot, AppJsonContext.Default.ListNotificationHistoryEntry);
            await File.WriteAllTextAsync(_filePath, json);
        }
        catch { }
        finally
        {
            _ioLock.Release();
        }
    }
}
