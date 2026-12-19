using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Windowing;
using HAWindows.Views;
using HAWindows.Services;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using WinRT.Interop;

namespace HAWindows;

public sealed partial class MainWindow : Window
{
    private readonly AppWindow _appWindow;
    private bool _isExiting;
    private int _reRegistering;
    private DashboardPage? _cachedDashboard;

    internal void RegisterDashboardPage(DashboardPage page) => _cachedDashboard = page;

    private void ClearDashboardCache()
    {
        _cachedDashboard?.CleanupWebView();
        _cachedDashboard = null;
        var prevSize = ContentFrame.CacheSize;
        ContentFrame.CacheSize = 0;
        ContentFrame.CacheSize = Math.Max(prevSize, 1);
    }

    public ICommand ShowWindowCommand { get; }
    public ICommand NavigateDashboardCommand { get; }
    public ICommand NavigateSettingsCommand { get; }
    public ICommand ExitCommand { get; }

    public MainWindow()
    {
        this.InitializeComponent();

        ShowWindowCommand = new RelayCommand(BringToFront);
        NavigateDashboardCommand = new RelayCommand(() => NavigateTo("dashboard"));
        NavigateSettingsCommand = new RelayCommand(() => NavigateTo("settings"));
        ExitCommand = new RelayCommand(ExitApp);

        Title = "HA Windows";
        _appWindow = GetAppWindowForCurrentWindow();
        _appWindow.Closing += OnClosing;
        _appWindow.SetIcon("Assets/trayicon.ico");

        _appWindow.Resize(new Windows.Graphics.SizeInt32(1200, 800));

        App.Current.Webhook.RegistrationExpired += OnRegistrationExpired;

        // Navigate to appropriate page
        var settings = App.Current.Settings;
        if (string.IsNullOrEmpty(settings.Data.ServerUrl) || string.IsNullOrEmpty(settings.Data.RefreshToken))
        {
            ContentFrame.Navigate(typeof(SetupPage));
        }
        else
        {
            ContentFrame.Navigate(typeof(DashboardPage));
            NavView.SelectedItem = NavView.MenuItems[0];

            // Start background services
            _ = StartBackgroundServicesAsync();
        }
    }

    private async Task StartBackgroundServicesAsync()
    {
        var app = App.Current;
        try
        {
            // Re-register if authenticated but registration was cleared (e.g. after HTTP 410)
            if (app.Settings.IsAuthenticated && !app.Settings.IsRegistered)
            {
                var registered = await app.Registration.RegisterDeviceAsync();
                if (!registered)
                {
                    DispatcherQueue.TryEnqueue(NavigateToSetup);
                    return;
                }
            }
            else if (app.Settings.IsRegistered)
            {
                // Update device registration metadata on startup
                await app.Registration.UpdateRegistrationAsync();
            }

            await app.SensorManager.InitializeAsync();
            app.SensorManager.StartPeriodicUpdates();

            await app.WebSocket.ConnectAsync();
            await app.WebSocket.SubscribeToNotificationsAsync(app.Notifications);

            if (app.Settings.Data.LocationTrackingEnabled)
            {
                await app.Location.StartTrackingAsync();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Background service error: {ex.Message}");
        }
    }

    private async void OnRegistrationExpired()
    {
        if (Interlocked.CompareExchange(ref _reRegistering, 1, 0) != 0)
            return;

        try
        {
            var app = App.Current;
            app.SensorManager.Reset();
            app.Location.StopTracking();
            await app.WebSocket.DisconnectAsync();

            if (app.Settings.IsAuthenticated && await app.Registration.RegisterDeviceAsync())
            {
                await StartBackgroundServicesAsync();
            }
            else
            {
                DispatcherQueue.TryEnqueue(NavigateToSetup);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Re-registration failed: {ex.Message}");
            DispatcherQueue.TryEnqueue(NavigateToSetup);
        }
        finally
        {
            Interlocked.Exchange(ref _reRegistering, 0);
        }
    }

    public void NavigateToSetup()
    {
        ClearDashboardCache();
        ContentFrame.Navigate(typeof(SetupPage));
    }

    public void NavigateToDashboard()
    {
        ContentFrame.Navigate(typeof(DashboardPage));
        NavView.SelectedItem = NavView.MenuItems[0];

        // Stop any existing background services before restarting
        App.Current.SensorManager?.StopPeriodicUpdates();
        _ = StartBackgroundServicesAsync();
    }

    public void NavigateToDashboardPath(string relativePath)
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        if (ContentFrame.CurrentSourcePageType != typeof(DashboardPage))
        {
            ContentFrame.Navigate(typeof(DashboardPage));
            NavView.SelectedItem = NavView.MenuItems[0];
        }

        if (ContentFrame.Content is DashboardPage dashboard)
        {
            dashboard.NavigateToPath(relativePath);
        }
    }

    public void NavigateToSettings()
    {
        ContentFrame.Navigate(typeof(SettingsPage));
        NavView.SelectedItem = NavView.SettingsItem;
    }

    private void NavigateTo(string tag)
    {
        BringToFront();
        switch (tag)
        {
            case "dashboard":
                ContentFrame.Navigate(typeof(DashboardPage));
                NavView.SelectedItem = NavView.MenuItems[0];
                break;
            case "sensors":
                ContentFrame.Navigate(typeof(SensorsPage));
                NavView.SelectedItem = NavView.MenuItems[1];
                break;
            case "settings":
                ContentFrame.Navigate(typeof(SettingsPage));
                NavView.SelectedItem = NavView.FooterMenuItems.Count > 0
                    ? NavView.FooterMenuItems[0]
                    : NavView.SettingsItem;
                break;
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ContentFrame.Navigate(typeof(SettingsPage));
            return;
        }

        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
        {
            switch (tag)
            {
                case "dashboard":
                    ContentFrame.Navigate(typeof(DashboardPage));
                    break;
                case "sensors":
                    ContentFrame.Navigate(typeof(SensorsPage));
                    break;
            }
        }
    }

    private bool _cleanedUp;

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_isExiting && App.Current.Settings.Data.MinimizeToTray)
        {
            args.Cancel = true;
            _appWindow.Hide();
            return;
        }

        if (!_cleanedUp)
        {
            args.Cancel = true;
            _ = ShutdownAndCloseAsync();
        }
    }

    public void EnsureTrayIconCreated()
    {
        TrayIcon.ForceCreate(enablesEfficiencyMode: false);
    }

    public void BringToFront()
    {
        _appWindow.Show();
        Activate();
    }

    private void ExitApp()
    {
        _isExiting = true;
        _ = ShutdownAndCloseAsync();
    }

    private async Task ShutdownAndCloseAsync()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _isExiting = true;

        App.Current.Webhook.RegistrationExpired -= OnRegistrationExpired;
        ClearDashboardCache();
        TrayIcon.Dispose();
        if (App.Current.SensorManager is { } sm)
        {
            await sm.DisposeAsync();
        }
        App.Current.Location?.StopTracking();
        if (App.Current.WebSocket is { } ws)
        {
            try { await ws.DisconnectAsync(); } catch { }
            ws.Dispose();
        }
        App.Current.TokenService?.Dispose();
        App.Current.HaApi?.Dispose();
        Close();
    }

    private AppWindow GetAppWindowForCurrentWindow()
    {
        var hWnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
        return AppWindow.GetFromWindowId(windowId);
    }
}
