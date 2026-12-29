namespace HAWindows.Helpers;

/// <summary>
/// Command-line launch argument parsing and single-instance identity constants.
/// </summary>
public static class LaunchArguments
{
    public const string SingleInstanceKey = "shmuelie.HAWindows.MainInstance";
    public const string MinimizedFlag = "--minimized";
    public const string KioskFlag = "--kiosk";
    public const string RestartedFlag = "--restarted";
    public const string NavigateFlag = "--navigate";

    public const string DashboardUri = "hawindows://dashboard";
    public const string SensorsUri = "hawindows://sensors";
    public const string SettingsUri = "hawindows://settings";
    public const string AssistUri = "hawindows://assist";
    public const string ActionUriPrefix = "hawindows://action/";

    public static bool HasMinimizedFlag(IEnumerable<string>? args) => HasFlag(args, MinimizedFlag);

    public static bool HasMinimizedFlagInCommandLine(string? rawArguments) =>
        !string.IsNullOrWhiteSpace(rawArguments) && HasFlag(SplitArguments(rawArguments), MinimizedFlag);

    public static bool HasKioskFlag(IEnumerable<string>? args) => HasFlag(args, KioskFlag);

    public static bool HasRestartedFlag(IEnumerable<string>? args) => HasFlag(args, RestartedFlag);

    public static bool HasRestartedFlagInCommandLine(string? rawArguments) =>
        !string.IsNullOrWhiteSpace(rawArguments) && HasFlag(SplitArguments(rawArguments), RestartedFlag);

    public static string BuildRestartArguments(bool isHiddenToTray, bool isKioskMode = false)
    {
        if (isKioskMode)
            return $"{RestartedFlag} {KioskFlag}";
        if (isHiddenToTray)
            return $"{RestartedFlag} {MinimizedFlag}";
        return RestartedFlag;
    }

    private static bool HasFlag(IEnumerable<string>? args, string flag)
    {
        if (args is null)
            return false;

        foreach (var arg in args)
        {
            if (string.Equals(arg?.Trim(), flag, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool TryParseNavigationUri(string? rawArguments, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(rawArguments))
            return false;

        var tokens = SplitArguments(rawArguments);
        return TryParseNavigationUri(tokens, out uri);
    }

    public static bool TryParseNavigationUri(IEnumerable<string>? args, out Uri? uri)
    {
        uri = null;
        if (args is null)
            return false;

        var list = args as IList<string> ?? args.ToList();
        for (int i = 0; i < list.Count; i++)
        {
            var token = list[i]?.Trim().Trim('"');
            if (string.IsNullOrEmpty(token))
                continue;

            if (TryCreateProtocolUri(token, out uri))
                return true;

            if (string.Equals(token, NavigateFlag, StringComparison.OrdinalIgnoreCase) && i + 1 < list.Count)
            {
                var target = list[i + 1]?.Trim().Trim('"');
                if (TryBuildNavigationUriFromTarget(target, out uri))
                    return true;
            }
            else if (token.StartsWith($"{NavigateFlag}=", StringComparison.OrdinalIgnoreCase))
            {
                var target = token[(NavigateFlag.Length + 1)..].Trim().Trim('"');
                if (TryBuildNavigationUriFromTarget(target, out uri))
                    return true;
            }
        }

        return false;
    }

    private static bool TryCreateProtocolUri(string? candidate, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        if (Uri.TryCreate(candidate, UriKind.Absolute, out var parsed) &&
            string.Equals(parsed.Scheme, "hawindows", StringComparison.OrdinalIgnoreCase))
        {
            uri = parsed;
            return true;
        }

        return false;
    }

    private static bool TryBuildNavigationUriFromTarget(string? target, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(target))
            return false;

        if (TryCreateProtocolUri(target, out uri))
            return true;

        var normalized = target.Trim().ToLowerInvariant();
        if (normalized is "dashboard" or "sensors" or "settings" or "assist")
        {
            uri = new Uri($"hawindows://{normalized}");
            return true;
        }

        if (target.StartsWith('/'))
        {
            return Uri.TryCreate($"hawindows://navigate{target}", UriKind.Absolute, out uri);
        }

        return false;
    }

    private static List<string> SplitArguments(string rawArguments)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;

        foreach (char c in rawArguments)
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
            tokens.Add(current.ToString());

        return tokens;
    }
}

/// <summary>
/// Pure startup and single-instance activation policy for deciding whether the main window
/// should remain hidden in the system tray (e.g. on Windows StartupTask or Restart Manager launch).
/// </summary>
public static class StartupActivationPolicy
{
    public static bool ShouldStartHiddenInTray(
        bool isKioskActive,
        bool hasShareOperation,
        bool isAuthenticated,
        bool startMinimizedSetting,
        bool hasMinimizedFlag,
        bool isStartupTaskActivation,
        bool hasForegroundNavigationUri,
        bool targetsSettingsOnly,
        bool pendingBringToFront)
    {
        if (isKioskActive ||
            hasShareOperation ||
            !isAuthenticated ||
            hasForegroundNavigationUri ||
            pendingBringToFront)
        {
            return false;
        }

        if (targetsSettingsOnly)
        {
            return true;
        }

        return hasMinimizedFlag ||
               startMinimizedSetting ||
               (isStartupTaskActivation && startMinimizedSetting);
    }

    public static bool ShouldSuppressRedirectedBringToFront(
        bool isStartupTaskActivation,
        bool hasMinimizedFlag,
        bool hasRestartedFlag,
        bool isAuthenticated,
        bool startMinimizedSetting,
        bool isKioskActive)
    {
        if (isKioskActive || !isAuthenticated)
        {
            return false;
        }

        if (hasMinimizedFlag)
        {
            return true;
        }

        if (startMinimizedSetting && (isStartupTaskActivation || hasRestartedFlag))
        {
            return true;
        }

        return false;
    }
}
