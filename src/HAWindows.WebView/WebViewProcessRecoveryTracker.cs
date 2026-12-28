using HAWindows.Services;

namespace HAWindows.WebView;

/// <summary>
/// Tracks consecutive WebView2 process failures within a sliding 5-minute window
/// and computes bounded exponential recovery backoff delays.
/// </summary>
public sealed class WebViewProcessRecoveryTracker
{
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(5);

    private readonly int _maxAttempts;
    private int _consecutiveFailures;
    private DateTimeOffset _lastFailureUtc = DateTimeOffset.MinValue;

    public WebViewProcessRecoveryTracker(int maxAttempts = 5)
    {
        _maxAttempts = Math.Max(1, maxAttempts);
    }

    public int ConsecutiveFailures => _consecutiveFailures;

    public TimeSpan? RecordFailure(DateTimeOffset nowUtc)
    {
        if (nowUtc - _lastFailureUtc > FailureWindow)
        {
            _consecutiveFailures = 0;
        }

        _lastFailureUtc = nowUtc;
        _consecutiveFailures++;
        return KioskModeResolver.ComputeRecoveryBackoff(_consecutiveFailures, _maxAttempts);
    }

    public void Reset()
    {
        _consecutiveFailures = 0;
        _lastFailureUtc = DateTimeOffset.MinValue;
    }
}
