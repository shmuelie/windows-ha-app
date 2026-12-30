namespace HAWindows.Services;

public enum SessionStartStatus
{
    Started,
    NotAuthenticated,
    RegistrationFailed,
    Failed,
}

public sealed record SessionStartResult(SessionStartStatus Status, string? ErrorMessage = null);

public enum RegistrationRecoveryStatus
{
    Recovered,
    Failed,
}

public sealed record RegistrationRecoveryResult(RegistrationRecoveryStatus Status, string? ErrorMessage = null);

public sealed record ServerRemovalResult(bool Removed, bool WasActive, bool RemainsAuthenticated);

/// <summary>
/// Shared application session lifecycle coordinator reusable across WinUI 3 desktop and UWP AppContainer heads.
/// Manages startup loading, secret redaction, authenticated background service activation/deactivation,
/// server switching/removal, 410 registration recovery, disconnect, and clean shutdown.
/// </summary>
public sealed class AppSessionCoordinator
{
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private int _reRegistering;
    private volatile bool _isShuttingDown;

    public SettingsService Settings { get; }
    public NotificationHistoryService NotificationHistory { get; }
    public AppLogger Logger { get; }
    public AppLockService AppLock { get; }
    public TokenService TokenService { get; }
    public WebhookService Webhook { get; }
    public RegistrationService Registration { get; }
    public SensorManager SensorManager { get; }
    public WebSocketService WebSocket { get; }
    public LocationService Location { get; }
    public DynamicLightingService DynamicLighting { get; }
    public IMediaPlaybackService? MediaPlayback { get; }

    public AppSessionCoordinator(
        SettingsService settings,
        NotificationHistoryService notificationHistory,
        AppLogger logger,
        AppLockService appLock,
        TokenService tokenService,
        WebhookService webhook,
        RegistrationService registration,
        SensorManager sensorManager,
        WebSocketService webSocket,
        LocationService location,
        DynamicLightingService dynamicLighting,
        IMediaPlaybackService? mediaPlayback = null)
    {
        Settings = settings;
        NotificationHistory = notificationHistory;
        Logger = logger;
        AppLock = appLock;
        TokenService = tokenService;
        Webhook = webhook;
        Registration = registration;
        SensorManager = sensorManager;
        WebSocket = webSocket;
        Location = location;
        DynamicLighting = dynamicLighting;
        MediaPlayback = mediaPlayback;
    }

    public async Task InitializeAsync()
    {
        await Settings.LoadAsync();
        _ = NotificationHistory.LoadAsync();
        RegisterCurrentSecretsForRedaction();
        AppLock.InitializeForStartup();
        if (Settings.Data.DynamicLightingEnabled)
        {
            DynamicLighting.Start();
        }
    }

    public void RegisterCurrentSecretsForRedaction()
    {
        var d = Settings.Data;
        Logger.RegisterSecret(d.AccessToken);
        Logger.RegisterSecret(d.RefreshToken);
        Logger.RegisterSecret(d.WebhookId);
        Logger.RegisterSecret(d.WebhookSecret);
        Logger.RegisterSecret(d.CloudhookUrl);
    }

