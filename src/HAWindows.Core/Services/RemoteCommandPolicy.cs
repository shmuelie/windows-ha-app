using HAWindows.Models;

namespace HAWindows.Services;

public enum RemoteCommandTier
{
    Standard = 0,
    PowerAndSession = 1,
    AppLaunch = 2,
    DynamicLighting = 3,
    MediaPlayback = 4,
}

/// <summary>
/// Evaluates risk-tiered permissions and strict allowlist enforcement for remote notification commands.
/// </summary>
public static class RemoteCommandPolicy
{
    private static readonly char[] DisallowedPathChars = ['|', '&', ';', '<', '>', '`', '$', '\r', '\n'];

    public static RemoteCommandTier Classify(string? commandName) =>
        (commandName ?? "").Trim().ToLowerInvariant() switch
        {
            "command_display_off"
                or "command_sleep"
                or "command_hibernate"
                or "command_shutdown"
                or "command_restart" => RemoteCommandTier.PowerAndSession,
            "command_launch_app" => RemoteCommandTier.AppLaunch,
            "command_dynamic_lighting" => RemoteCommandTier.DynamicLighting,
            "command_play_media"
                or "tts" => RemoteCommandTier.MediaPlayback,
            _ => RemoteCommandTier.Standard,
        };

    public static bool IsAllowed(
        AppSettings settings,
        string? commandName,
        string? commandArg,
        out string? blockReason)
    {
        blockReason = null;
        if (!settings.RemoteCommandsEnabled)
        {
            blockReason = "remote commands disabled";
            return false;
        }

        switch (Classify(commandName))
        {
            case RemoteCommandTier.PowerAndSession:
                if (!settings.PowerRemoteCommandsEnabled)
                {
                    blockReason = "power and session remote commands disabled";
                    return false;
                }
                return true;

            case RemoteCommandTier.AppLaunch:
                if (!settings.AppLaunchRemoteCommandsEnabled)
                {
                    blockReason = "allowlisted app launch commands disabled";
                    return false;
                }
                if (!TryResolveAllowlistedApp(settings.AllowedRemoteLaunchApps, commandArg, out _))
                {
                    blockReason = "requested app is not in the configured allowlist";
                    return false;
                }
                return true;

            case RemoteCommandTier.DynamicLighting:
                if (!settings.DynamicLightingEnabled)
                {
                    blockReason = "Windows Dynamic Lighting integration disabled";
                    return false;
                }
                return true;

            case RemoteCommandTier.MediaPlayback:
                if (!settings.MediaPlaybackRemoteCommandsEnabled)
                {
                    blockReason = "remote media playback and TTS commands disabled";
                    return false;
                }
                var normalizedName = (commandName ?? "").Trim().ToLowerInvariant();
                if (normalizedName == "command_play_media")
                {
                    if (IsMediaPlaybackControlVerb(commandArg))
                        return true;
                    if (!TryValidateMediaUrl(commandArg, out var urlError))
                    {
                        blockReason = urlError ?? "invalid media URL";
                        return false;
                    }
                    return true;
                }
                if (normalizedName == "tts")
                {
                    if (string.IsNullOrWhiteSpace(commandArg))
                    {
                        blockReason = "TTS text or audio URL is empty";
                        return false;
                    }
                    // If a URI scheme is explicitly provided for TTS audio URL, enforce HTTP/HTTPS or HA-relative
                    if (commandArg.Trim().Contains("://", StringComparison.Ordinal) ||
                        commandArg.Trim().StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!TryValidateMediaUrl(commandArg, out var ttsUrlError))
                        {
                            blockReason = ttsUrlError ?? "invalid TTS audio URL";
                            return false;
                        }
                    }
                    return true;
                }
                return true;

            default:
                return true;
        }
    }

    public static bool IsMediaPlaybackControlVerb(string? arg) =>
        (arg ?? "").Trim().ToLowerInvariant() is "stop" or "pause" or "resume";

    /// <summary>
    /// Validates a media URL strictly: allows only absolute http/https URLs or root-relative
    /// Home Assistant paths (starting with a single '/'). Rejects file://, ms-appx://, UNC paths,
    /// control characters, and parent-directory traversal.
    /// </summary>
    public static bool TryValidateMediaUrl(string? rawUrl, out string? errorReason)
    {
        errorReason = null;
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            errorReason = "media URL is empty";
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            errorReason = "media URL contains invalid control characters";
            return false;
        }

        if (trimmed.StartsWith('/'))
        {
            if (trimmed.StartsWith("//", StringComparison.Ordinal) ||
                trimmed.Contains('\\') ||
                trimmed.Contains("..", StringComparison.Ordinal))
            {
                errorReason = "relative Home Assistant media path is invalid";
                return false;
            }
            return true;
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrWhiteSpace(uri.Host);
            }

            errorReason = $"disallowed media URL scheme '{uri.Scheme}' (only http, https, or relative Home Assistant paths are allowed)";
            return false;
        }

        errorReason = "media URL must be an absolute http/https URL or a relative Home Assistant path starting with '/'";
        return false;
    }

    /// <summary>
    /// Normalizes a volume value supplied as either a 0.0-1.0 fraction or a 0-100 percentage into a clamped [0.0, 1.0] fraction.
    /// </summary>
    public static double? NormalizeVolumeFraction(double? rawVolume)
    {
        if (rawVolume is not double v || double.IsNaN(v) || double.IsInfinity(v))
            return null;
        if (v <= 0.0)
            return 0.0;
        if (v <= 1.0)
            return v;
        return Math.Clamp(v / 100.0, 0.0, 1.0);
    }

    /// <summary>
    /// Parses mute action arguments: true (mute), false (unmute), or null (toggle).
    /// </summary>
    public static bool? ParseMuteAction(string? arg) =>
        (arg ?? "").Trim().ToLowerInvariant() switch
        {
            "true" or "on" or "mute" or "1" => true,
            "false" or "off" or "unmute" or "0" => false,
            _ => null,
        };

    /// <summary>
    /// Parses an optional shutdown/restart grace delay in seconds (clamped 0..300, default 10).
    /// </summary>
    public static int ParseShutdownDelaySeconds(string? arg, int defaultSeconds = 10)
    {
        if (int.TryParse(arg?.Trim(), out var parsed))
            return Math.Clamp(parsed, 0, 300);
        return defaultSeconds;
    }

    /// <summary>
    /// Parses user-entered allowlist entries (newline or semicolon separated).
    /// Each entry may be a full executable path or "alias=full_path".
    /// </summary>
    public static List<string> ParseAllowlistEntries(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return new List<string>();

        return raw
            .Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim())
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Matches a requested target strictly against the user-configured allowlist.
    /// Rejects shell metacharacters, empty strings, relative paths, and any unlisted target.
    /// </summary>
    public static bool TryResolveAllowlistedApp(
        IEnumerable<string>? allowlist,
        string? requestedTarget,
        out string? resolvedExecutablePath)
    {
        resolvedExecutablePath = null;
        if (allowlist == null || string.IsNullOrWhiteSpace(requestedTarget))
            return false;

        var requested = requestedTarget.Trim();
        if (requested.IndexOfAny(DisallowedPathChars) >= 0)
            return false;

        foreach (var rawEntry in allowlist)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
                continue;

            var entry = rawEntry.Trim();
            string? alias = null;
            string pathCandidate = entry;

            int eq = entry.IndexOf('=');
            if (eq > 0 && eq < entry.Length - 1)
            {
                alias = entry[..eq].Trim();
                pathCandidate = entry[(eq + 1)..].Trim().Trim('"');
            }
            else
            {
                pathCandidate = entry.Trim('"');
            }

            if (string.IsNullOrWhiteSpace(pathCandidate) ||
                pathCandidate.IndexOfAny(DisallowedPathChars) >= 0 ||
                !Path.IsPathRooted(pathCandidate))
            {
                continue;
            }

            if (alias != null && string.Equals(alias, requested, StringComparison.OrdinalIgnoreCase))
            {
                resolvedExecutablePath = pathCandidate;
                return true;
            }

            if (string.Equals(pathCandidate, requested.Trim('"'), StringComparison.OrdinalIgnoreCase))
            {
                resolvedExecutablePath = pathCandidate;
                return true;
            }
        }

        return false;
    }
}
