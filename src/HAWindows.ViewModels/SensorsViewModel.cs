using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class SensorsViewModel : ObservableObject
{
    private static readonly string[] CategoryOrder =
    [
        Sensors.SensorCategories.BatteryAndPower,
        Sensors.SensorCategories.Network,
        Sensors.SensorCategories.Hardware,
        Sensors.SensorCategories.DisplayAndAudio,
        Sensors.SensorCategories.PrivacyAndActivity,
        Sensors.SensorCategories.System,
    ];

    private readonly SensorManager _sensorManager;
    private readonly SettingsService? _settings;
    private readonly IUiDispatcher _dispatcher;
    private readonly IPermissionStatusProvider _permissionStatusProvider;
    private readonly List<SensorItemViewModel> _allSensors = new();
    private bool _loaded;

    public ObservableCollection<SensorItemViewModel> FilteredSensors { get; } = new();
    public ObservableCollection<SensorCategoryGroup> GroupedSensors { get; } = new();
    public ObservableCollection<SensorItemViewModel> UnavailableSensors { get; } = new();
    public ObservableCollection<SensorPermissionInfo> Permissions { get; } = new();

    [ObservableProperty]
    public partial string SearchQuery { get; set; }

    [ObservableProperty]
    public partial int SelectedStatusFilterIndex { get; set; }

    [ObservableProperty]
    public partial string EnabledSummary { get; set; } = "";

    [ObservableProperty]
    public partial bool ShowEmptyFilterState { get; set; }

    [ObservableProperty]
    public partial bool HasUnavailableSensors { get; set; }

    [ObservableProperty]
    public partial string LastUpdatedText { get; set; } = "Not synced yet";

    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial int UpdateIntervalSeconds { get; set; } = 60;

    [ObservableProperty]
    public partial bool HasDeniedPermissions { get; set; }

    [ObservableProperty]
    public partial string PermissionsSummary { get; set; } = "All checked permissions look good";

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyCanExecuteChangedFor(nameof(UpdateAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(EnableAllCommand))]
    [NotifyCanExecuteChangedFor(nameof(DisableAllCommand))]
    public partial bool IsBusy { get; set; }

    public bool IsNotBusy => !IsBusy;

    public bool IsToggleSuppressed { get; private set; }

    public SensorsViewModel(
        SensorManager sensorManager,
        IUiDispatcher dispatcher,
        SettingsService? settings = null,
        IPermissionStatusProvider? permissionStatusProvider = null)
    {
        _sensorManager = sensorManager;
        _dispatcher = dispatcher;
        _settings = settings;
        _permissionStatusProvider = permissionStatusProvider ?? EmptyPermissionStatusProvider.Default;
        SearchQuery = string.Empty;
        if (_settings != null)
        {
            UpdateIntervalSeconds = Math.Max(15, _settings.Data.SensorUpdateIntervalSeconds);
        }
    }

    public void AttachLiveUpdates()
    {
        _sensorManager.SensorsUpdated -= OnSensorsUpdated;
        _sensorManager.SensorsUpdated += OnSensorsUpdated;
    }

    public void DetachLiveUpdates()
    {
        _sensorManager.SensorsUpdated -= OnSensorsUpdated;
    }

    private void OnSensorsUpdated()
    {
        _dispatcher.TryEnqueue(() =>
        {
            RefreshSyncMetadata();
            _ = RefreshSensorStatesAsync();
        });
    }

    public async Task InitializeAsync()
    {
        if (!_loaded)
        {
            IsToggleSuppressed = true;
            try
            {
                _allSensors.Clear();
                foreach (var sensor in _sensorManager.AllSensors)
                {
                    var available = sensor.IsAvailableOnDevice();
                    var enabled = _sensorManager.IsSensorEnabled(sensor.UniqueId);
                    _allSensors.Add(new SensorItemViewModel
                    {
                        UniqueId = sensor.UniqueId,
                        Name = sensor.Name,
                        Category = sensor.Category,
                        IconGlyph = SensorFormatting.MapIconToGlyph(sensor.Icon, sensor.UniqueId),
                        SensorType = sensor.SensorType,
                        IsAvailableOnDevice = available,
                        IsEnabled = enabled,
                        CurrentState = !available ? "Unavailable" : (enabled ? "..." : "Disabled"),
                    });
                }

                ApplyFilter(SearchQuery);
                _loaded = true;
            }
            finally
            {
                IsToggleSuppressed = false;
            }
        }
        else
        {
            IsToggleSuppressed = true;
            try
            {
                foreach (var vm in _allSensors)
                {
                    vm.IsEnabled = _sensorManager.IsSensorEnabled(vm.UniqueId);
                    if (!vm.IsAvailableOnDevice)
                        vm.CurrentState = "Unavailable";
                    else if (!vm.IsEnabled)
                        vm.CurrentState = "Disabled";
                }
                ApplyFilter(SearchQuery);
            }
            finally
            {
                IsToggleSuppressed = false;
            }
        }

        if (_settings != null)
        {
            UpdateIntervalSeconds = Math.Max(15, _settings.Data.SensorUpdateIntervalSeconds);
        }

        RefreshSyncMetadata();
        RefreshPermissions();
        await RefreshSensorStatesAsync();
    }

    public void RefreshPermissions()
    {
        var list = _permissionStatusProvider.GetSensorPermissions();
        Permissions.Clear();
        int denied = 0;
        foreach (var item in list)
        {
            Permissions.Add(item);
            if (item.IsDenied) denied++;
        }

        HasDeniedPermissions = denied > 0;
        PermissionsSummary = denied > 0
            ? $"{denied} permission{(denied == 1 ? "" : "s")} denied in Windows Privacy Settings"
            : "Location, Microphone, Camera & Bluetooth checked";
    }

    public void RefreshSyncMetadata()
    {
        LastUpdatedText = _sensorManager.LastSuccessfulUpdateUtc is { } ts
            ? $"Last synced {ts.ToLocalTime():T}"
            : "Not synced yet";

        ErrorMessage = _sensorManager.LastError;
        HasError = !string.IsNullOrWhiteSpace(ErrorMessage);
    }

    public void SetStatusFilter(SensorStatusFilter filter)
    {
        SelectedStatusFilterIndex = (int)filter;
        ApplyFilter(SearchQuery);
    }

    public void ClearFilters()
    {
        SelectedStatusFilterIndex = (int)SensorStatusFilter.All;
        ApplyFilter(string.Empty);
    }

    public void ApplyFilter(string? query)
    {
        var trimmed = (query ?? string.Empty).Trim();
        SearchQuery = trimmed;

        var statusFilter = (SensorStatusFilter)Math.Clamp(SelectedStatusFilterIndex, 0, 2);

        bool Matches(SensorItemViewModel s)
        {
            if (statusFilter == SensorStatusFilter.Enabled && !s.IsEnabled) return false;
            if (statusFilter == SensorStatusFilter.Disabled && s.IsEnabled) return false;
            if (string.IsNullOrEmpty(trimmed)) return true;

            return s.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                   s.UniqueId.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                   s.Category.Contains(trimmed, StringComparison.OrdinalIgnoreCase);
        }

        var matches = _allSensors.Where(Matches).ToList();

        IsToggleSuppressed = true;
        try
        {
            FilteredSensors.Clear();
            foreach (var item in matches)
            {
                FilteredSensors.Add(item);
            }

            GroupedSensors.Clear();
            var availableMatches = matches.Where(s => s.IsAvailableOnDevice).ToList();
            var byCategory = availableMatches.GroupBy(s => s.Category).ToDictionary(g => g.Key, g => g.ToList());

            foreach (var cat in CategoryOrder)
            {
                if (!byCategory.TryGetValue(cat, out var items) || items.Count == 0) continue;
                var group = new SensorCategoryGroup(cat)
                {
                    Summary = $"{items.Count(i => i.IsEnabled)} of {items.Count} enabled",
                };
                foreach (var item in items)
                    group.Items.Add(item);
                GroupedSensors.Add(group);
            }

            foreach (var (cat, items) in byCategory)
            {
                if (CategoryOrder.Contains(cat) || items.Count == 0) continue;
                var group = new SensorCategoryGroup(cat)
                {
                    Summary = $"{items.Count(i => i.IsEnabled)} of {items.Count} enabled",
                };
                foreach (var item in items)
                    group.Items.Add(item);
                GroupedSensors.Add(group);
            }

            UnavailableSensors.Clear();
            foreach (var item in matches.Where(s => !s.IsAvailableOnDevice))
            {
                UnavailableSensors.Add(item);
            }

            HasUnavailableSensors = UnavailableSensors.Count > 0;
            ShowEmptyFilterState = matches.Count == 0 && _allSensors.Count > 0;
            UpdateEnabledSummary();
        }
        finally
        {
            IsToggleSuppressed = false;
        }
    }

    private void UpdateEnabledSummary()
    {
        var available = _allSensors.Where(s => s.IsAvailableOnDevice).ToList();
        var enabled = available.Count(s => s.IsEnabled);
        EnabledSummary = $"{enabled} of {available.Count} enabled";
    }

    public async Task RefreshSensorStatesAsync()
    {
        IsLoading = true;
        try
        {
            var sensorsById = _sensorManager.AllSensors.ToDictionary(s => s.UniqueId);
            var tasks = _allSensors.Select(async vm =>
            {
                if (!vm.IsAvailableOnDevice)
                {
                    _dispatcher.TryEnqueue(() => vm.CurrentState = "Unavailable");
                    return;
                }

                if (!vm.IsEnabled)
                {
                    _dispatcher.TryEnqueue(() => vm.CurrentState = "Disabled");
                    return;
                }

                if (!sensorsById.TryGetValue(vm.UniqueId, out var sensor)) return;
                string display;
                try
                {
                    var state = await Task.Run(() => sensor.GetStateAsync());
                    display = SensorFormatting.FormatState(sensor, state);
                }
                catch
                {
                    display = "Error";
                }

                _dispatcher.TryEnqueue(() => vm.CurrentState = display);
            });

            await Task.WhenAll(tasks);
        }
        finally
        {
            IsLoading = false;
        }
    }

    public async Task SetSensorEnabledAsync(string uniqueId, bool enabled)
    {
        if (IsToggleSuppressed) return;
        if (enabled == _sensorManager.IsSensorEnabled(uniqueId)) return;

        await _sensorManager.SetSensorEnabledAsync(uniqueId, enabled);

        var vm = _allSensors.FirstOrDefault(s => s.UniqueId == uniqueId);
        if (vm != null)
        {
            vm.IsEnabled = enabled;
            if (!enabled)
            {
                vm.CurrentState = "Disabled";
            }
            else if (vm.IsAvailableOnDevice)
            {
                var sensor = _sensorManager.AllSensors.FirstOrDefault(s => s.UniqueId == uniqueId);
                if (sensor != null)
                {
                    try
                    {
                        var state = await Task.Run(() => sensor.GetStateAsync());
                        vm.CurrentState = SensorFormatting.FormatState(sensor, state);
                    }
                    catch
                    {
                        vm.CurrentState = "Error";
                    }
                }
            }
        }

        ApplyFilter(SearchQuery);
        RefreshSyncMetadata();
    }

    public async Task SetUpdateIntervalSecondsAsync(int seconds)
    {
        var clamped = Math.Clamp(seconds, 15, 3600);
        UpdateIntervalSeconds = clamped;
        if (_settings != null)
        {
            _settings.Data.SensorUpdateIntervalSeconds = clamped;
            await _settings.SaveAsync();
            _sensorManager.StartPeriodicUpdates();
        }
    }

    private bool CanRunBulkAction() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunBulkAction))]
    private async Task UpdateAllAsync()
    {
        IsBusy = true;
        try
        {
            await _sensorManager.UpdateAllSensorsAsync(forceAll: true);
            RefreshSyncMetadata();
            await RefreshSensorStatesAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunBulkAction))]
    private Task EnableAllAsync() => SetAllSensorsAsync(true);

    [RelayCommand(CanExecute = nameof(CanRunBulkAction))]
    private Task DisableAllAsync() => SetAllSensorsAsync(false);

    private async Task SetAllSensorsAsync(bool enabled)
    {
        IsBusy = true;
        IsToggleSuppressed = true;
        try
        {
            foreach (var vm in _allSensors)
            {
                vm.IsEnabled = enabled;
                if (!vm.IsAvailableOnDevice)
                    vm.CurrentState = "Unavailable";
                else if (!enabled)
                    vm.CurrentState = "Disabled";
            }

            await _sensorManager.SetAllSensorsEnabledAsync(enabled);
        }
        finally
        {
            IsToggleSuppressed = false;
            IsBusy = false;
        }

        ApplyFilter(SearchQuery);
        if (enabled)
        {
            await RefreshSensorStatesAsync();
        }
        RefreshSyncMetadata();
    }
}
