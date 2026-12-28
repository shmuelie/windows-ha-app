using System.Text.Json;
using HAWindows.Models;
using HAWindows.Sensors;
using Windows.Devices.Sensors;
using Windows.Media.Control;
using Windows.Media.Devices;
using Windows.Networking.Connectivity;
using Windows.System.Power;

namespace HAWindows.Services;

/// <summary>
/// Manages all device sensors: registration, periodic & event-driven updates, change-only diffing, and enable/disable state.
/// </summary>
public sealed partial class SensorManager : IDisposable
{
    private readonly WebhookService _webhook;
    private readonly SettingsService _settings;
    private readonly AppLogger _logger;
    private readonly List<ISensor> _allSensors;
    private Timer? _updateTimer;
    private Timer? _eventDebounceTimer;
    private bool _initialized;
    private bool _eventSubscriptionsActive;
    private volatile bool _disposed;
    private readonly object _mediaLock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _mediaManager;
    private GlobalSystemMediaTransportControlsSession? _mediaSession;
    private HumanPresenceSensor? _humanPresenceSensor;
    private readonly HashSet<string> _registeredSensors = new();
    private readonly Dictionary<string, string> _lastSentFingerprints = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _updateLock = new(1, 1);

    public IReadOnlyList<ISensor> AllSensors => _allSensors;
    public DateTimeOffset? LastSuccessfulUpdateUtc { get; private set; }
    public string? LastError { get; private set; }

    public event Action? SensorsUpdated;

    public int RegisteredSensorCount
    {
        get
        {
            lock (_registeredSensors)
            {
                return _registeredSensors.Count;
            }
        }
    }

    public SensorManager(
        WebhookService webhook,
        SettingsService settings,
        AppLogger? logger = null,
        IAppInfoProvider? appInfo = null)
    {
        _webhook = webhook;
        _settings = settings;
        _logger = logger ?? AppLogger.Shared;

        _allSensors =
        [
            new BatteryLevelSensor(),
            new BatteryStateSensor(),
            new NetworkTypeSensor(),
            new WifiSsidSensor(),
            new WifiSignalSensor(),
            new MemoryUsageSensor(),
            new MemoryAvailableSensor(),
            new CpuUsageSensor(),
            new StorageFreeSensor(),
            new StorageUsedPercentSensor(),
            new DisplayCountSensor(),
            new PrimaryDisplayResolutionSensor(),
            new DisplayBrightnessSensor(),
            new NightLightSensor(),
            new DisplayHdrSensor(),
            new DynamicLightingSensor(),
            new BluetoothStateSensor(),
            new ConnectedBluetoothDevicesSensor(),
            new AudioOutputSensor(),
            new AudioInputSensor(),
            new AudioVolumeSensor(),
            new AudioMutedSensor(),
            new MediaSessionSensor(),
            new ActiveWindowSensor(),
            new ScreenStateSensor(),
            new UserActiveSensor(() => _settings.Data.UserIdleThresholdSeconds),
            new HumanPresenceDeviceSensor(),
            new AmbientLightSensor(),
            new FocusAssistSensor(),
            new PowerSourceSensor(),
            new PowerPlanSensor(),
            new EnergySaverSensor(),
            new PendingRebootSensor(),
            new UptimeSensor(),
            new ProcessCountSensor(),
            new CurrentUserSensor(),
            new AppVersionSensor(appInfo),
            new MicrophoneInUseSensor(),
            new CameraInUseSensor(),
            new SystemThemeSensor(),
        ];
    }

    public bool IsSensorEnabled(string uniqueId)
    {
        return _settings.Data.EnabledSensors.TryGetValue(uniqueId, out var enabled) && enabled;
    }

    public async Task SetSensorEnabledAsync(string uniqueId, bool enabled)
    {
        _settings.Data.EnabledSensors[uniqueId] = enabled;
        await _settings.SaveAsync();

        if (!_settings.IsRegistered) return;

        // Re-register sensor with new disabled state
        var sensor = _allSensors.FirstOrDefault(s => s.UniqueId == uniqueId);
        if (sensor != null)
        {
            try
            {
                var reg = await sensor.GetRegistrationAsync();
                reg.Disabled = !enabled;
                if (await _webhook.RegisterSensorAsync(reg))
                {
                    lock (_registeredSensors)
                    {
                        _registeredSensors.Add(sensor.UniqueId);
                    }
                }
            }
            catch { }
        }
    }

    public async Task SetAllSensorsEnabledAsync(bool enabled)
    {
        foreach (var sensor in _allSensors)
        {
            _settings.Data.EnabledSensors[sensor.UniqueId] = enabled;
        }
        await _settings.SaveAsync();

        if (!_settings.IsRegistered) return;

        foreach (var sensor in _allSensors)
        {
            try
            {
                var reg = await sensor.GetRegistrationAsync();
                reg.Disabled = !enabled;
                if (await _webhook.RegisterSensorAsync(reg))
                {
                    lock (_registeredSensors)
                    {
                        _registeredSensors.Add(sensor.UniqueId);
                    }
                }
            }
            catch { }
        }
    }

