using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Windowing;
using HAWindows.Helpers;
using HAWindows.Platform;
using HAWindows.Views;
using HAWindows.Services;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Windows.UI;
using WinRT.Interop;

namespace HAWindows;

public sealed partial class MainWindow : Window
{
    private readonly IntPtr _hWnd;
    private readonly AppWindow _appWindow;
    private readonly WindowTitleBarThemeHelper _titleBarTheme;
    private readonly TrayContextMenuHost _trayMenuHost = new();
    private readonly MenuFlyout _trayMenuFlyout;
    private GlobalHotkeyManager? _hotkeyManager;
    private ApplicationRestartManager? _restartManager;
    private bool _isExiting;
    private bool _pendingLaunchFullscreen;
    private DashboardPage? _cachedDashboard;
    private DateTimeOffset _lastDeactivatedUtc = DateTimeOffset.MinValue;
    public bool IsFullscreen => _appWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen;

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
    public ICommand ShowTrayContextMenuCommand { get; }
    public ICommand NavigateDashboardCommand { get; }
    public ICommand OpenAssistCommand { get; }
    public ICommand NavigateSensorsCommand { get; }
    public ICommand NavigateSettingsCommand { get; }
    public ICommand ExitCommand { get; }

    public MainWindow(bool startHidden = false)
    {
        ShowWindowCommand = new RelayCommand(BringToFront);
        ShowTrayContextMenuCommand = new RelayCommand(ShowTrayContextMenu);
        NavigateDashboardCommand = new RelayCommand(() => NavigateTo("dashboard"));
        OpenAssistCommand = new RelayCommand(() => OpenAssist());
        NavigateSensorsCommand = new RelayCommand(() => NavigateTo("sensors"));
        NavigateSettingsCommand = new RelayCommand(() => NavigateTo("settings"));
        ExitCommand = new RelayCommand(ExitApp);

        this.InitializeComponent();
        _trayMenuFlyout = CreateTrayMenuFlyout();

        Title = "HA Windows";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        var openSettingsAccelerator = new KeyboardAccelerator
        {
            Key = (Windows.System.VirtualKey)188, // VK_OEM_COMMA (',')
            Modifiers = Windows.System.VirtualKeyModifiers.Control,
        };
        openSettingsAccelerator.Invoked += OpenSettingsAccelerator_Invoked;
        RootGrid.KeyboardAccelerators.Add(openSettingsAccelerator);
        _hWnd = WindowNative.GetWindowHandle(this);
        var windowId = Microsoft.UI.Win32Interop.GetWindowIdFromWindow(_hWnd);
        _appWindow = AppWindow.GetFromWindowId(windowId);
        _titleBarTheme = new WindowTitleBarThemeHelper(_hWnd, _appWindow, RootGrid, DispatcherQueue);
        _appWindow.Closing += OnClosing;
        _appWindow.Changed += OnAppWindowChanged;

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "trayicon.ico");
        if (File.Exists(iconPath))
            _appWindow.SetIcon(iconPath);

        ApplyInitialWindowBounds(windowId);
        ApplyRequestedTheme(App.Current.Settings.Data.AppTheme);
        ApplyKeepScreenOn(App.Current.Settings.Data.KeepScreenOn || App.Current.KioskState.IsKioskActive);
        if (App.Current.Settings.Data.LaunchInFullscreen || App.Current.KioskState.LockFullscreen)
        {
            if (startHidden)
                _pendingLaunchFullscreen = true;
            else
                SetFullscreen(true);
        }
        this.Activated += MainWindow_Activated;

        App.Current.AppLock.LockStateChanged += OnAppLockStateChanged;
        ApplyAppLockOverlay(App.Current.AppLock.IsLocked);

        if (App.Current.KioskState.AllowTrayAndShellIntegration)
        {
            _hotkeyManager = new GlobalHotkeyManager(_hWnd, () => DispatcherQueue.TryEnqueue(() => OpenAssist()));
            RefreshAssistHotkey();
        }

        _restartManager = new ApplicationRestartManager(_hWnd, OnWindowsSessionEnding, App.Current.Logger);

