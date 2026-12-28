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
    private bool _suppressIntervalChange;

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
        ViewModel.AttachLiveUpdates();
        if (App.Current.SettingsWindow != null)
        {
            App.Current.SettingsWindow.Activated -= SettingsWindow_Activated;
            App.Current.SettingsWindow.Activated += SettingsWindow_Activated;
        }
        await ViewModel.InitializeAsync();
        SyncIntervalSelection();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _searchTimer.Stop();
        ViewModel.DetachLiveUpdates();
        if (App.Current.SettingsWindow != null)
        {
            App.Current.SettingsWindow.Activated -= SettingsWindow_Activated;
        }
    }

    private void SettingsWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            ViewModel.RefreshPermissions();
        }
    }

    private void SyncIntervalSelection()
    {
        _suppressIntervalChange = true;
        try
        {
            var current = ViewModel.UpdateIntervalSeconds.ToString();
            for (int i = 0; i < IntervalPresetCombo.Items.Count; i++)
            {
                if (IntervalPresetCombo.Items[i] is ComboBoxItem item &&
                    string.Equals(item.Tag?.ToString(), current, StringComparison.Ordinal))
                {
                    IntervalPresetCombo.SelectedIndex = i;
                    return;
                }
            }
            IntervalPresetCombo.SelectedIndex = 2; // 60s fallback
        }
        finally
        {
            _suppressIntervalChange = false;
        }
    }

    private void SensorSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var query = sender.Text;
        _searchTimer.Debounce(() => ViewModel.ApplyFilter(query), TimeSpan.FromMilliseconds(200));
    }

    private void StatusFilterCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StatusFilterCombo == null || StatusFilterCombo.SelectedIndex < 0) return;
        ViewModel.SetStatusFilter((SensorStatusFilter)StatusFilterCombo.SelectedIndex);
    }

    private async void IntervalPresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressIntervalChange) return;
        if (IntervalPresetCombo?.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out var seconds))
        {
            await ViewModel.SetUpdateIntervalSecondsAsync(seconds);
        }
    }

    private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
    {
        SensorSearchBox.Text = string.Empty;
        ViewModel.ClearFilters();
    }

    private async void SensorToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (ViewModel.IsToggleSuppressed) return;
        if (sender is not ToggleSwitch toggle || !toggle.IsLoaded || toggle.Tag is not string uniqueId) return;

        await ViewModel.SetSensorEnabledAsync(uniqueId, toggle.IsOn);
    }

    private void OpenSensorDetail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string uniqueId)
        {
            App.Current.SettingsWindow?.ShowSensorDetail(uniqueId);
        }
    }

    private async void OpenPermissionSettings_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string uri && Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            if (App.Current.KioskState.SuppressExternalNavigation)
                return;
            try { await Windows.System.Launcher.LaunchUriAsync(parsed); } catch { }
        }
    }
}