    public async Task InitializeAsync()
    {
        if (_disposed || !_settings.IsRegistered) return;

        await _updateLock.WaitAsync();
        try
        {
            if (_disposed || _initialized) return;

            // Sync enabled states from HA via get_config
            await SyncEnabledStatesAsync();

            // Register all enabled sensors
            foreach (var sensor in _allSensors)
            {
                if (!IsSensorEnabled(sensor.UniqueId)) continue;

                try
                {
                    var registration = await sensor.GetRegistrationAsync();
                    if (await _webhook.RegisterSensorAsync(registration))
                    {
                        lock (_registeredSensors)
                        {
                            _registeredSensors.Add(sensor.UniqueId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to register sensor {sensor.UniqueId}: {ex.Message}");
                }
            }

            _initialized = true;
        }
        finally
        {
            _updateLock.Release();
        }
    }

    /// <summary>
    /// Syncs sensor enabled/disabled states from Home Assistant via the get_config webhook.
    /// </summary>
    public async Task SyncEnabledStatesAsync()
    {
        try
        {
            var responseJson = await _webhook.SendAsync("get_config");
            if (string.IsNullOrEmpty(responseJson)) return;

            using var doc = System.Text.Json.JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("entities", out var entities))
            {
                bool changed = false;
                foreach (var entity in entities.EnumerateObject())
                {
                    if (entity.Value.TryGetProperty("disabled", out var disabled))
                    {
                        var isDisabled = disabled.GetBoolean();
                        if (_settings.Data.EnabledSensors.ContainsKey(entity.Name))
                        {
                            var newValue = !isDisabled;
                            if (_settings.Data.EnabledSensors[entity.Name] != newValue)
                            {
                                _settings.Data.EnabledSensors[entity.Name] = newValue;
                                changed = true;
                            }
                        }
                    }
                }
                if (changed)
                {
                    await _settings.SaveAsync();
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to sync sensor states from HA: {ex.Message}");
        }
    }

    public void StartPeriodicUpdates()
    {
        StopPeriodicUpdates();

        var interval = TimeSpan.FromSeconds(
            Math.Max(15, _settings.Data.SensorUpdateIntervalSeconds));

        _updateTimer = new Timer(async _ =>
        {
            try { await UpdateAllSensorsAsync(forceAll: false); }
            catch (Exception ex)
            {
                _logger.Error("Sensors", "Sensor update timer error", ex);
            }
        }, null, TimeSpan.FromSeconds(5), interval);

        StartEventDrivenUpdates();
    }

    public void StopPeriodicUpdates()
    {
        StopEventDrivenUpdates();
        _updateTimer?.Dispose();
        _updateTimer = null;
        _eventDebounceTimer?.Dispose();
        _eventDebounceTimer = null;
    }

    private void StartEventDrivenUpdates()
    {
        if (_eventSubscriptionsActive || _disposed) return;
        _eventSubscriptionsActive = true;
        try { PowerManager.BatteryStatusChanged += OnPowerManagerChanged; } catch { }
        try { PowerManager.PowerSupplyStatusChanged += OnPowerManagerChanged; } catch { }
        try { PowerManager.EnergySaverStatusChanged += OnPowerManagerChanged; } catch { }
        try { PowerManager.RemainingChargePercentChanged += OnPowerManagerChanged; } catch { }
        try { NetworkInformation.NetworkStatusChanged += OnNetworkStatusChanged; } catch { }
        try { MediaDevice.DefaultAudioRenderDeviceChanged += OnAudioDeviceChanged; } catch { }
        try { MediaDevice.DefaultAudioCaptureDeviceChanged += OnAudioDeviceChanged; } catch { }
        AttachHumanPresenceEvents();
        _ = AttachMediaSessionEventsAsync();
    }

    private void StopEventDrivenUpdates()
    {
        if (!_eventSubscriptionsActive) return;
        _eventSubscriptionsActive = false;
        try { PowerManager.BatteryStatusChanged -= OnPowerManagerChanged; } catch { }
        try { PowerManager.PowerSupplyStatusChanged -= OnPowerManagerChanged; } catch { }
        try { PowerManager.EnergySaverStatusChanged -= OnPowerManagerChanged; } catch { }
        try { PowerManager.RemainingChargePercentChanged -= OnPowerManagerChanged; } catch { }
        try { NetworkInformation.NetworkStatusChanged -= OnNetworkStatusChanged; } catch { }
        try { MediaDevice.DefaultAudioRenderDeviceChanged -= OnAudioDeviceChanged; } catch { }
        try { MediaDevice.DefaultAudioCaptureDeviceChanged -= OnAudioDeviceChanged; } catch { }
        DetachHumanPresenceEvents();
        DetachMediaSessionEvents();
    }

    private void AttachHumanPresenceEvents()
    {
        try
        {
            if (!HumanPresenceDeviceSensor.IsApiSupported()) return;
            var sensor = HumanPresenceSensor.GetDefault();
            if (sensor == null) return;
            _humanPresenceSensor = sensor;
            _humanPresenceSensor.ReadingChanged += OnHumanPresenceReadingChanged;
        }
        catch { }
    }

    private void DetachHumanPresenceEvents()
    {
        var sensor = _humanPresenceSensor;
        _humanPresenceSensor = null;
        if (sensor != null)
        {
            try { sensor.ReadingChanged -= OnHumanPresenceReadingChanged; } catch { }
        }
    }

    private void OnHumanPresenceReadingChanged(HumanPresenceSensor sender, HumanPresenceSensorReadingChangedEventArgs args) =>
        NotifyExternalEvent("HumanPresenceReadingChanged");

    private async Task AttachMediaSessionEventsAsync()
    {
        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (manager == null) return;

            lock (_mediaLock)
            {
                if (!_eventSubscriptionsActive || _disposed) return;
                DetachMediaSessionEventsLocked();
                _mediaManager = manager;
                _mediaManager.CurrentSessionChanged += OnMediaCurrentSessionChanged;
                _mediaManager.SessionsChanged += OnMediaSessionsChanged;
                AttachCurrentMediaSessionLocked(manager.GetCurrentSession());
            }
        }
        catch { }
    }

    private void DetachMediaSessionEvents()
    {
        lock (_mediaLock)
        {
            DetachMediaSessionEventsLocked();
        }
    }

    private void DetachMediaSessionEventsLocked()
    {
        if (_mediaSession != null)
        {
            try { _mediaSession.PlaybackInfoChanged -= OnMediaPlaybackInfoChanged; } catch { }
            try { _mediaSession.MediaPropertiesChanged -= OnMediaPropertiesChanged; } catch { }
            _mediaSession = null;
        }

        if (_mediaManager != null)
        {
            try { _mediaManager.CurrentSessionChanged -= OnMediaCurrentSessionChanged; } catch { }
            try { _mediaManager.SessionsChanged -= OnMediaSessionsChanged; } catch { }
            _mediaManager = null;
        }
    }

    private void AttachCurrentMediaSessionLocked(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_mediaSession != null)
        {
            try { _mediaSession.PlaybackInfoChanged -= OnMediaPlaybackInfoChanged; } catch { }
            try { _mediaSession.MediaPropertiesChanged -= OnMediaPropertiesChanged; } catch { }
            _mediaSession = null;
        }

        if (session != null)
        {
            _mediaSession = session;
            try { _mediaSession.PlaybackInfoChanged += OnMediaPlaybackInfoChanged; } catch { }
            try { _mediaSession.MediaPropertiesChanged += OnMediaPropertiesChanged; } catch { }
        }
    }

    private void OnMediaCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        lock (_mediaLock)
        {
            if (!_eventSubscriptionsActive || _disposed) return;
            try { AttachCurrentMediaSessionLocked(sender.GetCurrentSession()); } catch { }
        }
        NotifyExternalEvent("MediaCurrentSessionChanged");
    }

    private void OnMediaSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args) =>
        NotifyExternalEvent("MediaSessionsChanged");

