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
            TaskbarBadgeToggle.IsOn = ViewModel.TaskbarBadgeEnabled;
            RemoteCommandsToggle.IsOn = ViewModel.RemoteCommandsEnabled;
            PowerRemoteCommandsToggle.IsOn = ViewModel.PowerRemoteCommandsEnabled;
            AppLaunchRemoteCommandsToggle.IsOn = ViewModel.AppLaunchRemoteCommandsEnabled;
            AllowedRemoteLaunchAppsBox.Text = ViewModel.AllowedRemoteLaunchAppsText;
            DynamicLightingToggle.IsOn = ViewModel.DynamicLightingEnabled;
            MediaPlaybackRemoteCommandsToggle.IsOn = ViewModel.MediaPlaybackRemoteCommandsEnabled;
            PageZoomBox.Value = ViewModel.PageZoomPercent;
            LaunchInFullscreenToggle.IsOn = ViewModel.LaunchInFullscreen;
            KioskLockdownToggle.IsOn = ViewModel.KioskLockdownEnabled;
            KeepScreenOnToggle.IsOn = ViewModel.KeepScreenOn;
            RememberLastPageToggle.IsOn = ViewModel.RememberLastPage;
            AutoRefreshOnResumeToggle.IsOn = ViewModel.AutoRefreshOnResume;
            ConfirmExternalLinksToggle.IsOn = ViewModel.ConfirmExternalLinks;
            AppLockToggle.IsOn = ViewModel.AppLockEnabled;
            AssistHotkeyToggle.IsOn = ViewModel.AssistHotkeyEnabled;
            AssistAutoPlayTtsToggle.IsOn = ViewModel.AssistAutoPlayTts;

            int hotkeyIdx = 0;
            for (int i = 0; i < AssistHotkeyCombo.Items.Count; i++)
            {
                if (AssistHotkeyCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag?.ToString(), ViewModel.AssistHotkey, StringComparison.OrdinalIgnoreCase))
                {
                    hotkeyIdx = i;
                    break;
                }
            }
            AssistHotkeyCombo.SelectedIndex = hotkeyIdx;

            // Select matching client certificate
            var targetThumb = ViewModel.ClientCertificateThumbprint ?? "";
            int certIdx = 0;
            for (int i = 0; i < ViewModel.AvailableClientCertificates.Count; i++)
            {
                if (string.Equals(ViewModel.AvailableClientCertificates[i].Thumbprint, targetThumb, StringComparison.OrdinalIgnoreCase))
                {
                    certIdx = i;
                    break;
                }
            }
            if (ViewModel.AvailableClientCertificates.Count > 0)
                ClientCertComboBox.SelectedIndex = certIdx;

            // Select matching lock timeout
            var timeoutTag = ViewModel.AppLockTimeoutMinutes.ToString();
            int timeoutIdx = 2; // 5 min default
            for (int i = 0; i < AppLockTimeoutCombo.Items.Count; i++)
            {
                if (AppLockTimeoutCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag?.ToString(), timeoutTag, StringComparison.Ordinal))
                {
                    timeoutIdx = i;
                    break;
                }
            }
            AppLockTimeoutCombo.SelectedIndex = timeoutIdx;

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

    private async void TaskbarBadgeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetTaskbarBadgeEnabledAsync(TaskbarBadgeToggle.IsOn);
        App.Current.MainWindow?.RefreshTaskbarBadge();
    }

    private async void RemoteCommandsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetRemoteCommandsEnabledAsync(RemoteCommandsToggle.IsOn);
    }

    private async void PowerRemoteCommandsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetPowerRemoteCommandsEnabledAsync(PowerRemoteCommandsToggle.IsOn);
    }

    private async void AppLaunchRemoteCommandsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetAppLaunchRemoteCommandsEnabledAsync(AppLaunchRemoteCommandsToggle.IsOn);
    }

    private async void AllowedRemoteLaunchAppsBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SaveAllowedRemoteLaunchAppsAsync(AllowedRemoteLaunchAppsBox.Text);
    }

    private async void DynamicLightingToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetDynamicLightingEnabledAsync(DynamicLightingToggle.IsOn);
        if (DynamicLightingToggle.IsOn)
            App.Current.DynamicLighting.Start();
        else
            App.Current.DynamicLighting.Stop();
    }

    private async void MediaPlaybackRemoteCommandsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetMediaPlaybackRemoteCommandsEnabledAsync(MediaPlaybackRemoteCommandsToggle.IsOn);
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

    private async void KioskLockdownToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetKioskLockdownEnabledAsync(KioskLockdownToggle.IsOn);
        App.Current.RefreshKioskState();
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

    private async void ClientCertComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (ClientCertComboBox.SelectedItem is HAWindows.Services.ClientCertificateSummary cert)
        {
            await ViewModel.SetClientCertificateThumbprintAsync(cert.Thumbprint);
        }
    }

    private async void TlsGuidanceButton_Click(object sender, RoutedEventArgs e)
    {
        var host = Uri.TryCreate(App.Current.Settings.Data.ServerUrl, UriKind.Absolute, out var u) ? u.Host : null;
        var guidance = HAWindows.Services.ClientCertificateService.BuildTrustedRootGuidance(host);
        var dialog = new ContentDialog
        {
            Title = "Trusting Private or Self-Signed Certificates",
            Content = guidance,
            CloseButtonText = "Close",
            XamlRoot = this.XamlRoot,
        };
        await dialog.ShowAsync();
    }

    private async void AppLockToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        var actual = await ViewModel.SetAppLockEnabledAsync(AppLockToggle.IsOn);
        if (actual != AppLockToggle.IsOn)
        {
            _syncingControls = true;
            try { AppLockToggle.IsOn = actual; }
            finally { _syncingControls = false; }
        }
    }

    private async void AppLockTimeoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (AppLockTimeoutCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out var minutes))
        {
            await ViewModel.SetAppLockTimeoutMinutesAsync(minutes);
        }
    }

    private void LockNowButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.LockAppNow();
    }

    private void OpenAssistButton_Click(object sender, RoutedEventArgs e)
    {
        App.Current.ShowAssistWindow();
    }

    private async void AssistHotkeyToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetAssistHotkeyEnabledAsync(AssistHotkeyToggle.IsOn);
        App.Current.MainWindow?.RefreshAssistHotkey();
    }

    private async void AssistHotkeyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingControls) return;
        if (AssistHotkeyCombo.SelectedItem is ComboBoxItem item && item.Tag is string hotkey)
        {
            await ViewModel.SetAssistHotkeyAsync(hotkey);
            App.Current.MainWindow?.RefreshAssistHotkey();
        }
    }

    private async void AssistAutoPlayTtsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_syncingControls) return;
        await ViewModel.SetAssistAutoPlayTtsAsync(AssistAutoPlayTtsToggle.IsOn);
    }

    private void OpenQuickControlsButton_Click(object sender, RoutedEventArgs e)
    {
        App.Current.SettingsWindow?.ShowQuickControls();
    }

    private void TestNotificationButton_Click(object sender, RoutedEventArgs e)
    {
        ViewModel.SendTestNotificationCommand.Execute(null);
        TestNotificationStatusBar.Title = ViewModel.TestNotificationSucceeded
            ? "Test Notification Sent"
            : "Test Notification Failed";
        TestNotificationStatusBar.Message = ViewModel.TestNotificationStatusMessage;
        TestNotificationStatusBar.Severity = ViewModel.TestNotificationSucceeded
            ? InfoBarSeverity.Success
            : InfoBarSeverity.Warning;
        TestNotificationStatusBar.IsOpen = ViewModel.HasTestNotificationStatus;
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
