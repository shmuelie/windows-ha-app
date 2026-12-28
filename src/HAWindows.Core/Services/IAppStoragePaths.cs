namespace HAWindows.Services;

/// <summary>
/// Provides platform-appropriate local application storage paths (e.g., %LocalAppData%\HAWindows on desktop
/// or ApplicationData.Current.LocalFolder on UWP AppContainer).
/// </summary>
public interface IAppStoragePaths
{
    string LocalDataDirectory { get; }
    string SettingsFilePath { get; }
    string LogsDirectory { get; }
    string NotificationHistoryFilePath { get; }
    string WebViewUserDataDirectory { get; }
    string CrashLogFilePath { get; }
}

/// <summary>
/// Standard layout rooted at a caller-supplied local data directory.
/// </summary>
public class AppStoragePaths : IAppStoragePaths
{
    public AppStoragePaths(string localDataDirectory)
    {
        if (string.IsNullOrWhiteSpace(localDataDirectory))
            throw new ArgumentException("Local data directory must not be empty.", nameof(localDataDirectory));

        LocalDataDirectory = localDataDirectory;
        SettingsFilePath = Path.Combine(localDataDirectory, "settings.json");
        LogsDirectory = Path.Combine(localDataDirectory, "logs");
        NotificationHistoryFilePath = Path.Combine(localDataDirectory, "notification-history.json");
        WebViewUserDataDirectory = Path.Combine(localDataDirectory, "WebView2");
        CrashLogFilePath = Path.Combine(localDataDirectory, "crash.log");
    }

    public string LocalDataDirectory { get; }
    public string SettingsFilePath { get; }
    public string LogsDirectory { get; }
    public string NotificationHistoryFilePath { get; }
    public string WebViewUserDataDirectory { get; }
    public string CrashLogFilePath { get; }
}
