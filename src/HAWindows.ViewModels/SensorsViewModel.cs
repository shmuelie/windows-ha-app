using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class SensorsViewModel : ObservableObject
{
    private readonly SensorManager _sensorManager;
    private readonly IUiDispatcher _dispatcher;
    private readonly List<SensorItemViewModel> _allSensors = new();
    private bool _loaded;

    public ObservableCollection<SensorItemViewModel> FilteredSensors { get; } = new();

    [ObservableProperty]
    public partial string SearchQuery { get; set; }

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

    public SensorsViewModel(SensorManager sensorManager, IUiDispatcher dispatcher)
    {
        _sensorManager = sensorManager;
        _dispatcher = dispatcher;
        SearchQuery = string.Empty;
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
                    _allSensors.Add(new SensorItemViewModel
                    {
                        UniqueId = sensor.UniqueId,
                        Name = sensor.Name,
                        IsEnabled = _sensorManager.IsSensorEnabled(sensor.UniqueId),
                        CurrentState = "...",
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
                }
            }
            finally
            {
                IsToggleSuppressed = false;
            }
        }

        await RefreshSensorStatesAsync();
    }

    public void ApplyFilter(string? query)
    {
        var trimmed = (query ?? string.Empty).Trim();
        SearchQuery = trimmed;

        var matches = string.IsNullOrEmpty(trimmed)
            ? _allSensors
            : _allSensors.Where(s =>
                s.Name.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
                s.UniqueId.Contains(trimmed, StringComparison.OrdinalIgnoreCase)).ToList();

        IsToggleSuppressed = true;
        try
        {
            FilteredSensors.Clear();
            foreach (var item in matches)
            {
                FilteredSensors.Add(item);
            }
        }
        finally
        {
            IsToggleSuppressed = false;
        }
    }

    public async Task RefreshSensorStatesAsync()
    {
        IsLoading = true;
        try
        {
            var sensorsById = _sensorManager.AllSensors.ToDictionary(s => s.UniqueId);
            var tasks = _allSensors.Select(async vm =>
            {
                if (!sensorsById.TryGetValue(vm.UniqueId, out var sensor)) return;
                string display;
                try
                {
                    var state = await Task.Run(() => sensor.GetStateAsync());
                    display = state?.ToString() ?? "unknown";
                }
                catch
                {
                    display = "error";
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
    }

    private bool CanRunBulkAction() => !IsBusy;

    [RelayCommand(CanExecute = nameof(CanRunBulkAction))]
    private async Task UpdateAllAsync()
    {
        IsBusy = true;
        try
        {
            await _sensorManager.UpdateAllSensorsAsync(forceAll: true);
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
            }

            await _sensorManager.SetAllSensorsEnabledAsync(enabled);
        }
        finally
        {
            IsToggleSuppressed = false;
            IsBusy = false;
        }
    }
}
