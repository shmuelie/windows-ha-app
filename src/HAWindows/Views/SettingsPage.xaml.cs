using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;
using HAWindows.Services;

namespace HAWindows.Views;

public sealed partial class SettingsPage : Page
{
    private bool _loading = true;
    private bool _updatingStartupToggle;

    public SettingsPage()
    {
        this.InitializeComponent();
        LoadSettings();
    }

    private async void LoadSettings()
    {
        var data = App.Current.Settings.Data;

        ServerUrlText.Text = data.ServerUrl ?? "Not connected";
        DeviceNameText.Text = data.DeviceName ?? Environment.MachineName;
        WebhookIdText.Text = MaskSecret(data.WebhookId);

        MinimizeToTrayToggle.IsOn = data.MinimizeToTray;
        StartMinimizedToggle.IsOn = data.StartMinimized;
        SensorIntervalBox.Value = data.SensorUpdateIntervalSeconds;
        LocationTrackingToggle.IsOn = data.LocationTrackingEnabled;
        HomeWifiBox.Text = data.HomeWifiSsid ?? "";
        NotificationsToggle.IsOn = data.NotificationsEnabled;

        _loading = false;

        await LoadStartupTaskStateAsync();
    }

    private void ApplyStartupTaskState(StartupTaskState state)
    {
        switch (state)
        {
            case StartupTaskState.Enabled:
                StartOnBootToggle.IsOn = true;
                StartOnBootToggle.IsEnabled = true;
                SetStartupTaskStatus(null);
                break;
            case StartupTaskState.EnabledByPolicy:
                StartOnBootToggle.IsOn = true;
                StartOnBootToggle.IsEnabled = false;
                SetStartupTaskStatus("Managed by your organization's policy.");
                break;
            case StartupTaskState.Disabled:
                StartOnBootToggle.IsOn = false;
                StartOnBootToggle.IsEnabled = true;
                SetStartupTaskStatus(null);
                break;
            case StartupTaskState.DisabledByUser:
                StartOnBootToggle.IsOn = false;
                StartOnBootToggle.IsEnabled = false;
                SetStartupTaskStatus("Disabled in Windows Settings (Startup Apps) or Task Manager. Re-enable it there to launch on startup.");
                break;
            case StartupTaskState.DisabledByPolicy:
                StartOnBootToggle.IsOn = false;
                StartOnBootToggle.IsEnabled = false;
                SetStartupTaskStatus("Disabled by your organization's policy.");
                break;
        }
    }

    private void SetStartupTaskStatus(string? message)
    {
        StartupTaskStatusText.Text = message ?? "";
        StartupTaskStatusText.Visibility = string.IsNullOrEmpty(message)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private async Task LoadStartupTaskStateAsync()
    {
        _updatingStartupToggle = true;
        try
        {
            var startupTask = await StartupTask.GetAsync("HAWindowsStartup");
            ApplyStartupTaskState(startupTask.State);
        }
        catch
        {
            StartOnBootToggle.IsOn = false;
            StartOnBootToggle.IsEnabled = false;
            SetStartupTaskStatus("Startup launch is only available when installed as an MSIX package.");
        }
        finally
        {
            _updatingStartupToggle = false;
        }
    }

    private async void StartOnBootToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _updatingStartupToggle) return;

        _updatingStartupToggle = true;
        try
        {
            var startupTask = await StartupTask.GetAsync("HAWindowsStartup");
            if (StartOnBootToggle.IsOn)
            {
                var state = await startupTask.RequestEnableAsync();
                ApplyStartupTaskState(state);
            }
            else
            {
                startupTask.Disable();
                ApplyStartupTaskState(startupTask.State);
            }
        }
        catch
        {
            StartOnBootToggle.IsOn = !StartOnBootToggle.IsOn;
        }
        finally
        {
            _updatingStartupToggle = false;
        }
    }

    private static string MaskSecret(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "Not registered";
        if (value.Length <= 4) return "••••";
        return $"••••••{value[^4..]}";
    }

    private async void MinimizeToTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Current.Settings.Data.MinimizeToTray = MinimizeToTrayToggle.IsOn;
        await App.Current.Settings.SaveAsync();
    }

    private async void StartMinimizedToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Current.Settings.Data.StartMinimized = StartMinimizedToggle.IsOn;
        await App.Current.Settings.SaveAsync();
    }

    private async void SensorIntervalBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_loading || double.IsNaN(args.NewValue)) return;
        App.Current.Settings.Data.SensorUpdateIntervalSeconds = (int)args.NewValue;
        await App.Current.Settings.SaveAsync();

        // Restart sensor updates with new interval
        App.Current.SensorManager.StopPeriodicUpdates();
        App.Current.SensorManager.StartPeriodicUpdates();
    }

    private async void LocationTrackingToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Current.Settings.Data.LocationTrackingEnabled = LocationTrackingToggle.IsOn;
        await App.Current.Settings.SaveAsync();

        if (LocationTrackingToggle.IsOn)
        {
            var started = await App.Current.Location.StartTrackingAsync();
            if (!started)
            {
                LocationTrackingToggle.IsOn = false;
                App.Current.Settings.Data.LocationTrackingEnabled = false;
                await App.Current.Settings.SaveAsync();

                var dialog = new ContentDialog
                {
                    Title = "Location Access Denied",
                    Content = "Please enable location access in Windows Settings to use location tracking.",
                    CloseButtonText = "OK",
                    XamlRoot = this.XamlRoot
                };
                await dialog.ShowAsync();
            }
        }
        else
        {
            App.Current.Location.StopTracking();
        }
    }

    private async void HomeWifiBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var ssid = string.IsNullOrWhiteSpace(HomeWifiBox.Text) ? null : HomeWifiBox.Text.Trim();
        if (string.Equals(App.Current.Settings.Data.HomeWifiSsid, ssid, StringComparison.Ordinal))
            return;

        App.Current.Settings.Data.HomeWifiSsid = ssid;
        App.Current.Webhook.Reset();
        await App.Current.Settings.SaveAsync();
    }

    private async void NotificationsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Current.Settings.Data.NotificationsEnabled = NotificationsToggle.IsOn;
        await App.Current.Settings.SaveAsync();
    }

    private void TestNotificationButton_Click(object sender, RoutedEventArgs e)
    {
        App.Current.Notifications.ShowSimpleNotification(
            "HA Windows",
            "Test notification from Home Assistant Windows companion app!");
    }

    private async void SendLocationButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var sent = await App.Current.Location.SendSingleLocationAsync();
            if (sent)
            {
                App.Current.Notifications.ShowSimpleNotification(
                    "Location Sent",
                    "Your current location has been sent to Home Assistant.");
            }
            else
            {
                App.Current.Notifications.ShowSimpleNotification(
                    "Location Unavailable",
                    "Could not send location. Check Windows location permissions and server registration.");
            }
        }
        catch (Exception ex)
        {
            App.Current.Notifications.ShowSimpleNotification(
                "Location Error",
                $"Failed to send location: {ex.Message}");
        }
    }

    private void ManageSensorsButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Current.MainWindow is MainWindow mainWindow)
        {
            mainWindow.NavigateToSensors();
        }
        else
        {
            Frame.Navigate(typeof(SensorsPage));
        }
    }

    private async void DisconnectButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            Title = "Disconnect?",
            Content = "This will remove all connection data and reset the app. You will need to set up the connection again.",
            PrimaryButtonText = "Disconnect",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = this.XamlRoot
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            if (App.Current.MainWindow is MainWindow mainWindow)
            {
                await mainWindow.DisconnectAsync();
            }
        }
    }
}
