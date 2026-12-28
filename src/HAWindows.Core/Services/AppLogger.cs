using System.Text;
using System.Text.RegularExpressions;

namespace HAWindows.Services;

public enum AppLogLevel
{
    Debug = 0,
    Info = 1,
    Warning = 2,
    Error = 3,
}

public sealed record AppLogEntry(
    DateTimeOffset Timestamp,
    AppLogLevel Level,
    string Category,
    string Message)
{
    public string FormattedLine =>
        $"[{Timestamp.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff}] [{Level.ToString().ToUpperInvariant()}] [{Category}] {Message}";
}

/// <summary>
/// Thread-safe, AOT-safe bounded ring-buffer and rolling file logger with automatic secret redaction.
/// </summary>
public sealed partial class AppLogger
{
    public const int DefaultMaxEntries = 500;
    public const long DefaultMaxFileBytes = 1024 * 1024; // 1 MB

    private static AppLogger _shared = new();
    public static AppLogger Shared => Volatile.Read(ref _shared);

    public static void ConfigureShared(AppLogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        Volatile.Write(ref _shared, logger);
    }

    private readonly object _lock = new();
    private readonly LinkedList<AppLogEntry> _entries = new();
    private readonly HashSet<string> _secrets = new(StringComparer.Ordinal);
    private readonly int _maxEntries;
    private readonly long _maxFileBytes;
    private readonly string _logDirectory;
    private readonly string _logFilePath;
    private readonly string _rotatedLogFilePath;
    private readonly bool _fileLoggingEnabled;

    public string LogDirectory => _logDirectory;
    public string LogFilePath => _logFilePath;

    public event Action<AppLogEntry>? EntryAdded;

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9._\-~+/]+=*")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)(/api/webhook/)([^/\s""'?&]+)")]
    private static partial Regex WebhookPathRegex();

    [GeneratedRegex(@"(?i)(""(?:access_token|refresh_token|secret|webhook_id|webhook_secret|cloudhook_url)""\s*:\s*"")([^""]+)("")")]
    private static partial Regex JsonSecretFieldRegex();

    [GeneratedRegex(@"(?i)((?:access_token|refresh_token|client_secret|code)=)([^&\s]+)")]
    private static partial Regex QuerySecretRegex();

    public AppLogger(
        IAppStoragePaths storagePaths,
        int maxEntries = DefaultMaxEntries,
        long maxFileBytes = DefaultMaxFileBytes)
        : this(storagePaths.LogsDirectory, maxEntries, maxFileBytes)
    {
    }

    public AppLogger(
        string? logDirectory = null,
        int maxEntries = DefaultMaxEntries,
        long maxFileBytes = DefaultMaxFileBytes)
    {
        _maxEntries = Math.Max(10, maxEntries);
        _maxFileBytes = Math.Max(4096, maxFileBytes);
        _fileLoggingEnabled = !string.IsNullOrWhiteSpace(logDirectory);
        _logDirectory = _fileLoggingEnabled ? logDirectory! : string.Empty;
        _logFilePath = _fileLoggingEnabled ? Path.Combine(_logDirectory, "hawindows.log") : string.Empty;
        _rotatedLogFilePath = _fileLoggingEnabled ? Path.Combine(_logDirectory, "hawindows.1.log") : string.Empty;
    }

    public void RegisterSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret) || secret.Length < 4)
            return;

        lock (_lock)
        {
            _secrets.Add(secret);
        }
    }

    public void ClearRegisteredSecrets()
    {
        lock (_lock)
        {
            _secrets.Clear();
        }
    }

    public void Debug(string category, string message) => Log(AppLogLevel.Debug, category, message);
    public void Info(string category, string message) => Log(AppLogLevel.Info, category, message);
    public void Warning(string category, string message) => Log(AppLogLevel.Warning, category, message);

    public void Error(string category, string message, Exception? ex = null)
    {
        var full = ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}";
        Log(AppLogLevel.Error, category, full);
    }

    public void Log(AppLogLevel level, string category, string message)
    {
        var safeCategory = string.IsNullOrWhiteSpace(category) ? "App" : category.Trim();
        var redacted = Redact(message ?? string.Empty);
        var entry = new AppLogEntry(DateTimeOffset.UtcNow, level, safeCategory, redacted);

        lock (_lock)
        {
            _entries.AddLast(entry);
            while (_entries.Count > _maxEntries)
            {
                _entries.RemoveFirst();
            }

            AppendToFileUnlocked(entry.FormattedLine);
        }

        System.Diagnostics.Debug.WriteLine(entry.FormattedLine);
        EntryAdded?.Invoke(entry);
    }

    public string Redact(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = input;
        string[] secretsSnapshot;
        lock (_lock)
        {
            secretsSnapshot = _secrets.Count > 0 ? _secrets.ToArray() : [];
        }

        foreach (var secret in secretsSnapshot.OrderByDescending(s => s.Length))
        {
            if (result.Contains(secret, StringComparison.Ordinal))
            {
                result = result.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
            }
        }

        result = BearerTokenRegex().Replace(result, "$1[REDACTED]");
        result = WebhookPathRegex().Replace(result, "$1[REDACTED]");
        result = JsonSecretFieldRegex().Replace(result, "$1[REDACTED]$3");
        result = QuerySecretRegex().Replace(result, "$1[REDACTED]");
        return result;
    }

    public IReadOnlyList<AppLogEntry> GetEntries(AppLogLevel? minLevel = null)
    {
        lock (_lock)
        {
            if (minLevel is null)
                return _entries.ToArray();

            return _entries.Where(e => e.Level >= minLevel.Value).ToArray();
        }
    }

    public string FormatExportText(AppLogLevel? minLevel = null)
    {
        var entries = GetEntries(minLevel);
        var sb = new StringBuilder();
        foreach (var entry in entries)
        {
            sb.AppendLine(entry.FormattedLine);
        }
        return sb.ToString();
    }

    public void ClearMemory()
    {
        lock (_lock)
        {
            _entries.Clear();
        }
    }

    private void AppendToFileUnlocked(string line)
    {
        if (!_fileLoggingEnabled)
            return;

        try
        {
            Directory.CreateDirectory(_logDirectory);
            if (File.Exists(_logFilePath))
            {
                var info = new FileInfo(_logFilePath);
                if (info.Length >= _maxFileBytes)
                {
                    if (File.Exists(_rotatedLogFilePath))
                    {
                        File.Delete(_rotatedLogFilePath);
                    }
                    File.Move(_logFilePath, _rotatedLogFilePath);
                }
            }

            File.AppendAllText(_logFilePath, line + Environment.NewLine, Encoding.UTF8);
        }
        catch
        {
            // Never let logging I/O failures crash callers
        }
    }
}
