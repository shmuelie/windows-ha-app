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
            // Update device registration metadata on startup
            if (app.Settings.IsRegistered)
            {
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

    public void NavigateToSetup()
    {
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

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_isExiting && App.Current.Settings.Data.MinimizeToTray)
        {
            args.Cancel = true;
            _appWindow.Hide();
        }
    }

    public void BringToFront()
    {
        _appWindow.Show();
        Activate();
    }

    private async void ExitApp()
    {
        _isExiting = true;
        TrayIcon.Dispose();
        App.Current.SensorManager?.StopPeriodicUpdates();
        App.Current.Location?.StopTracking();
        if (App.Current.WebSocket is { } ws)
        {
            try { await ws.DisconnectAsync(); } catch { }
        }
        Close();
    }

    private AppWindow GetAppWindowForCurrentWindow()
    {
        var hWnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hWnd);
        return AppWindow.GetFromWindowId(windowId);
    }
}
