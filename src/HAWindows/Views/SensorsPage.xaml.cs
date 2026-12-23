using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HAWindows.ViewModels;

namespace HAWindows.Views;

public sealed partial class SensorsPage : Page
{
    public SensorsViewModel ViewModel { get; }

    public SensorsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SensorsViewModel>();
        this.InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.InitializeAsync();
    }

    private async void SensorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsToggleSuppressed) return;
        if (sender is not ToggleSwitch toggle || !toggle.IsLoaded || toggle.Tag is not string uniqueId) return;

        await ViewModel.SetSensorEnabledAsync(uniqueId, toggle.IsOn);
    }
}
