using CommunityToolkit.WinUI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HAWindows.Platform;
using HAWindows.ViewModels;

namespace HAWindows.Views;

public sealed partial class SensorsPage : Page
{
    private readonly DispatcherQueueTimer _searchTimer;

    public SensorsViewModel ViewModel { get; }

    public SensorsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SensorsViewModel>();
        _searchTimer = DispatcherQueue.CreateTimer();
        this.InitializeComponent();
        SensorsBreadcrumbBar.ItemsSource = new[]
        {
            ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings"),
            ResourceStrings.Get("Sensors_BreadcrumbSensors", "Sensors"),
        };
    }

    private void SensorsBreadcrumbBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0)
        {
            App.Current.SettingsWindow?.ShowSettings();
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.InitializeAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _searchTimer.Stop();
    }

    private void SensorSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var query = sender.Text;
        _searchTimer.Debounce(() => ViewModel.ApplyFilter(query), TimeSpan.FromMilliseconds(200));
    }

    private async void SensorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsToggleSuppressed) return;
        if (sender is not ToggleSwitch toggle || !toggle.IsLoaded || toggle.Tag is not string uniqueId) return;

        await ViewModel.SetSensorEnabledAsync(uniqueId, toggle.IsOn);
    }
}
