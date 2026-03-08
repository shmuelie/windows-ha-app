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
    private bool _isEnabled;

    [ObservableProperty]
    private string _currentState = "...";
}

public sealed partial class SensorsPage : Page
{
    private readonly List<SensorViewModel> _sensorViewModels = new();
    private bool _loading = true;

    public SensorsPage()
    {
        this.InitializeComponent();
        LoadSensors();
    }

    private async void LoadSensors()
    {
        var manager = App.Current.SensorManager;

        foreach (var sensor in manager.AllSensors)
        {
            var vm = new SensorViewModel
            {
                UniqueId = sensor.UniqueId,
                Name = sensor.Name,
                IsEnabled = manager.IsSensorEnabled(sensor.UniqueId),
            };

            try
            {
                var state = await sensor.GetStateAsync();
                vm.CurrentState = state?.ToString() ?? "unknown";
            }
            catch
            {
                vm.CurrentState = "error";
            }

            _sensorViewModels.Add(vm);
        }

        SensorList.ItemsSource = _sensorViewModels;
        _loading = false;
    }

    private async void SensorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is ToggleSwitch toggle && toggle.Tag is string uniqueId)
        {
            await App.Current.SensorManager.SetSensorEnabledAsync(uniqueId, toggle.IsOn);
        }
    }

    private async void UpdateAllButton_Click(object sender, RoutedEventArgs e)
    {
        await App.Current.SensorManager.UpdateAllSensorsAsync();

        // Refresh displayed states
        foreach (var vm in _sensorViewModels)
        {
            var sensor = App.Current.SensorManager.AllSensors
                .FirstOrDefault(s => s.UniqueId == vm.UniqueId);
            if (sensor != null)
            {
                try
                {
                    var state = await sensor.GetStateAsync();
                    vm.CurrentState = state?.ToString() ?? "unknown";
                }
                catch
                {
                    vm.CurrentState = "error";
                }
            }
        }
    }

    private async void EnableAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var vm in _sensorViewModels)
        {
            vm.IsEnabled = true;
            App.Current.Settings.Data.EnabledSensors[vm.UniqueId] = true;
        }
        await App.Current.Settings.SaveAsync();
    }

    private async void DisableAllButton_Click(object sender, RoutedEventArgs e)
    {
        foreach (var vm in _sensorViewModels)
        {
            vm.IsEnabled = false;
            App.Current.Settings.Data.EnabledSensors[vm.UniqueId] = false;
        }
        await App.Current.Settings.SaveAsync();
    }
}