    private void OnMediaPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) =>
        NotifyExternalEvent("MediaPlaybackInfoChanged");

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) =>
        NotifyExternalEvent("MediaPropertiesChanged");

    private void OnPowerManagerChanged(object? sender, object e) => NotifyExternalEvent("PowerManager");
    private void OnNetworkStatusChanged(object? sender) => NotifyExternalEvent("NetworkStatusChanged");
    private void OnAudioDeviceChanged(object? sender, DefaultAudioRenderDeviceChangedEventArgs e) => NotifyExternalEvent("DefaultAudioRenderDeviceChanged");
    private void OnAudioDeviceChanged(object? sender, DefaultAudioCaptureDeviceChangedEventArgs e) => NotifyExternalEvent("DefaultAudioCaptureDeviceChanged");

    /// <summary>Schedules a debounced change-only sensor push in response to an OS/app state event.</summary>
    public void NotifyExternalEvent(string reason)
    {
        if (_disposed || !_settings.IsRegistered) return;
        _logger.Debug("Sensors", $"Scheduled event-driven sensor check ({reason}).");
        _eventDebounceTimer?.Dispose();
        _eventDebounceTimer = new Timer(async _ =>
        {
            try { await UpdateAllSensorsAsync(forceAll: false); }
            catch (Exception ex)
            {
                _logger.Error("Sensors", $"Event-driven update ({reason}) error", ex);
            }
        }, null, TimeSpan.FromMilliseconds(750), Timeout.InfiniteTimeSpan);
    }

    public void Reset()
    {
        StopPeriodicUpdates();
        _initialized = false;
        lock (_registeredSensors)
        {
            _registeredSensors.Clear();
        }
        lock (_lastSentFingerprints)
        {
            _lastSentFingerprints.Clear();
        }
    }

    public async Task UpdateAllSensorsAsync(bool forceAll = false)
    {
        if (_disposed || !_settings.IsRegistered) return;
        if (!await _updateLock.WaitAsync(0)) return;

        try
        {
            if (_disposed) return;
            var updates = new List<SensorUpdate>();
            var pendingFingerprints = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var sensor in _allSensors)
            {
                if (!IsSensorEnabled(sensor.UniqueId)) continue;

                // Register sensor if not yet registered
                bool isRegistered;
                lock (_registeredSensors)
                {
                    isRegistered = _registeredSensors.Contains(sensor.UniqueId);
                }

                if (!isRegistered)
                {
                    try
                    {
                        var reg = await sensor.GetRegistrationAsync();
                        if (!await _webhook.RegisterSensorAsync(reg))
                            continue;

                        lock (_registeredSensors)
                        {
                            _registeredSensors.Add(sensor.UniqueId);
                        }
                        lock (_lastSentFingerprints)
                        {
                            _lastSentFingerprints.Remove(sensor.UniqueId);
                        }
                    }
                    catch { continue; }
                }

                try
                {
                    var update = await sensor.GetUpdateAsync();
                    var fingerprint = JsonSerializer.Serialize(update, AppJsonContext.Default.SensorUpdate);
                    if (!forceAll)
                    {
                        lock (_lastSentFingerprints)
                        {
                            if (_lastSentFingerprints.TryGetValue(sensor.UniqueId, out var prev) &&
                                string.Equals(prev, fingerprint, StringComparison.Ordinal))
                            {
                                continue;
                            }
                        }
                    }

                    updates.Add(update);
                    pendingFingerprints[sensor.UniqueId] = fingerprint;
                }
                catch (Exception ex)
                {
                    _logger.Warning("Sensors", $"Failed to read sensor {sensor.UniqueId}: {ex.Message}");
                }
            }

            if (updates.Count > 0)
            {
                try
                {
                    var results = await _webhook.UpdateSensorsAsync(updates);
                    if (results != null)
                    {
                        LastSuccessfulUpdateUtc = DateTimeOffset.UtcNow;
                        LastError = null;
                        bool changed = false;
                        foreach (var (uniqueId, result) in results)
                        {
                            if (result.IsDisabled == true &&
                                (!_settings.Data.EnabledSensors.TryGetValue(uniqueId, out var current) || current))
                            {
                                // HA disabled this sensor - sync state
                                _settings.Data.EnabledSensors[uniqueId] = false;
                                changed = true;
                            }
                            else if (!result.Success &&
                                     string.Equals(result.Error?.Code, "not_registered", StringComparison.OrdinalIgnoreCase))
                            {
                                // Entity removed on HA server - re-register on next update cycle
                                lock (_registeredSensors)
                                {
                                    _registeredSensors.Remove(uniqueId);
                                }
                                lock (_lastSentFingerprints)
                                {
                                    _lastSentFingerprints.Remove(uniqueId);
                                }
                                pendingFingerprints.Remove(uniqueId);
                            }
                        }

                        lock (_lastSentFingerprints)
                        {
                            foreach (var (id, fp) in pendingFingerprints)
                            {
                                _lastSentFingerprints[id] = fp;
                            }
                        }

                        if (changed)
                        {
                            await _settings.SaveAsync();
                        }

                        SensorsUpdated?.Invoke();
                    }
                }
                catch (Exception ex)
                {
                    LastError = ex.Message;
                    _logger.Error("Sensors", "Failed to update sensors", ex);
                }
            }
        }
        finally
        {
            _updateLock.Release();
        }
    }

    public async Task DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        StopPeriodicUpdates();

        await _updateLock.WaitAsync();
        try
        {
            foreach (var sensor in _allSensors)
            {
                if (sensor is IDisposable disposable)
                    disposable.Dispose();
            }
        }
        finally
        {
            _updateLock.Release();
            _updateLock.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopPeriodicUpdates();

        _updateLock.Wait();
        try
        {
            foreach (var sensor in _allSensors)
            {
                if (sensor is IDisposable disposable)
                    disposable.Dispose();
            }
        }
        finally
        {
            _updateLock.Release();
            _updateLock.Dispose();
        }
    }
}
