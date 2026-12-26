using HAWindows.Platform;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace HAWindows.Views;

public sealed partial class SensorDetailPage : Page
{
    public SensorDetailViewModel ViewModel { get; }

    public SensorDetailPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SensorDetailViewModel>();
        this.InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is string uniqueId && !string.IsNullOrWhiteSpace(uniqueId))
        {
            await ViewModel.LoadAsync(uniqueId);
            DetailBreadcrumbBar.ItemsSource = new[]
            {
                ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings"),
                ResourceStrings.Get("Sensors_BreadcrumbSensors", "Sensors"),
                ViewModel.Name,
            };
        }
    }

    private void DetailBreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
            App.Current.SettingsWindow?.ShowSettings();
        else if (args.Index == 1)
            App.Current.SettingsWindow?.NavigateBack();
    }

    private async void SensorEnabledToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsToggleSuppressed) return;
        if (sender is not ToggleSwitch toggle || !toggle.IsLoaded) return;
        await ViewModel.SetEnabledAsync(toggle.IsOn);
    }

    private async void IdleThresholdBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (ViewModel.IsToggleSuppressed || double.IsNaN(args.NewValue)) return;
        await ViewModel.SaveIdleThresholdAsync((int)Math.Round(args.NewValue));
    }
}