    public async Task<SessionStartResult> StartAuthenticatedSessionAsync(INotificationHandler notificationHandler)
    {
        await _sessionLock.WaitAsync();
        try
        {
            if (_isShuttingDown || !Settings.IsAuthenticated)
                return new SessionStartResult(SessionStartStatus.NotAuthenticated);

            if (!Settings.IsRegistered)
            {
                var registered = await Registration.RegisterDeviceAsync();
                if (!registered)
                {
                    return new SessionStartResult(
                        SessionStartStatus.RegistrationFailed,
                        "Could not register this PC with Home Assistant. Please sign in again.");
                }
                RegisterCurrentSecretsForRedaction();
            }
            else
            {
                await Registration.UpdateRegistrationAsync();
            }

            if (_isShuttingDown || !Settings.IsAuthenticated)
                return new SessionStartResult(SessionStartStatus.NotAuthenticated);

            await SensorManager.InitializeAsync();
            SensorManager.StartPeriodicUpdates();

            await WebSocket.ConnectAsync();
            await WebSocket.SubscribeToNotificationsAsync(notificationHandler);

            Location.StopTracking();
            if (Settings.Data.LocationTrackingEnabled && !_isShuttingDown && Settings.IsAuthenticated)
            {
                await Location.StartTrackingAsync();
            }

            return new SessionStartResult(SessionStartStatus.Started);
        }
        catch (Exception ex)
        {
            Logger.Error("Session", "Failed to start background services", ex);
            return new SessionStartResult(SessionStartStatus.Failed, ex.Message);
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    /// <summary>
    /// Handles HTTP 410 registration expiration. Returns null if a recovery attempt is already in progress.
    /// </summary>
    public async Task<RegistrationRecoveryResult?> HandleRegistrationExpiredAsync(INotificationHandler notificationHandler)
    {
        if (Interlocked.CompareExchange(ref _reRegistering, 1, 0) != 0)
            return null;

        try
        {
            await _sessionLock.WaitAsync();
            try
            {
                SensorManager.Reset();
                Location.StopTracking();
                await WebSocket.DisconnectAsync();
            }
            finally
            {
                _sessionLock.Release();
            }

            if (Settings.IsAuthenticated && await Registration.RegisterDeviceAsync())
            {
                RegisterCurrentSecretsForRedaction();
                var startResult = await StartAuthenticatedSessionAsync(notificationHandler);
                return startResult.Status == SessionStartStatus.Started
                    ? new RegistrationRecoveryResult(RegistrationRecoveryStatus.Recovered)
                    : new RegistrationRecoveryResult(RegistrationRecoveryStatus.Failed, startResult.ErrorMessage);
            }

            return new RegistrationRecoveryResult(
                RegistrationRecoveryStatus.Failed,
                "This device registration was removed from Home Assistant and could not be restored. Please reconnect.");
        }
        catch (Exception ex)
        {
            Logger.Error("Session", "Re-registration failed", ex);
            return new RegistrationRecoveryResult(RegistrationRecoveryStatus.Failed, ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _reRegistering, 0);
        }
    }

    public async Task<bool> SwitchServerAsync(string serverId)
    {
        var switched = await Settings.SwitchActiveServerAsync(serverId);
        if (!switched)
            return false;

        RegisterCurrentSecretsForRedaction();
        await TeardownActiveSessionAsync();
        return true;
    }

    public async Task<ServerRemovalResult> RemoveServerAsync(string serverId)
    {
        var wasActive = string.Equals(Settings.Data.ActiveServerId, serverId, StringComparison.Ordinal);
        if (!await Settings.RemoveServerAsync(serverId))
            return new ServerRemovalResult(Removed: false, WasActive: false, RemainsAuthenticated: Settings.IsAuthenticated);

        if (!wasActive)
            return new ServerRemovalResult(Removed: true, WasActive: false, RemainsAuthenticated: Settings.IsAuthenticated);

        await TeardownActiveSessionAsync();

        if (Settings.IsAuthenticated)
        {
            RegisterCurrentSecretsForRedaction();
        }

        return new ServerRemovalResult(Removed: true, WasActive: true, RemainsAuthenticated: Settings.IsAuthenticated);
    }

    public async Task DisconnectAsync()
    {
        await TokenService.RevokeAsync();
        await TeardownActiveSessionAsync();
    }

    public async Task<bool> ForceReRegisterAndSyncAsync()
    {
        try
        {
            if (!Settings.IsAuthenticated)
                return false;

            if (!Settings.IsRegistered)
            {
                if (!await Registration.RegisterDeviceAsync())
                    return false;
                RegisterCurrentSecretsForRedaction();
            }
            else
            {
                await Registration.UpdateRegistrationAsync();
            }

            SensorManager.Reset();
            await SensorManager.InitializeAsync();
            await SensorManager.UpdateAllSensorsAsync();
            SensorManager.StartPeriodicUpdates();
            Logger.Info("Troubleshooting", "Forced re-registration and sensor sync completed.");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("Troubleshooting", "Force re-registration failed", ex);
            return false;
        }
    }

    /// <summary>
    /// Cleanly tears down all background services on app exit or UWP LockApplicationHost.Unlocking.
    /// Safe to call multiple times.
    /// </summary>
    public async Task ShutdownAsync()
    {
        if (_isShuttingDown)
            return;
        _isShuttingDown = true;

        try { await SensorManager.DisposeAsync(); } catch { }
        try { Location.StopTracking(); } catch { }
        try { DynamicLighting.Dispose(); } catch { }
        try { MediaPlayback?.Dispose(); } catch { }
        try { await WebSocket.DisconnectAsync(); } catch { }
    }

    /// <summary>
    /// Best-effort synchronous stop for OS session-ending callbacks (e.g., WM_ENDSESSION).
    /// </summary>
    public void ShutdownSynchronousBestEffort()
    {
        _isShuttingDown = true;
        try { SensorManager.StopPeriodicUpdates(); } catch { }
        try { Location.StopTracking(); } catch { }
        try { DynamicLighting.Dispose(); } catch { }
        try { MediaPlayback?.Dispose(); } catch { }
    }

    private async Task TeardownActiveSessionAsync()
    {
        await _sessionLock.WaitAsync();
        try
        {
            SensorManager.Reset();
            Location.StopTracking();
            Webhook.Reset();
            await WebSocket.DisconnectAsync();
        }
        finally
        {
            _sessionLock.Release();
        }
    }
}
