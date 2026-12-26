using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using HAWindows.ViewModels;

namespace HAWindows.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; }
    private bool _syncingControls = true;

    public SettingsPage()
    {
        ViewModel = App.Current.Services.GetRequiredService<SettingsViewModel>();
        this.InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        await ViewModel.InitializeAsync();
        SyncControlsFromViewModel();
    }

    private void SyncControlsFromViewModel()
    {
        _syncingControls = true;
        try
        {
            ServerUrlText.Text = ViewModel.ServerUrl;
            DeviceNameText.Text = ViewModel.DeviceName;
            WebhookIdText.Text = ViewModel.MaskedWebhookId;

            MinimizeToTrayToggle.IsOn = ViewModel.MinimizeToTray;
            StartMinimizedToggle.IsOn = ViewModel.StartMinimized;
            StartOnBootToggle.IsOn = ViewModel.StartOnBoot;
            StartOnBootToggle.IsEnabled = ViewModel.IsStartOnBootEnabled;
            StartupTaskStatusText.Text = ViewModel.StartupTaskStatusMessage;
            StartupTaskStatusText.Visibility = ViewModel.HasStartupTaskStatus ? Visibility.Visible : Visibility.Collapsed;

            SensorIntervalBox.Value = ViewModel.SensorUpdateIntervalSeconds;
            LocationTrackingToggle.IsOn = ViewModel.LocationTrackingEnabled;
            HomeWifiBox.Text = ViewModel.HomeWifiSsid;
            PreferEthernetToggle.IsOn = ViewModel.PreferLocalOnEthernet;
            NotificationsToggle.IsOn = ViewModel.NotificationsEnabled;
            RemoteCommandsToggle.IsOn = ViewModel.RemoteCommandsEnabled;
            PageZoomBox.Value = ViewModel.PageZoomPercent;
            LaunchInFullscreenToggle.IsOn = ViewModel.LaunchInFullscreen;
            KeepScreenOnToggle.IsOn = ViewModel.KeepScreenOn;
            RememberLastPageToggle.IsOn = ViewModel.RememberLastPage;
            AutoRefreshOnResumeToggle.IsOn = ViewModel.AutoRefreshOnResume;
            ConfirmExternalLinksToggle.IsOn = ViewModel.ConfirmExternalLinks;

            ThemeComboBox.SelectedIndex = ViewModel.AppTheme switch
            {
                "HomeAssistant" => 1,
                "Light" => 2,
                "Dark" => 3,
                _ => 0,
            };
        }
        finally
        {
            _syncingControls = false;
        }
    }

    private async void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (ThemeComboBox.SelectedItem is ComboBoxItem { Tag: string theme })
        {
            await ViewModel.SetAppThemeAsync(theme);
        }
    }

    private async void StartOnBootToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetStartOnBootAsync(StartOnBootToggle.IsOn);
        SyncControlsFromViewModel();
    }

    private async void MinimizeToTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetMinimizeToTrayAsync(MinimizeToTrayToggle.IsOn);
    }

    private async void StartMinimizedToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetStartMinimizedAsync(StartMinimizedToggle.IsOn);
    }

    private async void SensorIntervalBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncingControls || double.IsNaN(args.NewValue)) return;
        await ViewModel.SetSensorUpdateIntervalAsync(args.NewValue);
    }

    private async void LocationTrackingToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetLocationTrackingAsync(LocationTrackingToggle.IsOn);
        SyncControlsFromViewModel();
    }

    private async void HomeWifiBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SaveHomeWifiSsidAsync(HomeWifiBox.Text);
    }

    private async void PreferEthernetToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetPreferLocalOnEthernetAsync(PreferEthernetToggle.IsOn);
    }

    private void AddServerButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.AddServerCommand.Execute(null);
    }

    private async void SwitchServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string serverId })
        {
            await ViewModel.SwitchServerAsync(serverId);
            SyncControlsFromViewModel();
        }
    }

    private async void RemoveServerButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string serverId })
        {
            await ViewModel.RemoveServerAsync(serverId);
            SyncControlsFromViewModel();
        }
    }

    private async void NotificationsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetNotificationsEnabledAsync(NotificationsToggle.IsOn);
    }

    private async void RemoteCommandsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetRemoteCommandsEnabledAsync(RemoteCommandsToggle.IsOn);
    }

    private void OpenNotificationHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        App.Current.SettingsWindow?.ShowNotificationHistory();
    }

    private async void PageZoomBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_syncingControls || double.IsNaN(args.NewValue)) return;
        await ViewModel.SetPageZoomPercentAsync(args.NewValue);
        App.Current.MainWindow?.ApplyDashboardZoom(ViewModel.PageZoomPercent);
    }

    private async void LaunchInFullscreenToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetLaunchInFullscreenAsync(LaunchInFullscreenToggle.IsOn);
    }

    private async void KeepScreenOnToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetKeepScreenOnAsync(KeepScreenOnToggle.IsOn);
        App.Current.MainWindow?.ApplyKeepScreenOn(KeepScreenOnToggle.IsOn);
    }

    private async void RememberLastPageToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetRememberLastPageAsync(RememberLastPageToggle.IsOn);
    }

    private async void AutoRefreshOnResumeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetAutoRefreshOnResumeAsync(AutoRefreshOnResumeToggle.IsOn);
    }

    private async void ConfirmExternalLinksToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetConfirmExternalLinksAsync(ConfirmExternalLinksToggle.IsOn);
    }

    private void TestNotificationButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SendTestNotificationCommand.Execute(null);
    }

    private async void SendLocationButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.SendLocationNowCommand.ExecuteAsync(null);
    }

    private void ManageSensorsButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.ManageSensorsCommand.Execute(null);
    }

    private void OpenTroubleshootingButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.OpenTroubleshootingCommand.Execute(null);
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        await ViewModel.DisconnectCommand.ExecuteAsync(null);
    }
}
