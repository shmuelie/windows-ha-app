using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class TroubleshootingViewModel : ObservableObject
{
    private readonly AppLogger _logger;
    private readonly SettingsService _settings;
    private readonly WebSocketService _webSocket;
    private readonly WebhookService _webhook;
    private readonly SensorManager _sensorManager;
    private readonly LocationService _location;
    private readonly IUiDispatcher _dispatcher;
    private readonly ITroubleshootingPlatformService _platform;
    private bool _attached;

    public ObservableCollection<AppLogEntry> FilteredLogs { get; } = new();

    public string LogDirectory => _logger.LogDirectory;

    [ObservableProperty]
    public partial string WebSocketStatus { get; set; }

    [ObservableProperty]
    public partial string ActiveEndpointText { get; set; }

    [ObservableProperty]
    public partial string RegistrationStatus { get; set; }

    [ObservableProperty]
    public partial string LastSensorSyncText { get; set; }

    [ObservableProperty]
    public partial string LastLocationSyncText { get; set; }

    [ObservableProperty]
    public partial AppLogLevel SelectedMinLevel { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusOpen))]
    public partial string StatusMessage { get; set; }

    public bool IsStatusOpen => !string.IsNullOrEmpty(StatusMessage);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearWebViewCacheCommand))]
    [NotifyCanExecuteChangedFor(nameof(ForceReRegisterCommand))]
    public partial bool IsBusy { get; set; }

    public TroubleshootingViewModel(
        AppLogger logger,
        SettingsService settings,
        WebSocketService webSocket,
        WebhookService webhook,
        SensorManager sensorManager,
        LocationService location,
        IUiDispatcher dispatcher,
        ITroubleshootingPlatformService platform)
    {
        _logger = logger;
        _settings = settings;
        _webSocket = webSocket;
        _webhook = webhook;
        _sensorManager = sensorManager;
        _location = location;
        _dispatcher = dispatcher;
        _platform = platform;

        WebSocketStatus = "Disconnected";
        ActiveEndpointText = "Not connected";
        RegistrationStatus = "Not registered";
        LastSensorSyncText = "Never";
        LastLocationSyncText = "Never";
        SelectedMinLevel = AppLogLevel.Debug;
        StatusMessage = string.Empty;
    }

    public void Attach()
    {
        if (!_attached)
        {
            _logger.EntryAdded += OnLogEntryAdded;
            _attached = true;
        }
        RefreshDiagnostics();
        ReloadFilteredLogs();
    }

    public void Detach()
    {
        if (_attached)
        {
            _logger.EntryAdded -= OnLogEntryAdded;
            _attached = false;
        }
    }

    public void SetMinLevel(AppLogLevel level)
    {
        if (SelectedMinLevel == level) return;
        SelectedMinLevel = level;
        ReloadFilteredLogs();
    }

    [RelayCommand]
    public void RefreshDiagnostics()
    {
        WebSocketStatus = _webSocket.IsConnected
            ? $"Connected (since {FormatTimestamp(_webSocket.LastConnectedUtc)})"
            : string.IsNullOrEmpty(_webSocket.LastError)
                ? "Disconnected"
                : $"Disconnected ({_logger.Redact(_webSocket.LastError)})";

        var endpoint = _webhook.ActiveWebhookUrl ?? _settings.Data.ServerUrl;
        ActiveEndpointText = string.IsNullOrWhiteSpace(endpoint)
            ? "Not configured"
            : _logger.Redact(endpoint);

        RegistrationStatus = _settings.IsRegistered
            ? $"Registered ({_sensorManager.RegisteredSensorCount}/{_sensorManager.AllSensors.Count} sensors)"
            : "Not registered";

        LastSensorSyncText = _sensorManager.LastSuccessfulUpdateUtc is { } sensorTs
            ? FormatTimestamp(sensorTs)
            : string.IsNullOrEmpty(_sensorManager.LastError) ? "Never" : $"Failed ({_logger.Redact(_sensorManager.LastError)})";

        LastLocationSyncText = _location.LastLocationSentUtc is { } locTs
            ? FormatTimestamp(locTs)
            : _settings.Data.LocationTrackingEnabled ? "Pending" : "Disabled";
    }

    public void ReloadFilteredLogs()
    {
        var entries = _logger.GetEntries(SelectedMinLevel);
        FilteredLogs.Clear();
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            FilteredLogs.Add(entries[i]);
        }
    }

    private void OnLogEntryAdded(AppLogEntry entry)
    {
        if (entry.Level < SelectedMinLevel)
            return;

        _dispatcher.TryEnqueue(() =>
        {
            FilteredLogs.Insert(0, entry);
            while (FilteredLogs.Count > AppLogger.DefaultMaxEntries)
            {
                FilteredLogs.RemoveAt(FilteredLogs.Count - 1);
            }
        });
    }

    [RelayCommand]
    private void CopyLogs()
    {
        var text = _logger.FormatExportText(SelectedMinLevel);
        _platform.CopyToClipboard(string.IsNullOrEmpty(text) ? "(No log entries)" : text);
        StatusMessage = "Diagnostic logs copied to clipboard (secrets redacted).";
    }

    [RelayCommand]
    private async Task ExportLogsAsync()
    {
        var text = _logger.FormatExportText(SelectedMinLevel);
        var fileName = $"hawindows-logs-{DateTimeOffset.Now:yyyyMMdd-HHmmss}.log";
        var saved = await _platform.ExportTextFileAsync(fileName, text);
        if (saved)
        {
            StatusMessage = "Diagnostic logs exported.";
        }
    }

    [RelayCommand]
    private async Task OpenLogFolderAsync()
    {
        Directory.CreateDirectory(_logger.LogDirectory);
        var opened = await _platform.OpenFolderAsync(_logger.LogDirectory);
        if (!opened)
        {
            StatusMessage = $"Log directory: {_logger.LogDirectory}";
        }
    }

    [RelayCommand]
    private void ClearLogs()
    {
        _logger.ClearMemory();
        FilteredLogs.Clear();
        StatusMessage = "Cleared in-memory log view.";
    }

    private bool CanRunAction() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task ClearWebViewCacheAsync()
    {
        IsBusy = true;
        try
        {
            var ok = await _platform.ClearWebViewCacheAsync();
            StatusMessage = ok
                ? "WebView cache cleared and dashboard reloaded."
                : "Dashboard WebView is not currently loaded.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task ForceReRegisterAsync()
    {
        IsBusy = true;
        try
        {
            var ok = await _platform.ForceReRegisterAndSyncAsync();
            RefreshDiagnostics();
            StatusMessage = ok
                ? "Device registration refreshed and sensors synced."
                : "Could not refresh device registration. Check logs for details.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string FormatTimestamp(DateTimeOffset? utc) =>
        utc.HasValue ? utc.Value.ToLocalTime().ToString("g") : "Never";
}