        App.Current.QuickControls.ActionsChanged += OnQuickActionsChanged;
        RebuildTrayQuickActions();

        App.Current.WebSocket.ConnectionStateChanged += OnWebSocketConnectionStateChanged;
        App.Current.NotificationHistory.UnreadCountChanged += OnUnreadCountChanged;

        App.Current.Webhook.RegistrationExpired += OnRegistrationExpired;

        // Navigate to appropriate page
        var settings = App.Current.Settings;
        if (!settings.IsAuthenticated)
        {
            UpdateNavigationAvailability(false);
            ContentFrame.Navigate(typeof(SetupPage));
        }
        else
        {
            UpdateNavigationAvailability(true);
            ContentFrame.Navigate(typeof(DashboardPage));

            // Start background services
            _ = StartBackgroundServicesAsync();
        }
    }

    private bool _boundsDirty;

    private void ApplyInitialWindowBounds(Microsoft.UI.WindowId windowId)
    {
        var dpi = GetDpiForWindow(_hWnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;

        if (_appWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Round(420 * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(480 * scale);
        }

        var data = App.Current.Settings.Data;
        var workAreas = WindowBoundsHelper.GetMonitorWorkAreas();
        var restored = WindowBoundsHelper.ResolveRestoredBounds(
            data.WindowX,
            data.WindowY,
            data.WindowWidth,
            data.WindowHeight,
            workAreas);

        if (restored is { } rect)
        {
            _appWindow.MoveAndResize(new Windows.Graphics.RectInt32(rect.X, rect.Y, rect.Width, rect.Height));
            return;
        }

        var desiredW = (int)Math.Round(1200 * scale);
        var desiredH = (int)Math.Round(800 * scale);

        if (workAreas.Count > 0)
        {
            desiredW = Math.Min(desiredW, workAreas[0].Width);
            desiredH = Math.Min(desiredH, workAreas[0].Height);
        }
        else
        {
            var workArea = DisplayArea.GetFromWindowId(windowId, DisplayAreaFallback.Primary)?.WorkArea;
            if (workArea is { Width: > 0, Height: > 0 })
            {
                desiredW = Math.Min(desiredW, workArea.Value.Width);
                desiredH = Math.Min(desiredH, workArea.Value.Height);
            }
        }

        _appWindow.Resize(new Windows.Graphics.SizeInt32(desiredW, desiredH));
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (!args.DidPositionChange && !args.DidSizeChange)
            return;

        CaptureCurrentWindowBounds();
    }

    private void CaptureCurrentWindowBounds()
    {
        if (_appWindow.Presenter is OverlappedPresenter { State: not OverlappedPresenterState.Restored })
            return;

        var pos = _appWindow.Position;
        var size = _appWindow.Size;
        if (size.Width <= 0 || size.Height <= 0)
            return;

        var data = App.Current.Settings.Data;
        if (data.WindowX == pos.X &&
            data.WindowY == pos.Y &&
            data.WindowWidth == size.Width &&
            data.WindowHeight == size.Height)
        {
            return;
        }

        data.WindowX = pos.X;
        data.WindowY = pos.Y;
        data.WindowWidth = size.Width;
        data.WindowHeight = size.Height;
        _boundsDirty = true;
    }

    private async Task PersistWindowBoundsIfDirtyAsync()
    {
        CaptureCurrentWindowBounds();
        if (!_boundsDirty)
            return;

        _boundsDirty = false;
        try
        {
            await App.Current.Settings.SaveAsync();
        }
        catch { }
    }

    internal void ShowBackgroundError(string title, string message)
    {
        System.Diagnostics.Debug.WriteLine($"[{title}] {message}");
        DispatcherQueue.TryEnqueue(() =>
        {
            if (_cleanedUp) return;
            StatusBanner.Title = title;
            StatusBanner.Message = message;
            StatusBanner.Severity = InfoBarSeverity.Error;
            StatusBanner.IsOpen = true;
        });

        if (App.Current.Settings.Data.NotificationsEnabled)
        {
            App.Current.Notifications?.ShowSimpleNotification(title, message);
        }
    }

    private bool? _haIsDarkMode;

    public void ApplyHomeAssistantTheme(bool isDark)
    {
        _haIsDarkMode = isDark;
        if (string.Equals(App.Current.Settings.Data.AppTheme, "HomeAssistant", StringComparison.OrdinalIgnoreCase))
        {
            ApplyRequestedTheme("HomeAssistant");
        }
    }

    public ElementTheme GetEffectiveRequestedTheme() =>
        ResolveElementTheme(App.Current.Settings.Data.AppTheme);

    private ElementTheme ResolveElementTheme(string? theme) =>
        theme?.Trim().ToLowerInvariant() switch
        {
            "homeassistant" => _haIsDarkMode switch
            {
                true => ElementTheme.Dark,
                false => ElementTheme.Light,
                null => ElementTheme.Default,
            },
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

    public void ApplyRequestedTheme(string? theme)
    {
        var requested = ResolveElementTheme(theme);
        RootGrid.RequestedTheme = requested;
        TrayIcon.RequestedTheme = requested;
        _trayMenuHost.ApplyRequestedTheme(requested);
        ApplyTitleBarTheme();
        App.Current.SettingsWindow?.ApplyRequestedTheme(requested);
        App.Current.AssistWindow?.ApplyRequestedTheme(requested);
    }

    private MenuFlyout CreateTrayMenuFlyout()
    {
        // Built detached from MainWindow's XAML tree so its sole XamlRoot belongs to TrayContextMenuHost's window.
        var flyout = new MenuFlyout
        {
            ShouldConstrainToRootBounds = false,
        };
        flyout.Items.Add(CreateTrayMenuItem("Tray_Show/Text", "Show", "\uE8A7", ShowWindowCommand));
        flyout.Items.Add(CreateTrayMenuItem("Tray_Dashboard/Text", "Dashboard", "\uE80F", NavigateDashboardCommand));
        flyout.Items.Add(CreateTrayMenuItem("Tray_Assist/Text", "Assist", "\uE720", OpenAssistCommand));
        flyout.Items.Add(CreateTrayMenuItem("Tray_Sensors/Text", "Sensors", "\uE957", NavigateSensorsCommand));
        flyout.Items.Add(CreateTrayMenuItem("Tray_Settings/Text", "Settings", "\uE713", NavigateSettingsCommand));
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(CreateTrayMenuItem("Tray_Exit/Text", "Exit", "\uE7E8", ExitCommand));
        return flyout;
    }

    private static MenuFlyoutItem CreateTrayMenuItem(string resourceKey, string fallbackText, string glyph, ICommand command) =>
        new()
        {
            Text = ResourceStrings.Get(resourceKey, fallbackText),
            Icon = new FontIcon { Glyph = glyph },
            Command = command,
        };

    private void ShowTrayContextMenu()
    {
        if (_cleanedUp)
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_cleanedUp)
            {
                _trayMenuHost.Show(_trayMenuFlyout);
            }
        });
    }

    private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args)
    {
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme() => _titleBarTheme.Apply();

    private void UpdateNavigationAvailability(bool isAuthenticated)
    {
        if (!App.Current.KioskState.AllowTrayAndShellIntegration)
            return;

        _ = JumpListService.UpdateAsync(isAuthenticated);
    }

    private async Task StartBackgroundServicesAsync()
    {
        if (_cleanedUp)
            return;

        var result = await App.Current.Session.StartAuthenticatedSessionAsync(App.Current.Notifications);
        if (_cleanedUp)
            return;

        switch (result.Status)
        {
            case SessionStartStatus.RegistrationFailed:
                ShowBackgroundError(
                    ResourceStrings.Get("Error_RegistrationFailedTitle", "Device registration failed"),
                    ResourceStrings.Get("Error_RegistrationFailedMessage", "Could not register this PC with Home Assistant. Please sign in again."));
                DispatcherQueue.TryEnqueue(NavigateToSetup);
                break;

            case SessionStartStatus.Failed:
                ShowBackgroundError(
                    ResourceStrings.Get("Error_BackgroundServicesTitle", "Background services error"),
                    $"Failed to start background services: {result.ErrorMessage}");
                break;
        }
    }

    private async void OnRegistrationExpired()
    {
        var result = await App.Current.Session.HandleRegistrationExpiredAsync(App.Current.Notifications);
        if (result == null || result.Status == RegistrationRecoveryStatus.Recovered)
            return;

        ShowBackgroundError(
            ResourceStrings.Get("Error_RegistrationExpiredTitle", "Home Assistant registration expired"),
            ResourceStrings.Get("Error_RegistrationExpiredMessage", "This device registration was removed from Home Assistant and could not be restored. Please reconnect."));
        DispatcherQueue.TryEnqueue(NavigateToSetup);
    }

    public void NavigateToSetup()
    {
        App.Current.CloseSettingsWindow();
        ClearDashboardCache();
        UpdateNavigationAvailability(false);
        if (ContentFrame.CurrentSourcePageType != typeof(SetupPage))
        {
            ContentFrame.Navigate(typeof(SetupPage));
        }
    }

    public void NavigateToAddServer()
    {
        App.Current.CloseSettingsWindow();
        BringToFront();
        ContentFrame.Navigate(typeof(SetupPage), parameter: "add-server");
    }

    public async Task SwitchServerAsync(string serverId)
    {
        if (!await App.Current.Session.SwitchServerAsync(serverId))
            return;

        DispatcherQueue.TryEnqueue(() =>
        {
            ClearDashboardCache();
            NavigateToDashboard();
        });
    }

    public async Task RemoveServerAsync(string serverId)
    {
        var result = await App.Current.Session.RemoveServerAsync(serverId);
        if (!result.Removed || !result.WasActive)
            return;

        if (result.RemainsAuthenticated)
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                ClearDashboardCache();
                NavigateToDashboard();
            });
        }
        else
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                BringToFront();
                NavigateToSetup();
            });
        }
    }

    private void ShowDashboard()
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        UpdateNavigationAvailability(true);
        if (ContentFrame.CurrentSourcePageType != typeof(DashboardPage))
        {
            ContentFrame.Navigate(typeof(DashboardPage));
        }
    }

    public void NavigateToDashboard()
    {
        ShowDashboard();

        // Stop any existing background services before restarting
        App.Current.SensorManager?.StopPeriodicUpdates();
        _ = StartBackgroundServicesAsync();
    }

    public void NavigateToDashboardPath(string relativePath)
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        ShowDashboard();

        if (ContentFrame.Content is DashboardPage dashboard)
        {
            dashboard.NavigateToPath(relativePath);
        }
    }

    public Task<bool> ClearWebViewCacheAsync()
    {
        if (_cachedDashboard is not { } dashboard)
            return Task.FromResult(false);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await dashboard.ClearCacheAndReloadAsync();
                tcs.TrySetResult(true);
            }
            catch
            {
                tcs.TrySetResult(false);
            }
        });
        return tcs.Task;
    }

    public void NavigateToSensors()
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        App.Current.ShowSettingsWindow(openSensors: true);
    }

    public void NavigateToSettings()
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        App.Current.ShowSettingsWindow(openSensors: false);
    }

    public void OpenAssist(string? pipelineId = null, bool startListening = false)
    {
        if (!App.Current.Settings.IsAuthenticated) return;
        App.Current.ShowAssistWindow(pipelineId, startListening);
    }

    private readonly List<MenuFlyoutItemBase> _dynamicTrayQuickItems = new();

    private void OnQuickActionsChanged()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            RebuildTrayQuickActions();
            _ = JumpListService.UpdateAsync(App.Current.Settings.IsAuthenticated, App.Current.QuickControls.GetActions());
            _ = Widgets.WidgetComServer.PushActiveWidgetsUpdateAsync(App.Current.Settings, App.Current.QuickControls);
        });
    }

    private void RebuildTrayQuickActions()
    {
        foreach (var existing in _dynamicTrayQuickItems)
        {
            _trayMenuFlyout.Items.Remove(existing);
        }
        _dynamicTrayQuickItems.Clear();

        if (!App.Current.Settings.IsAuthenticated)
            return;

        var trayActions = App.Current.QuickControls.GetTrayActions();
        if (trayActions.Count == 0)
            return;

        // Insert right before the separator + Exit item at the end of _trayMenuFlyout
        int insertIndex = Math.Max(0, _trayMenuFlyout.Items.Count - 2);
        var sep = new MenuFlyoutSeparator();
        _trayMenuFlyout.Items.Insert(insertIndex++, sep);
        _dynamicTrayQuickItems.Add(sep);

        foreach (var action in trayActions.Take(10))
        {
            var actionId = action.Id;
            var item = new MenuFlyoutItem
            {
                Text = action.DisplayName,
                Icon = new FontIcon { Glyph = "\uE945" },
                Command = new RelayCommand(() => _ = App.Current.QuickControls.ExecuteByIdAsync(actionId)),
            };
            _trayMenuFlyout.Items.Insert(insertIndex++, item);
            _dynamicTrayQuickItems.Add(item);
        }
    }

    public bool RefreshAssistHotkey()
    {
        var data = App.Current.Settings.Data;
        return _hotkeyManager?.Register(data.AssistHotkeyEnabled, data.AssistHotkey) ?? false;
    }

    public async Task DisconnectAsync()
    {
        App.Current.CloseSettingsWindow();
        await App.Current.Session.DisconnectAsync();
        DispatcherQueue.TryEnqueue(() =>
        {
            BringToFront();
            NavigateToSetup();
        });
    }

    public void HandleProtocolUri(Uri? uri)
    {
        if (uri == null || !string.Equals(uri.Scheme, "hawindows", StringComparison.OrdinalIgnoreCase))
            return;

        if (!App.Current.Settings.IsAuthenticated)
        {
            BringToFront();
            NavigateToSetup();
            return;
        }

        var host = uri.Host.ToLowerInvariant();
        switch (host)
        {
            case "app-action":
                HandleAppActionUri(uri);
                break;
            case "action":
            {
                var actionId = uri.AbsolutePath.Trim('/');
                if (!string.IsNullOrWhiteSpace(actionId))
                    _ = App.Current.QuickControls.ExecuteByIdAsync(actionId);
                break;
            }
            case "assist":
                OpenAssist();
                break;
            case "sensors":
                NavigateToSensors();
                break;
            case "settings":
                NavigateToSettings();
                break;
            case "navigate":
                BringToFront();
                if (!string.IsNullOrEmpty(uri.AbsolutePath) && uri.AbsolutePath != "/")
                    NavigateToDashboardPath(uri.AbsolutePath + uri.Query);
                else
                    ShowDashboard();
                break;
            case "dashboard":
            default:
                BringToFront();
                ShowDashboard();
                break;
        }
    }

    private void HandleAppActionUri(Uri uri)
    {
        if (!AppActionService.CanInvoke(
            App.Current.Settings.IsAuthenticated,
            App.Current.AppLock.IsLocked,
            App.Current.KioskState.IsKioskActive))
        {
            App.Current.Logger.Warning("AppActions", "Blocked Windows App Action invocation (unauthenticated, locked, or kiosk mode).");
            return;
        }

        if (!AppActionService.TryParseUri(uri, out var parsed) || parsed == null)
            return;

        switch (parsed.Kind)
        {
            case AppActionKind.AskAssist:
                if (!string.IsNullOrWhiteSpace(parsed.Argument))
                {
                    var assistService = App.Current.Services.GetService(typeof(IAssistService)) as IAssistService;
                    if (assistService != null)
                        _ = assistService.SendTextAsync(parsed.Argument);
                }
                OpenAssist();
                break;

            case AppActionKind.RunQuickAction:
                var match = AppActionService.FindQuickAction(App.Current.QuickControls.GetActions(), parsed.Argument);
                if (match != null)
                    _ = App.Current.QuickControls.ExecuteByIdAsync(match.Id);
                break;

            case AppActionKind.OpenDashboard:
                BringToFront();
                ShowDashboard();
                break;
        }
    }

    public async Task HandleShareOperationAsync(Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation shareOperation)
    {
        try
        {
            shareOperation.ReportStarted();

            if (!App.Current.Settings.IsAuthenticated || App.Current.AppLock.IsLocked || App.Current.KioskState.IsKioskActive)
            {
                shareOperation.ReportError("Sign in and unlock HA Windows before sharing content to Home Assistant.");
                return;
            }

            var dataView = shareOperation.Data;
            string? title = dataView.Properties?.Title;
            string? description = dataView.Properties?.Description;
            string? text = null;
            Uri? webLink = null;
            var fileNames = new List<string>();

            if (dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.WebLink))
            {
                try { webLink = await dataView.GetWebLinkAsync(); } catch { }
            }
            if (dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text))
            {
                try { text = await dataView.GetTextAsync(); } catch { }
            }
            if (dataView.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.StorageItems))
            {
                try
                {
                    var items = await dataView.GetStorageItemsAsync();
                    foreach (var item in items)
                        fileNames.Add(item.Name);
                }
                catch { }
            }

            shareOperation.ReportDataRetrieved();

            var payload = ShareTargetService.Normalize(title, description, text, webLink, fileNames);
            if (!payload.HasContent)
            {
                shareOperation.ReportCompleted();
                return;
            }

            var serverUrls = App.Current.Settings.Data.Servers
                .SelectMany(s => new[] { s.ServerUrl, s.RemoteUiUrl })
                .Append(App.Current.Settings.Data.ServerUrl)
                .Append(App.Current.Settings.Data.RemoteUiUrl);

            bool isTrustedHaUrl = ShareTargetService.TryGetTrustedDashboardPath(payload, serverUrls, out var haPath);
            var preview = ShareTargetService.BuildAssistPrompt(payload);

            var dialog = new ContentDialog
            {
                Title = "Share to Home Assistant",
                Content = string.IsNullOrWhiteSpace(preview) ? "Send shared item to Home Assistant?" : preview,
                PrimaryButtonText = isTrustedHaUrl ? "Open in Dashboard" : "Fire HA Event",
                SecondaryButtonText = "Send to Assist",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                XamlRoot = RootGrid.XamlRoot,
            };

            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.Primary)
            {
                if (isTrustedHaUrl && !string.IsNullOrWhiteSpace(haPath))
                {
                    NavigateToDashboardPath(haPath);
                }
                else
                {
                    await ShareTargetService.FireShareEventAsync(App.Current.Webhook, payload);
                }
            }
            else if (choice == ContentDialogResult.Secondary)
            {
                var prompt = ShareTargetService.BuildAssistPrompt(payload);
                if (!string.IsNullOrWhiteSpace(prompt))
                {
                    var assistService = App.Current.Services.GetService(typeof(IAssistService)) as IAssistService;
                    if (assistService != null)
                        _ = assistService.SendTextAsync(prompt);
                    OpenAssist();
                }
            }

            shareOperation.ReportCompleted();
        }
        catch (Exception ex)
        {
            App.Current.Logger.Error("ShareTarget", "Failed to handle Windows Share Target operation", ex);
            try { shareOperation.ReportError("Unable to share content to Home Assistant."); } catch { }
        }
    }

    private void NavigateTo(string tag)
    {
        if (!App.Current.Settings.IsAuthenticated)
        {
            BringToFront();
            NavigateToSetup();
            return;
        }

        switch (tag)
        {
            case "dashboard":
                BringToFront();
                ShowDashboard();
                break;
            case "sensors":
                NavigateToSensors();
                break;
            case "settings":
                NavigateToSettings();
                break;
        }
    }

    private void ReloadAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (ContentFrame.Content is DashboardPage dashboard)
        {
            dashboard.ReloadDashboard();
            args.Handled = true;
        }
    }

    private void OpenSettingsAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (App.Current.Settings.IsAuthenticated)
        {
            NavigateToSettings();
            args.Handled = true;
        }
    }

    private void FullscreenAccelerator_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        if (App.Current.KioskState.LockFullscreen)
        {
            args.Handled = true;
            return;
        }
        ToggleFullscreen();
        args.Handled = true;
    }

    public void ToggleFullscreen()
    {
        if (App.Current.KioskState.LockFullscreen && IsFullscreen)
            return;
        SetFullscreen(!IsFullscreen);
    }

    public void SetFullscreen(bool enabled)
    {
        if (!enabled && App.Current.KioskState.LockFullscreen)
            return;

        try
        {
            _appWindow.SetPresenter(enabled ? AppWindowPresenterKind.FullScreen : AppWindowPresenterKind.Overlapped);
            AppTitleBar.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        }
        catch { }
    }

    public void ApplyKioskMode()
    {
        var kiosk = App.Current.KioskState;
        if (kiosk.LockFullscreen)
            SetFullscreen(true);
        ApplyKeepScreenOn(App.Current.Settings.Data.KeepScreenOn || kiosk.IsKioskActive);
        _cachedDashboard?.ApplyKioskWebViewLockdown(kiosk.IsKioskActive);
        UpdateRestartRegistration(isHiddenToTray: false);
    }

    public void ApplyKeepScreenOn(bool enabled)
    {
        try
        {
            if (enabled)
                SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED);
            else
                SetThreadExecutionState(ES_CONTINUOUS);
        }
        catch { }
    }

    public void ApplyDashboardZoom(int percent)
    {
        DispatcherQueue.TryEnqueue(() => _cachedDashboard?.ApplyZoomPercent(percent));
    }

    private bool _wsHasConnectedOnce;

    private void OnWebSocketConnectionStateChanged(bool isConnected)
    {
        if (isConnected) _wsHasConnectedOnce = true;
        DispatcherQueue.TryEnqueue(RefreshTaskbarBadge);
    }

    private void OnUnreadCountChanged(int unreadCount)
    {
        DispatcherQueue.TryEnqueue(RefreshTaskbarBadge);
    }

    public void RefreshTaskbarBadge()
    {
        if (_cleanedUp || !App.Current.KioskState.AllowTrayAndShellIntegration) return;
        var app = App.Current;
        var isConnected = app.WebSocket.IsConnected || !_wsHasConnectedOnce;
        var snapshot = TaskbarBadgeResolver.Resolve(
            enabled: app.Settings.Data.TaskbarBadgeEnabled,
            isAuthenticated: app.Settings.IsAuthenticated,
            isConnected: isConnected,
            unreadCount: app.NotificationHistory.UnreadCount);

        TaskbarBadgeService.Apply(snapshot);
        try { TrayIcon.ToolTipText = snapshot.TooltipText; } catch { }
    }

    private void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            _lastDeactivatedUtc = DateTimeOffset.UtcNow;
            App.Current.AppLock.NotifyUserActivity();
            return;
        }

        App.Current.NotificationHistory.MarkAllRead();
        RefreshTaskbarBadge();

        if (App.Current.AppLock.EvaluateInactivityLock() || App.Current.AppLock.IsLocked)
        {
            ApplyAppLockOverlay(true);
        }
        else
        {
            App.Current.AppLock.NotifyUserActivity();
        }

        if (App.Current.Settings.Data.AutoRefreshOnResume &&
            _lastDeactivatedUtc != DateTimeOffset.MinValue &&
            DateTimeOffset.UtcNow - _lastDeactivatedUtc >= TimeSpan.FromMinutes(15))
        {
            _lastDeactivatedUtc = DateTimeOffset.MinValue;
            _cachedDashboard?.ReloadDashboard();
            App.Current.SensorManager.NotifyExternalEvent("WindowResume");
        }
    }

    private void OnAppLockStateChanged(bool locked)
    {
        DispatcherQueue.TryEnqueue(() => ApplyAppLockOverlay(locked));
    }

    private void ApplyAppLockOverlay(bool locked)
    {
        AppLockOverlay.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        ContentFrame.Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        if (locked)
        {
            AppLockStatusText.Text = "Verify your identity with Windows Hello to view Home Assistant.";
        }
    }

    private async void UnlockAppButton_Click(object sender, RoutedEventArgs e)
    {
        UnlockAppButton.IsEnabled = false;
        try
        {
            var unlocked = await App.Current.AppLock.UnlockAsync("Unlock HA Windows");
            if (!unlocked)
            {
                AppLockStatusText.Text = "Verification was cancelled or failed. Try again.";
            }
        }
        finally
        {
            UnlockAppButton.IsEnabled = true;
        }
    }

    private const uint ES_CONTINUOUS = 0x80000000;
    private const uint ES_DISPLAY_REQUIRED = 0x00000002;
    private const uint ES_SYSTEM_REQUIRED = 0x00000001;

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint esFlags);

    private bool _cleanedUp;

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // In kiosk or shell-less mode, never hide the window to a missing tray.
        if (App.Current.KioskState.IsKioskActive || !App.Current.KioskState.AllowTrayAndShellIntegration)
        {
            if (!_isExiting)
            {
                args.Cancel = true;
                return;
            }
        }
        else if (!_isExiting && App.Current.Settings.Data.MinimizeToTray)
        {
            args.Cancel = true;
            _ = PersistWindowBoundsIfDirtyAsync();
            App.Current.AppLock.OnWindowHiddenOrMinimized();
            _appWindow.Hide();
            UpdateRestartRegistration(isHiddenToTray: true);
            return;
        }

        if (!_cleanedUp)
        {
            args.Cancel = true;
            _restartManager?.Unregister();
            _ = ShutdownAndCloseAsync();
        }
    }

    public void UpdateRestartRegistration(bool isHiddenToTray)
    {
        _restartManager?.Register(isHiddenToTray, isKioskMode: App.Current.KioskState.IsKioskActive);
    }

    private void OnWindowsSessionEnding()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _isExiting = true;
        App.Current.Logger.Info("MainWindow", "Windows session ending (WM_ENDSESSION); flushing state.");
        try
        {
            Task.Run(PersistWindowBoundsIfDirtyAsync).Wait(TimeSpan.FromSeconds(2));
        }
        catch { }

        App.Current.Session.ShutdownSynchronousBestEffort();
        try { _trayMenuHost.Dispose(); } catch { }
        try { TrayIcon.Dispose(); } catch { }
    }

    public void EnsureTrayIconCreated()
    {
        Bindings.Initialize();
        TrayIcon.ForceCreate(enablesEfficiencyMode: false);
    }

    public void HideToTray()
    {
        EnsureTrayIconCreated();
        try { _appWindow.Hide(); } catch { }
        UpdateRestartRegistration(isHiddenToTray: true);
    }

    public void ShowInitialWindow()
    {
        if (_pendingLaunchFullscreen)
        {
            _pendingLaunchFullscreen = false;
            SetFullscreen(true);
        }
        Activate();
        UpdateRestartRegistration(isHiddenToTray: false);
    }

    public void BringToFront()
    {
        if (_pendingLaunchFullscreen)
        {
            _pendingLaunchFullscreen = false;
            SetFullscreen(true);
        }
        _appWindow.Show();
        if (_appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
        _ = SetForegroundWindow(_hWnd);
        UpdateRestartRegistration(isHiddenToTray: false);
    }

    private void ExitApp()
    {
        _isExiting = true;
        _restartManager?.Unregister();
        _ = ShutdownAndCloseAsync();
    }

    private async Task ShutdownAndCloseAsync()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _isExiting = true;

        _appWindow.Changed -= OnAppWindowChanged;
        await PersistWindowBoundsIfDirtyAsync();

        App.Current.CloseSettingsWindow();
        App.Current.CloseAssistWindow();
        App.Current.QuickControls.ActionsChanged -= OnQuickActionsChanged;
        App.Current.WebSocket.ConnectionStateChanged -= OnWebSocketConnectionStateChanged;
        App.Current.NotificationHistory.UnreadCountChanged -= OnUnreadCountChanged;
        TaskbarBadgeService.Clear();
        _hotkeyManager?.Dispose();
        _hotkeyManager = null;
        _restartManager?.Dispose();
        _restartManager = null;
        _titleBarTheme.Dispose();
        App.Current.Webhook.RegistrationExpired -= OnRegistrationExpired;
        ClearDashboardCache();
        _trayMenuHost.Dispose();
        TrayIcon.Dispose();
        await App.Current.Session.ShutdownAsync();
        App.Current.WebSocket?.Dispose();
        App.Current.TokenService?.Dispose();
        App.Current.HaApi?.Dispose();
        Close();
    }

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hwnd);
}
