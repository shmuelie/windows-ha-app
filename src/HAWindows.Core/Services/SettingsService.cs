using System.IO;
using System.Text.Json;
using HAWindows.Helpers;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages persistent application settings stored as JSON in the local app data folder.
/// </summary>
public sealed class SettingsService
{
    private readonly string _settingsFolder;
    private readonly string _settingsFile;
    private readonly ISecretProtector _secretProtector;
    private readonly IReadOnlyDictionary<string, bool>? _defaultEnabledSensors;
    private readonly SemaphoreSlim _ioLock = new(1, 1);

    public SettingsService(
        IAppStoragePaths storagePaths,
        ISecretProtector? secretProtector = null,
        IEnumerable<string>? defaultEnabledSensorIds = null)
        : this(storagePaths.SettingsFilePath, secretProtector, defaultEnabledSensorIds)
    {
    }

    public SettingsService(
        string settingsFilePath,
        ISecretProtector? secretProtector = null,
        IEnumerable<string>? defaultEnabledSensorIds = null)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
            throw new ArgumentException("Settings file path must not be empty.", nameof(settingsFilePath));

        _settingsFile = settingsFilePath;
        _settingsFolder = Path.GetDirectoryName(settingsFilePath) ?? ".";
        _secretProtector = secretProtector ?? PassthroughSecretProtector.Instance;
        _defaultEnabledSensors = defaultEnabledSensorIds != null
            ? AppSettings.CreateDefaultEnabledSensors(defaultEnabledSensorIds)
            : null;
    }

    public AppSettings Data { get; private set; } = new();

    public async Task LoadAsync()
    {
        bool needsSave = false;

        await _ioLock.WaitAsync();
        try
        {
            if (File.Exists(_settingsFile))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(_settingsFile);
                    Data = JsonSerializer.Deserialize(json, SettingsJsonContext.Default.AppSettings) ?? new AppSettings();

                    Data.AccessToken = UnprotectSecret(Data.AccessToken, ref needsSave);
                    Data.RefreshToken = UnprotectSecret(Data.RefreshToken, ref needsSave);
                    Data.WebhookId = UnprotectSecret(Data.WebhookId, ref needsSave);
                    Data.WebhookSecret = UnprotectSecret(Data.WebhookSecret, ref needsSave);

                    Data.Servers ??= new List<ServerProfile>();
                    foreach (var srv in Data.Servers)
                    {
                        srv.AccessToken = UnprotectSecret(srv.AccessToken, ref needsSave);
                        srv.RefreshToken = UnprotectSecret(srv.RefreshToken, ref needsSave);
                        srv.WebhookId = UnprotectSecret(srv.WebhookId, ref needsSave);
                        srv.WebhookSecret = UnprotectSecret(srv.WebhookSecret, ref needsSave);
                        srv.HomeWifiSsids ??= new List<string>();
                    }
                }
                catch (JsonException ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Corrupt settings file, resetting to defaults: {ex.Message}");
                    try
                    {
                        File.Copy(_settingsFile, _settingsFile + ".corrupt", overwrite: true);
                    }
                    catch { }
                    Data = new AppSettings();
                    needsSave = true;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to read settings file: {ex.Message}");
                    Data = new AppSettings();
                }
            }

            Data.Servers ??= new List<ServerProfile>();
            Data.HomeWifiSsids ??= new List<string>();
            Data.AllowedRemoteLaunchApps ??= new List<string>();
            Data.EnabledSensors ??= new Dictionary<string, bool>();
            if (_defaultEnabledSensors != null)
            {
                if (!File.Exists(_settingsFile))
                {
                    Data.EnabledSensors = new Dictionary<string, bool>(_defaultEnabledSensors, StringComparer.Ordinal);
                }
                else
                {
                    foreach (var (sensorId, defaultEnabled) in _defaultEnabledSensors)
                    {
                        if (!Data.EnabledSensors.ContainsKey(sensorId))
                        {
                            Data.EnabledSensors[sensorId] = defaultEnabled;
                            needsSave = true;
                        }
                    }
                }
            }
            else
            {
                foreach (var (sensorId, defaultEnabled) in AppSettings.CreateDefaultEnabledSensors())
                {
                    if (!Data.EnabledSensors.ContainsKey(sensorId))
                    {
                        Data.EnabledSensors[sensorId] = defaultEnabled;
                        needsSave = true;
                    }
                }
            }

            if (string.IsNullOrEmpty(Data.DeviceId))
            {
                Data.DeviceId = Guid.NewGuid().ToString("N");
                needsSave = true;
            }

            if (MigrateLegacyServerIfNeeded())
            {
                needsSave = true;
            }

            if (needsSave)
            {
                await SaveUnlockedAsync();
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private bool MigrateLegacyServerIfNeeded()
    {
        bool changed = false;
        if (Data.Servers.Count == 0 && !string.IsNullOrWhiteSpace(Data.ServerUrl))
        {
            var ssids = ServerUrlResolver.ParseSsids(Data.HomeWifiSsid, Data.HomeWifiSsids).ToList();
            var profile = new ServerProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = DeriveServerName(Data.ServerUrl),
                ServerUrl = Data.ServerUrl,
                RemoteUiUrl = Data.RemoteUiUrl,
                CloudhookUrl = Data.CloudhookUrl,
                AccessToken = Data.AccessToken,
                RefreshToken = Data.RefreshToken,
                WebhookId = Data.WebhookId,
                WebhookSecret = Data.WebhookSecret,
                DeviceId = Data.DeviceId,
                DeviceName = Data.DeviceName,
                HomeWifiSsids = ssids,
                PreferLocalOnEthernet = Data.PreferLocalOnEthernet,
            };
            Data.Servers.Add(profile);
            Data.ActiveServerId = profile.Id;
            changed = true;
        }
        else if (Data.Servers.Count > 0)
        {
            var active = Data.Servers.FirstOrDefault(s => s.Id == Data.ActiveServerId) ?? Data.Servers[0];
            if (Data.ActiveServerId != active.Id)
            {
                Data.ActiveServerId = active.Id;
                changed = true;
            }
            // Keep top-level legacy fields synchronized with active server when top-level is empty
            if (string.IsNullOrEmpty(Data.ServerUrl) && !string.IsNullOrEmpty(active.ServerUrl))
            {
                ApplyServerToTopLevel(active);
            }
        }

        return changed;
    }

    public static string DeriveServerName(string? serverUrl)
    {
        if (Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
            return uri.Host;
        return "Home Assistant";
    }

    public ServerProfile? GetActiveServer() =>
        Data.Servers.FirstOrDefault(s => s.Id == Data.ActiveServerId) ?? Data.Servers.FirstOrDefault();

    public void SyncTopLevelToActiveServer(string? displayName = null)
    {
        if (string.IsNullOrWhiteSpace(Data.ServerUrl))
            return;

        var active = Data.Servers.FirstOrDefault(s => s.Id == Data.ActiveServerId)
            ?? Data.Servers.FirstOrDefault(s => string.Equals(s.ServerUrl, Data.ServerUrl, StringComparison.OrdinalIgnoreCase));

        var ssids = ServerUrlResolver.ParseSsids(Data.HomeWifiSsid, Data.HomeWifiSsids).ToList();
        if (active == null)
        {
            active = new ServerProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = string.IsNullOrWhiteSpace(displayName) ? DeriveServerName(Data.ServerUrl) : displayName.Trim(),
            };
            Data.Servers.Add(active);
        }
        else if (!string.IsNullOrWhiteSpace(displayName))
        {
            active.Name = displayName.Trim();
        }

        active.ServerUrl = Data.ServerUrl;
        active.RemoteUiUrl = Data.RemoteUiUrl;
        active.CloudhookUrl = Data.CloudhookUrl;
        active.AccessToken = Data.AccessToken;
        active.RefreshToken = Data.RefreshToken;
        active.WebhookId = Data.WebhookId;
        active.WebhookSecret = Data.WebhookSecret;
        active.DeviceId = Data.DeviceId;
        active.DeviceName = Data.DeviceName;
        active.HomeWifiSsids = ssids;
        active.PreferLocalOnEthernet = Data.PreferLocalOnEthernet;
        active.ClientCertificateThumbprint = Data.ClientCertificateThumbprint;
        Data.ActiveServerId = active.Id;
    }

    private void ApplyServerToTopLevel(ServerProfile? server)
    {
        if (server == null)
        {
            Data.ActiveServerId = null;
            Data.ServerUrl = null;
            Data.RemoteUiUrl = null;
            Data.CloudhookUrl = null;
            Data.AccessToken = null;
            Data.RefreshToken = null;
            Data.WebhookId = null;
            Data.WebhookSecret = null;
            Data.HomeWifiSsid = null;
            Data.HomeWifiSsids = new List<string>();
            Data.ClientCertificateThumbprint = null;
            return;
        }

        Data.ActiveServerId = server.Id;
        Data.ServerUrl = server.ServerUrl;
        Data.RemoteUiUrl = server.RemoteUiUrl;
        Data.CloudhookUrl = server.CloudhookUrl;
        Data.AccessToken = server.AccessToken;
        Data.RefreshToken = server.RefreshToken;
        Data.WebhookId = server.WebhookId;
        Data.WebhookSecret = server.WebhookSecret;
        Data.DeviceId = string.IsNullOrEmpty(server.DeviceId) ? (Data.DeviceId ?? Guid.NewGuid().ToString("N")) : server.DeviceId;
        Data.DeviceName = server.DeviceName ?? Data.DeviceName;
        Data.HomeWifiSsids = [.. server.HomeWifiSsids];
        Data.HomeWifiSsid = server.HomeWifiSsids.Count > 0 ? string.Join(", ", server.HomeWifiSsids) : null;
        Data.PreferLocalOnEthernet = server.PreferLocalOnEthernet;
        Data.ClientCertificateThumbprint = server.ClientCertificateThumbprint;
    }

    public async Task<bool> SwitchActiveServerAsync(string serverId)
    {
        var target = Data.Servers.FirstOrDefault(s => s.Id == serverId);
        if (target == null) return false;

        SyncTopLevelToActiveServer();
        ApplyServerToTopLevel(target);
        await SaveAsync();
        return true;
    }

    public async Task<bool> RemoveServerAsync(string serverId)
    {
        var index = Data.Servers.FindIndex(s => s.Id == serverId);
        if (index < 0) return false;

        var wasActive = string.Equals(Data.ActiveServerId, serverId, StringComparison.Ordinal);
        Data.Servers.RemoveAt(index);

        if (wasActive)
        {
            ApplyServerToTopLevel(Data.Servers.FirstOrDefault());
        }

        await SaveAsync();
        return true;
    }

    public async Task SaveNewServerProfileAsync(string? displayName = null)
    {
        var ssids = ServerUrlResolver.ParseSsids(Data.HomeWifiSsid, Data.HomeWifiSsids).ToList();
        var existing = Data.Servers.FirstOrDefault(s =>
            string.Equals(s.ServerUrl, Data.ServerUrl, StringComparison.OrdinalIgnoreCase));

        if (existing != null)
        {
            Data.ActiveServerId = existing.Id;
            SyncTopLevelToActiveServer(displayName);
        }
        else
        {
            var profile = new ServerProfile
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = string.IsNullOrWhiteSpace(displayName) ? DeriveServerName(Data.ServerUrl) : displayName.Trim(),
                ServerUrl = Data.ServerUrl,
                RemoteUiUrl = Data.RemoteUiUrl,
                CloudhookUrl = Data.CloudhookUrl,
                AccessToken = Data.AccessToken,
                RefreshToken = Data.RefreshToken,
                WebhookId = Data.WebhookId,
                WebhookSecret = Data.WebhookSecret,
                DeviceId = Data.DeviceId ?? Guid.NewGuid().ToString("N"),
                DeviceName = Data.DeviceName,
                HomeWifiSsids = ssids,
                PreferLocalOnEthernet = Data.PreferLocalOnEthernet,
            };
            Data.Servers.Add(profile);
            Data.ActiveServerId = profile.Id;
        }

        await SaveAsync();
    }

    public async Task SaveAsync()
    {
        await _ioLock.WaitAsync();
        try
        {
            await SaveUnlockedAsync();
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task SaveUnlockedAsync()
    {
        string? tempFile = null;
        try
        {
            using var _ = SettingsFileLock.Acquire(_settingsFile);
            Directory.CreateDirectory(_settingsFolder);
            SyncTopLevelToActiveServer();
            var persistedServers = Data.Servers.Select(s => new ServerProfile
            {
                Id = s.Id,
                Name = s.Name,
                ServerUrl = s.ServerUrl,
                RemoteUiUrl = s.RemoteUiUrl,
                CloudhookUrl = s.CloudhookUrl,
                AccessToken = _secretProtector.Protect(s.AccessToken),
                RefreshToken = _secretProtector.Protect(s.RefreshToken),
                WebhookId = _secretProtector.Protect(s.WebhookId),
                WebhookSecret = _secretProtector.Protect(s.WebhookSecret),
                DeviceId = s.DeviceId,
                DeviceName = s.DeviceName,
                HomeWifiSsids = [.. s.HomeWifiSsids],
                PreferLocalOnEthernet = s.PreferLocalOnEthernet,
            }).ToList();

            var persisted = new AppSettings
            {
                ActiveServerId = Data.ActiveServerId,
                Servers = persistedServers,
                ServerUrl = Data.ServerUrl,
                AccessToken = _secretProtector.Protect(Data.AccessToken),
                RefreshToken = _secretProtector.Protect(Data.RefreshToken),
                WebhookId = _secretProtector.Protect(Data.WebhookId),
                WebhookSecret = _secretProtector.Protect(Data.WebhookSecret),
                CloudhookUrl = Data.CloudhookUrl,
                RemoteUiUrl = Data.RemoteUiUrl,
                DeviceId = Data.DeviceId,
                DeviceName = Data.DeviceName,
                MinimizeToTray = Data.MinimizeToTray,
                StartMinimized = Data.StartMinimized,
                LocationTrackingEnabled = Data.LocationTrackingEnabled,
                SensorUpdateIntervalSeconds = Data.SensorUpdateIntervalSeconds,
                UserIdleThresholdSeconds = Data.UserIdleThresholdSeconds,
                NotificationsEnabled = Data.NotificationsEnabled,
                TaskbarBadgeEnabled = Data.TaskbarBadgeEnabled,
                RemoteCommandsEnabled = Data.RemoteCommandsEnabled,
                PowerRemoteCommandsEnabled = Data.PowerRemoteCommandsEnabled,
                AppLaunchRemoteCommandsEnabled = Data.AppLaunchRemoteCommandsEnabled,
                AllowedRemoteLaunchApps = [.. Data.AllowedRemoteLaunchApps],
                DynamicLightingEnabled = Data.DynamicLightingEnabled,
                AppTheme = Data.AppTheme,
                PageZoomPercent = Data.PageZoomPercent,
                LaunchInFullscreen = Data.LaunchInFullscreen,
                KioskLockdownEnabled = Data.KioskLockdownEnabled,
                KeepScreenOn = Data.KeepScreenOn,
                RememberLastPage = Data.RememberLastPage,
                LastVisitedPath = Data.LastVisitedPath,
                AutoRefreshOnResume = Data.AutoRefreshOnResume,
                ConfirmExternalLinks = Data.ConfirmExternalLinks,
                ClientCertificateThumbprint = Data.ClientCertificateThumbprint,
                AppLockEnabled = Data.AppLockEnabled,
                AppLockTimeoutMinutes = Data.AppLockTimeoutMinutes,
                AssistHotkeyEnabled = Data.AssistHotkeyEnabled,
                AssistHotkey = Data.AssistHotkey,
                AssistAutoPlayTts = Data.AssistAutoPlayTts,
                AssistPreferredPipelineId = Data.AssistPreferredPipelineId,
                QuickActions = Data.QuickActions.Select(a => a.Clone()).ToList(),
                WindowX = Data.WindowX,
                WindowY = Data.WindowY,
                WindowWidth = Data.WindowWidth,
                WindowHeight = Data.WindowHeight,
                EnabledSensors = new Dictionary<string, bool>(Data.EnabledSensors),
                HomeWifiSsid = Data.HomeWifiSsid,
                HomeWifiSsids = [.. Data.HomeWifiSsids],
                PreferLocalOnEthernet = Data.PreferLocalOnEthernet,
            };
            var json = JsonSerializer.Serialize(persisted, SettingsJsonContext.Default.AppSettings);
            tempFile = Path.Combine(_settingsFolder, $"{Path.GetFileName(_settingsFile)}.{Guid.NewGuid():N}.tmp");
            await File.WriteAllTextAsync(tempFile, json);
            File.Move(tempFile, _settingsFile, overwrite: true);
            tempFile = null;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to save settings: {ex.Message}");
        }
        finally
        {
            if (tempFile != null)
            {
                try { File.Delete(tempFile); } catch { }
            }
        }
    }

    private string? UnprotectSecret(string? stored, ref bool needsSave)
    {
        var value = _secretProtector.Unprotect(stored, out var wasPlaintext);
        if (wasPlaintext && !string.IsNullOrEmpty(value))
            needsSave = true;
        return value;
    }

    public bool IsAuthenticated =>
        !string.IsNullOrEmpty(Data.ServerUrl) &&
        !string.IsNullOrEmpty(Data.RefreshToken);

    public bool IsRegistered =>
        IsAuthenticated && !string.IsNullOrEmpty(Data.WebhookId);
}
