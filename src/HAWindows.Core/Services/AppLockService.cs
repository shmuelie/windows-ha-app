using Windows.Security.Credentials.UI;

namespace HAWindows.Services;

public enum AppLockAvailability
{
    Available,
    DeviceNotPresent,
    NotConfiguredForUser,
    DisabledByPolicy,
    Unavailable,
}

public interface IAppLockVerifier
{
    Task<AppLockAvailability> CheckAvailabilityAsync();
    Task<bool> RequestVerificationAsync(string message);
}

public sealed class WindowsHelloLockVerifier : IAppLockVerifier
{
    public async Task<AppLockAvailability> CheckAvailabilityAsync()
    {
        try
        {
            var result = await UserConsentVerifier.CheckAvailabilityAsync();
            return result switch
            {
                UserConsentVerifierAvailability.Available => AppLockAvailability.Available,
                UserConsentVerifierAvailability.DeviceNotPresent => AppLockAvailability.DeviceNotPresent,
                UserConsentVerifierAvailability.NotConfiguredForUser => AppLockAvailability.NotConfiguredForUser,
                UserConsentVerifierAvailability.DisabledByPolicy => AppLockAvailability.DisabledByPolicy,
                _ => AppLockAvailability.Unavailable,
            };
        }
        catch
        {
            return AppLockAvailability.Unavailable;
        }
    }

    public async Task<bool> RequestVerificationAsync(string message)
    {
        try
        {
            var result = await UserConsentVerifier.RequestVerificationAsync(message);
            return result == UserConsentVerificationResult.Verified;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Manages optional Windows Hello App Lock state, inactivity timeout evaluation, and unlock requests.
/// </summary>
public sealed class AppLockService
{
    private readonly SettingsService _settings;
    private readonly IAppLockVerifier _verifier;
    private readonly Func<DateTimeOffset> _clock;
    private readonly SemaphoreSlim _unlockGate = new(1, 1);

    private DateTimeOffset _lastActiveUtc;
    private bool _isLocked;

    public bool IsLocked => _isLocked;
    public bool IsEnabled => _settings.Data.AppLockEnabled;

    public event Action<bool>? LockStateChanged;

    public AppLockService(
        SettingsService settings,
        IAppLockVerifier? verifier = null,
        Func<DateTimeOffset>? clock = null)
    {
        _settings = settings;
        _verifier = verifier ?? new WindowsHelloLockVerifier();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _lastActiveUtc = _clock();
    }

    public Task<AppLockAvailability> CheckAvailabilityAsync() => _verifier.CheckAvailabilityAsync();

    public void InitializeForStartup()
    {
        if (_settings.Data.AppLockEnabled && _settings.IsAuthenticated)
        {
            SetLocked(true);
        }
        else
        {
            _lastActiveUtc = _clock();
            SetLocked(false);
        }
    }

    public void NotifyUserActivity()
    {
        if (!_isLocked)
        {
            _lastActiveUtc = _clock();
        }
    }

    public void LockNow()
    {
        if (_settings.IsAuthenticated)
        {
            SetLocked(true);
        }
    }

    public void OnWindowHiddenOrMinimized()
    {
        if (!_settings.Data.AppLockEnabled || !_settings.IsAuthenticated)
            return;

        if (_settings.Data.AppLockTimeoutMinutes <= 0)
        {
            SetLocked(true);
        }
        else
        {
            _lastActiveUtc = _clock();
        }
    }

    public bool EvaluateInactivityLock()
    {
        if (!_settings.Data.AppLockEnabled || !_settings.IsAuthenticated)
            return false;

        if (_isLocked)
            return true;

        var timeoutMinutes = Math.Clamp(_settings.Data.AppLockTimeoutMinutes, 0, 60);
        if (timeoutMinutes == 0)
            return false;

        if (_clock() - _lastActiveUtc >= TimeSpan.FromMinutes(timeoutMinutes))
        {
            SetLocked(true);
            return true;
        }

        return false;
    }

    public async Task<bool> UnlockAsync(string reason = "Unlock HA Windows")
    {
        if (!_isLocked)
            return true;

        if (!await _unlockGate.WaitAsync(0))
            return false;

        try
        {
            var verified = await _verifier.RequestVerificationAsync(reason);
            if (verified)
            {
                _lastActiveUtc = _clock();
                SetLocked(false);
                return true;
            }
            return false;
        }
        finally
        {
            _unlockGate.Release();
        }
    }

    public async Task<bool> RequestVerificationForSettingChangeAsync(string reason)
    {
        return await _verifier.RequestVerificationAsync(reason);
    }

    private void SetLocked(bool locked)
    {
        if (_isLocked == locked) return;
        _isLocked = locked;
        LockStateChanged?.Invoke(locked);
    }
}
