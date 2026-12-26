using System.Runtime.InteropServices;
using HAWindows.Platform;
using HAWindows.Views;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;
using WinRT.Interop;

namespace HAWindows;

public sealed partial class SettingsWindow : Window
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    private readonly IntPtr _hWnd;
    private readonly AppWindow _appWindow;

    public SettingsWindow()
    {
        this.InitializeComponent();

        Title = ResourceStrings.Get("SettingsWindow_Title", "Companion App Settings — HA Windows");
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(SettingsTitleBar);

        _hWnd = WindowNative.GetWindowHandle(this);
        var windowId = Win32Interop.GetWindowIdFromWindow(_hWnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "trayicon.ico");
        if (File.Exists(iconPath))
            _appWindow.SetIcon(iconPath);

        ApplyInitialBounds(windowId);
        App.Current.AppLock.LockStateChanged += OnAppLockStateChanged;
        ApplyAppLockOverlay(App.Current.AppLock.IsLocked);
        this.Closed += OnClosed;
    }

    private void ApplyInitialBounds(Microsoft.UI.WindowId windowId)
    {
        var dpi = GetDpiForWindow(_hWnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(420 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(480 * scale);
        }

        var desiredW = (int)Math.Round(920 * scale);
        var desiredH = (int)Math.Round(760 * scale);

        var workArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary)?.WorkArea;
        if (workArea is { Width: > 0, Height: > 0 })
        {
            desiredW = Math.Min(desiredW, workArea.Value.Width);
            desiredH = Math.Min(desiredH, workArea.Value.Height);
        }

        _appWindow.Resize(new Windows.Graphics.SizeInt32(desiredW, desiredH));
    }

    public void ShowSettings()
    {
        if (SettingsFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            SettingsFrame.Navigate(typeof(SettingsPage));
        }
        SettingsFrame.BackStack.Clear();
        UpdateTitleBarNavigation();
    }

    public void ShowSensors()
    {
        if (SettingsFrame.CurrentSourcePageType == typeof(SensorsPage))
        {
            UpdateTitleBarNavigation();
            return;
        }

        if (SettingsFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            SettingsFrame.Navigate(typeof(SettingsPage));
            SettingsFrame.BackStack.Clear();
        }

        SettingsFrame.Navigate(typeof(SensorsPage));
        UpdateTitleBarNavigation();
    }

    public void ShowSensorDetail(string uniqueId)
    {
        if (SettingsFrame.CurrentSourcePageType != typeof(SensorsPage))
        {
            ShowSensors();
        }

        SettingsFrame.Navigate(typeof(SensorDetailPage), uniqueId);
        UpdateTitleBarNavigation();
    }

    public void ShowTroubleshooting()
    {
        if (SettingsFrame.CurrentSourcePageType == typeof(TroubleshootingPage))
        {
            UpdateTitleBarNavigation();
            return;
        }

        if (SettingsFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            SettingsFrame.Navigate(typeof(SettingsPage));
            SettingsFrame.BackStack.Clear();
        }

        SettingsFrame.Navigate(typeof(TroubleshootingPage));
        UpdateTitleBarNavigation();
    }

    public void ShowNotificationHistory()
    {
        if (SettingsFrame.CurrentSourcePageType == typeof(NotificationHistoryPage))
        {
            UpdateTitleBarNavigation();
            return;
        }

        if (SettingsFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            SettingsFrame.Navigate(typeof(SettingsPage));
            SettingsFrame.BackStack.Clear();
        }

        SettingsFrame.Navigate(typeof(NotificationHistoryPage));
        UpdateTitleBarNavigation();
    }

    public void ShowQuickControls()
    {
        if (SettingsFrame.CurrentSourcePageType == typeof(QuickControlsPage))
        {
            UpdateTitleBarNavigation();
            return;
        }

        if (SettingsFrame.CurrentSourcePageType != typeof(SettingsPage))
        {
            SettingsFrame.Navigate(typeof(SettingsPage));
            SettingsFrame.BackStack.Clear();
        }

        SettingsFrame.Navigate(typeof(QuickControlsPage));
        UpdateTitleBarNavigation();
    }

    public void NavigateBack()
    {
        if (SettingsFrame.CanGoBack)
        {
            SettingsFrame.GoBack();
            UpdateTitleBarNavigation();
        }
    }

    public void BringToFront()
    {
        _appWindow.Show();
        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
        _ = SetForegroundWindow(_hWnd);
    }

    public void ApplyRequestedTheme(ElementTheme requested)
    {
        RootGrid.RequestedTheme = requested;
        ApplyTitleBarTheme();
    }

    private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args)
    {
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        bool isDark = RootGrid.ActualTheme == ElementTheme.Dark;
        int useDark = isDark ? 1 : 0;
        _ = DwmSetWindowAttribute(_hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int));

        if (!AppWindowTitleBar.IsCustomizationSupported())
            return;

        var titleBar = _appWindow.TitleBar;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (isDark)
        {
            titleBar.ButtonForegroundColor = Colors.White;
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedForegroundColor = Colors.White;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x19, 0xFF, 0xFF, 0xFF);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF);
        }
        else
        {
            titleBar.ButtonForegroundColor = Colors.Black;
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonPressedForegroundColor = Colors.Black;
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(0x99, 0x00, 0x00, 0x00);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(0x14, 0x00, 0x00, 0x00);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(0x22, 0x00, 0x00, 0x00);
        }
    }

    private void SettingsFrame_Navigated(object sender, NavigationEventArgs e)
    {
        UpdateTitleBarNavigation();
    }

    private void UpdateTitleBarNavigation()
    {
        SettingsTitleBar.IsBackButtonVisible = SettingsFrame.CanGoBack;
        SettingsTitleBar.Subtitle = SettingsFrame.CurrentSourcePageType == typeof(SensorDetailPage)
            ? ResourceStrings.Get("SensorDetail_TitleText", "Sensor Details")
            : SettingsFrame.CurrentSourcePageType == typeof(SensorsPage)
                ? ResourceStrings.Get("Sensors_BreadcrumbSensors", "Sensors")
                : SettingsFrame.CurrentSourcePageType == typeof(TroubleshootingPage)
                    ? ResourceStrings.Get("Troubleshooting_TitleText", "Troubleshooting")
                    : SettingsFrame.CurrentSourcePageType == typeof(NotificationHistoryPage)
                        ? "Notification History"
                        : SettingsFrame.CurrentSourcePageType == typeof(QuickControlsPage)
                            ? "Quick Controls & Widgets"
                            : ResourceStrings.Get("Sensors_BreadcrumbSettings", "Companion App Settings");
    }

    private void SettingsTitleBar_BackRequested(TitleBar sender, object args)
    {
        NavigateBack();
    }

    private void BackAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (SettingsFrame.CanGoBack)
        {
            NavigateBack();
            args.Handled = true;
        }
    }

    private void EscapeAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (!SettingsFrame.CanGoBack) return;

        var focused = FocusManager.GetFocusedElement(Content.XamlRoot);
        if (focused is TextBox or AutoSuggestBox or NumberBox or ComboBox)
            return;

        NavigateBack();
        args.Handled = true;
    }

    private void OnAppLockStateChanged(bool locked)
    {
        DispatcherQueue.TryEnqueue(() => ApplyAppLockOverlay(locked));
    }

    private void ApplyAppLockOverlay(bool locked)
    {
        SettingsLockOverlay.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        SettingsFrame.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void UnlockSettingsButton_Click(object sender, RoutedEventArgs e)
    {
        UnlockSettingsButton.IsEnabled = false;
        try
        {
            await App.Current.AppLock.UnlockAsync("Unlock HA Windows Settings");
        }
        finally
        {
            UnlockSettingsButton.IsEnabled = true;
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        this.Closed -= OnClosed;
        App.Current.AppLock.LockStateChanged -= OnAppLockStateChanged;
        App.Current.OnSettingsWindowClosed(this);
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
