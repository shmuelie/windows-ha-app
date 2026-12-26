using HAWindows.Models;
using HAWindows.Sensors;

namespace HAWindows.Services;

/// <summary>
/// Manages all device sensors: registration, periodic updates, and enable/disable state.
/// </summary>
public sealed partial class SensorManager : IDisposable
{
    private readonly WebhookService _webhook;
    private readonly SettingsService _settings;
    private readonly AppLogger _logger;
    private readonly List<ISensor> _allSensors;
    private Timer? _updateTimer;
    private bool _initialized;
    private volatile bool _disposed;
    private readonly HashSet<string> _registeredSensors = new();
    private readonly SemaphoreSlim _updateLock = new(1, 1);

    public IReadOnlyList<ISensor> AllSensors => _allSensors;
    public DateTimeOffset? LastSuccessfulUpdateUtc { get; private set; }
    public string? LastError { get; private set; }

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

    public SensorManager(WebhookService webhook, SettingsService settings, AppLogger? logger = null)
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
            new BluetoothStateSensor(),
            new AudioOutputSensor(),
            new AudioVolumeSensor(),
            new ActiveWindowSensor(),
            new ScreenStateSensor(),
            new PowerSourceSensor(),
            new UptimeSensor(),
            new ProcessCountSensor(),
            new CurrentUserSensor(),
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
            try { await UpdateAllSensorsAsync(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Sensor update timer error: {ex.Message}");
            }
        }, null, TimeSpan.FromSeconds(5), interval);
    }

    public void StopPeriodicUpdates()
    {
        _updateTimer?.Dispose();
        _updateTimer = null;
    }

    public void Reset()
    {
        StopPeriodicUpdates();
        _initialized = false;
        lock (_registeredSensors)
        {
            _registeredSensors.Clear();
        }
    }

    public async Task UpdateAllSensorsAsync()
    {
        if (_disposed || !_settings.IsRegistered) return;
        if (!await _updateLock.WaitAsync(0)) return;

        try
        {
            if (_disposed) return;
            var updates = new List<SensorUpdate>();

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
                    }
                    catch { continue; }
                }

                try
                {
                    var update = await sensor.GetUpdateAsync();
                    updates.Add(update);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to read sensor {sensor.UniqueId}: {ex.Message}");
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
