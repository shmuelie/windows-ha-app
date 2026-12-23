using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using HAWindows.Sensors;

namespace HAWindows.Views;

public partial class SensorViewModel : ObservableObject
{
    public string UniqueId { get; init; } = "";
    public string Name { get; init; } = "";

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    [ObservableProperty]
    public partial string CurrentState { get; set; }

    public SensorViewModel()
    {
        CurrentState = "...";
    }
}

public sealed partial class SensorsPage : Page
{
    private readonly List<SensorViewModel> _sensorViewModels = new();
    private bool _suppressToggle;

    public SensorsPage()
    {
        this.InitializeComponent();
        LoadSensors();
    }

    private async void LoadSensors()
    {
        var manager = App.Current.SensorManager;

        _suppressToggle = true;
        try
        {
            foreach (var sensor in manager.AllSensors)
            {
                _sensorViewModels.Add(new SensorViewModel
                {
                    UniqueId = sensor.UniqueId,
                    Name = sensor.Name,
                    IsEnabled = manager.IsSensorEnabled(sensor.UniqueId),
                    CurrentState = "...",
                });
            }

            SensorList.ItemsSource = _sensorViewModels;
        }
        finally
        {
            _suppressToggle = false;
        }

        await RefreshSensorStatesAsync();
    }

    private async Task RefreshSensorStatesAsync()
    {
        LoadingRing.IsActive = true;
        try
        {
            var sensorsById = App.Current.SensorManager.AllSensors.ToDictionary(s => s.UniqueId);
            var tasks = _sensorViewModels.Select(async vm =>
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

                DispatcherQueue.TryEnqueue(() => vm.CurrentState = display);
            });

            await Task.WhenAll(tasks);
        }
        finally
        {
            LoadingRing.IsActive = false;
        }
    }

    private async void SensorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_suppressToggle) return;
        if (sender is not ToggleSwitch toggle || !toggle.IsLoaded || toggle.Tag is not string uniqueId) return;

        var manager = App.Current.SensorManager;
        if (toggle.IsOn == manager.IsSensorEnabled(uniqueId)) return;

        await manager.SetSensorEnabledAsync(uniqueId, toggle.IsOn);
    }

    private async void UpdateAllButton_Click(object sender, RoutedEventArgs e)
    {
        UpdateAllButton.IsEnabled = false;
        try
        {
            await App.Current.SensorManager.UpdateAllSensorsAsync();
            await RefreshSensorStatesAsync();
        }
        finally
        {
            UpdateAllButton.IsEnabled = true;
        }
    }

    private async void EnableAllButton_Click(object sender, RoutedEventArgs e)
    {
        await SetAllSensorsAsync(true);
    }

    private async void DisableAllButton_Click(object sender, RoutedEventArgs e)
    {
        await SetAllSensorsAsync(false);
    }

    private async Task SetAllSensorsAsync(bool enabled)
    {
        EnableAllButton.IsEnabled = false;
        DisableAllButton.IsEnabled = false;
        SensorList.IsEnabled = false;
        _suppressToggle = true;
        try
        {
            foreach (var vm in _sensorViewModels)
            {
                vm.IsEnabled = enabled;
            }
            await App.Current.SensorManager.SetAllSensorsEnabledAsync(enabled);
        }
        finally
        {
            _suppressToggle = false;
            SensorList.IsEnabled = true;
            EnableAllButton.IsEnabled = true;
            DisableAllButton.IsEnabled = true;
        }
    }
}
