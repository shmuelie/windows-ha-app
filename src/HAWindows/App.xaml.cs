using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using HAWindows.DependencyInjection;
using HAWindows.Helpers;
using HAWindows.Platform;
using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.Windows.AppLifecycle;

namespace HAWindows;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;
    public MainWindow? MainWindow { get; private set; }
    public SettingsWindow? SettingsWindow { get; private set; }
    public AssistWindow? AssistWindow { get; private set; }
    public IServiceProvider Services { get; private set; } = null!;
    public AppSessionCoordinator Session { get; private set; } = null!;

    private readonly AppInstance? _mainInstance;
    private readonly bool _startMinimized;
    private readonly bool _kioskFlag;

    public KioskEnvironmentState KioskState { get; private set; } = KioskEnvironmentState.NormalDesktop;

    // Convenience accessors backed by DI container
    public IAppStoragePaths StoragePaths => Services.GetRequiredService<IAppStoragePaths>();
    public SettingsService Settings => Session.Settings;
    public NotificationHistoryService NotificationHistory => Session.NotificationHistory;
    public AppLogger Logger => AppLogger.Shared;
    public AppLockService AppLock => Session.AppLock;
    public TokenService TokenService => Session.TokenService;
    public HaApiService HaApi => Services.GetRequiredService<HaApiService>();
    public WebhookService Webhook => Session.Webhook;
    public RegistrationService Registration => Session.Registration;
    public SensorManager SensorManager => Session.SensorManager;
    public WebSocketService WebSocket => Session.WebSocket;
    public NotificationService Notifications { get; private set; } = null!;
    public LocationService Location => Session.Location;
    public QuickControlsService QuickControls => Services.GetRequiredService<QuickControlsService>();
    public DynamicLightingService DynamicLighting => Session.DynamicLighting;
    public IMediaSessionController MediaSessionController => Services.GetRequiredService<IMediaSessionController>();
    public IMediaPlaybackService MediaPlayback => Services.GetRequiredService<IMediaPlaybackService>();

    public App() : this(null, false, false)
    {
    }

    public App(AppInstance? mainInstance, bool startMinimized, bool kioskFlag = false)
    {
        AppLogger.ConfigureShared(new AppLogger(DesktopAppStoragePaths.Default));
        _mainInstance = mainInstance;
        _startMinimized = startMinimized;
        _kioskFlag = kioskFlag;
        this.InitializeComponent();
        this.UnhandledException += OnUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash("App.UnhandledException", e.Exception);
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        LogCrash("TaskScheduler.UnobservedTaskException", e.Exception);
    }

    private static void LogCrash(string source, Exception? ex)
    {
        if (ex == null) return;
        AppLogger.Shared.Error(source, "Unhandled exception", ex);
        try
        {
            var crashPath = DesktopAppStoragePaths.Default.CrashLogFilePath;
            var dir = Path.GetDirectoryName(crashPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.AppendAllText(
                crashPath,
                $"[{DateTimeOffset.UtcNow:o}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }

    private readonly object _activationLock = new();
    private bool _windowReady;
    private Uri? _pendingProtocolUri;
    private Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation? _pendingShareOperation;
    private bool _pendingBringToFront;
    private bool _pendingStartupTaskActivation;
    private bool _pendingRestartedLaunch;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Program.cs claims single-instance ownership before XAML init; fallback if launched directly
        var mainInstance = _mainInstance ?? AppInstance.FindOrRegisterForKey(LaunchArguments.SingleInstanceKey);
        if (!mainInstance.IsCurrent)
        {
            var redirectArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            await mainInstance.RedirectActivationToAsync(redirectArgs);
            Environment.Exit(0);
            return;
        }

        // Register AppNotificationManager BEFORE GetActivatedEventArgs and Activated hook on the primary instance
        Notifications = new NotificationService();
        mainInstance.Activated += OnAppInstanceActivated;
        var activationArgs = AppInstance.GetCurrent().GetActivatedEventArgs();

        // Build explicit AOT-safe DI container using shared extensions
        var services = new ServiceCollection();
        services.AddHAWindowsDesktopPlatform();
        services.AddHAWindowsCoreSensors();
        services.AddHAWindowsDesktopSensors();
        services.AddSingleton<IAppInfoProvider, MsixAppInfoProvider>();
        services.AddSingleton(Notifications);
        services.AddSingleton<INotificationHandler>(Notifications);
        services.AddSingleton<IAppNotificationService>(Notifications);
        services.AddHAWindowsCore();
        services.AddSingleton<IUiDispatcher, WinUiDispatcher>();
        services.AddSingleton<IDialogService, WinUiDialogService>();
        services.AddSingleton<IStartupTaskService, MsixStartupTaskService>();
        services.AddSingleton<INavigationService, MainWindowNavigationService>();
        services.AddSingleton<IThemeService, WinUiThemeService>();
        services.AddSingleton<ITroubleshootingPlatformService, WinUiTroubleshootingPlatformService>();
        services.AddHAWindowsViewModels();

        Services = services.BuildServiceProvider();
        Session = Services.GetRequiredService<AppSessionCoordinator>();

        // Load settings, notification history, secret redaction, app lock, and dynamic lighting
        await Session.InitializeAsync();

        KioskState = KioskModeResolver.Resolve(
            cliFlag: _kioskFlag,
            settingEnabled: Settings.Data.KioskLockdownEnabled,
            detector: Services.GetRequiredService<IKioskEnvironmentDetector>());
        if (KioskState.IsKioskActive)
        {
            Logger.Info("App", $"Kiosk mode active (cli={KioskState.IsCliFlagSet}, setting={KioskState.IsSettingEnabled}, shellAbsent={KioskState.IsShellAbsent}, assignedAccess={KioskState.IsAssignedAccessDetected}).");
        }

        var initialProtocolUri = TryExtractNavigationUri(activationArgs);
        if (initialProtocolUri == null &&
            LaunchArguments.TryParseNavigationUri(Environment.GetCommandLineArgs().Skip(1), out var cliNavUri))
        {
            initialProtocolUri = cliNavUri;
        }

        var initialShareOperation = TryExtractShareOperation(activationArgs);
        var isStartupTaskActivation = activationArgs.Kind == ExtendedActivationKind.StartupTask;
        var launchArgString = TryGetLaunchArgumentsString(activationArgs) ?? args.Arguments;
        var hasMinimizedFlag = _startMinimized || LaunchArguments.HasMinimizedFlagInCommandLine(launchArgString);
        var isRestartedLaunch = LaunchArguments.HasRestartedFlag(Environment.GetCommandLineArgs().Skip(1)) ||
                                LaunchArguments.HasRestartedFlagInCommandLine(launchArgString);

        if (isStartupTaskActivation)
        {
            Logger.Info("App", "HA Windows launched via Windows StartupTask.");
        }
        if (isRestartedLaunch)
        {
            Logger.Info("App", "HA Windows relaunched automatically by Windows Restart Manager.");
        }

        // Snapshot whether we expect to start hidden so MainWindow can defer FullScreen presentation
        var initialStartHidden = StartupActivationPolicy.ShouldStartHiddenInTray(
            isKioskActive: KioskState.IsKioskActive,
            hasShareOperation: initialShareOperation != null,
            isAuthenticated: Settings.IsAuthenticated,
            startMinimizedSetting: Settings.Data.StartMinimized,
            hasMinimizedFlag: hasMinimizedFlag,
            isStartupTaskActivation: isStartupTaskActivation,
            hasForegroundNavigationUri: initialProtocolUri != null && !IsSettingsWindowUri(initialProtocolUri),
            targetsSettingsOnly: !KioskState.GateSettingsAndAdminActions && IsSettingsWindowUri(initialProtocolUri),
            pendingBringToFront: false);

        MainWindow = new MainWindow(startHidden: initialStartHidden);

        Uri? pendingProtocolUri;
        Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation? pendingShareOp;
        bool pendingBringToFront;
        bool pendingStartupTaskActivation;
        bool pendingRestartedLaunch;
        lock (_activationLock)
        {
            _windowReady = true;
            pendingProtocolUri = _pendingProtocolUri;
            _pendingProtocolUri = null;
            pendingShareOp = _pendingShareOperation;
            _pendingShareOperation = null;
            pendingBringToFront = _pendingBringToFront;
            _pendingBringToFront = false;
            pendingStartupTaskActivation = _pendingStartupTaskActivation;
            _pendingStartupTaskActivation = false;
            pendingRestartedLaunch = _pendingRestartedLaunch;
            _pendingRestartedLaunch = false;
        }

        if (!pendingBringToFront && (pendingStartupTaskActivation || pendingRestartedLaunch))
        {
            var suppressPending = StartupActivationPolicy.ShouldSuppressRedirectedBringToFront(
                isStartupTaskActivation: pendingStartupTaskActivation,
                hasMinimizedFlag: false,
                hasRestartedFlag: pendingRestartedLaunch,
                isAuthenticated: Settings.IsAuthenticated,
                startMinimizedSetting: Settings.Data.StartMinimized,
                isKioskActive: KioskState.IsKioskActive);
            if (!suppressPending)
            {
                pendingBringToFront = true;
            }
            else
            {
                Logger.Info("App", "Suppressed redirected StartupTask/Restart Manager activation while starting minimized.");
            }
        }

        var hasShareOperation = initialShareOperation != null || pendingShareOp != null;
        var targetsSettingsOnly = !KioskState.GateSettingsAndAdminActions &&
                                  !hasShareOperation &&
                                  (IsSettingsWindowUri(initialProtocolUri) ||
                                   (initialProtocolUri == null && IsSettingsWindowUri(pendingProtocolUri)));
        var hasForegroundNavigationUri = !targetsSettingsOnly && (initialProtocolUri != null || pendingProtocolUri != null);
        var startHiddenInTray = StartupActivationPolicy.ShouldStartHiddenInTray(
            isKioskActive: KioskState.IsKioskActive,
            hasShareOperation: hasShareOperation,
            isAuthenticated: Settings.IsAuthenticated,
            startMinimizedSetting: Settings.Data.StartMinimized,
            hasMinimizedFlag: hasMinimizedFlag,
            isStartupTaskActivation: isStartupTaskActivation,
            hasForegroundNavigationUri: hasForegroundNavigationUri,
            targetsSettingsOnly: targetsSettingsOnly,
            pendingBringToFront: pendingBringToFront);
        if (startHiddenInTray)
        {
            MainWindow.HideToTray();
        }
        else
        {
            MainWindow.ShowInitialWindow();
        }

        if (initialProtocolUri != null)
        {
            MainWindow.HandleProtocolUri(initialProtocolUri);
        }

        if (pendingProtocolUri != null)
        {
            MainWindow.HandleProtocolUri(pendingProtocolUri);
        }

        if (initialShareOperation != null)
        {
            _ = MainWindow.HandleShareOperationAsync(initialShareOperation);
        }
        else if (pendingShareOp != null)
        {
            _ = MainWindow.HandleShareOperationAsync(pendingShareOp);
        }

        if (activationArgs.Kind == ExtendedActivationKind.ToastNotification &&
            activationArgs.Data is Windows.ApplicationModel.Activation.IToastNotificationActivatedEventArgs initialToastArgs)
        {
            Notifications.HandleToastActivatedArgs(
                initialToastArgs.Argument,
                NotificationService.ExtractUserInput(initialToastArgs.UserInput));
        }

        Notifications.FlushPendingNavigation();
    }

    public void RegisterCurrentSecretsForRedaction() =>
        Session.RegisterCurrentSecretsForRedaction();

    public void RefreshKioskState()
    {
        KioskState = KioskModeResolver.Resolve(
            cliFlag: _kioskFlag,
            settingEnabled: Settings.Data.KioskLockdownEnabled,
            detector: Services.GetRequiredService<IKioskEnvironmentDetector>());
        MainWindow?.ApplyKioskMode();
    }

    public async void ShowSettingsWindow(bool openSensors = false, bool openTroubleshooting = false)
    {
        if (!Settings.IsAuthenticated)
        {
            MainWindow?.BringToFront();
            MainWindow?.NavigateToSetup();
            return;
        }

        if (KioskState.GateSettingsAndAdminActions)
        {
            if (await AppLock.CheckAvailabilityAsync() != AppLockAvailability.Available)
            {
                Logger.Warning("Kiosk", "Blocked Settings access in kiosk lockdown (Windows Hello unavailable).");
                return;
            }

            if (!await AppLock.RequestVerificationForSettingChangeAsync("Authenticate to open HA Windows Settings"))
            {
                Logger.Warning("Kiosk", "Blocked Settings access in kiosk lockdown (authentication cancelled).");
                return;
            }
        }

        if (SettingsWindow == null)
        {
            SettingsWindow = new SettingsWindow();
            if (MainWindow != null)
            {
                SettingsWindow.ApplyRequestedTheme(MainWindow.GetEffectiveRequestedTheme());
            }
        }

        if (openTroubleshooting)
        {
            SettingsWindow.ShowTroubleshooting();
        }
        else if (openSensors)
        {
            SettingsWindow.ShowSensors();
        }
        else
        {
            SettingsWindow.ShowSettings();
        }

        SettingsWindow.BringToFront();
    }

    public void CloseSettingsWindow()
    {
        var window = SettingsWindow;
        SettingsWindow = null;
        if (window != null)
        {
            try { window.Close(); } catch { }
        }
    }

    internal void OnSettingsWindowClosed(SettingsWindow window)
    {
        if (ReferenceEquals(SettingsWindow, window))
        {
            SettingsWindow = null;
        }
    }

    public void ShowAssistWindow(string? pipelineId = null, bool startListening = false)
    {
        if (KioskState.GateSettingsAndAdminActions)
        {
            Logger.Debug("Kiosk", "Suppressed secondary AssistWindow in kiosk mode.");
            return;
        }

        if (!Settings.IsAuthenticated)
        {
            MainWindow?.BringToFront();
            MainWindow?.NavigateToSetup();
            return;
        }

        if (AssistWindow == null)
        {
            AssistWindow = new AssistWindow();
            if (MainWindow != null)
            {
                AssistWindow.ApplyRequestedTheme(MainWindow.GetEffectiveRequestedTheme());
            }
        }

        _ = AssistWindow.PrepareAsync(pipelineId, startListening);
    }

    public void CloseAssistWindow()
    {
        var window = AssistWindow;
        AssistWindow = null;
        if (window != null)
        {
            try { window.Close(); } catch { }
        }
    }

    internal void OnAssistWindowClosed(AssistWindow window)
    {
        if (ReferenceEquals(AssistWindow, window))
        {
            AssistWindow = null;
        }
    }

    private static bool IsSettingsWindowUri(Uri? uri) =>
        uri != null &&
        string.Equals(uri.Scheme, "hawindows", StringComparison.OrdinalIgnoreCase) &&
        uri.Host.ToLowerInvariant() is "settings" or "sensors";

    private void OnAppInstanceActivated(object? sender, Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        if (args.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification &&
            args.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs notifArgs)
        {
            Notifications?.HandleActivatedArgs(notifArgs);
            return;
        }

        if (args.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.ToastNotification &&
            args.Data is Windows.ApplicationModel.Activation.IToastNotificationActivatedEventArgs toastArgs)
        {
            Notifications?.HandleToastActivatedArgs(
                toastArgs.Argument,
                NotificationService.ExtractUserInput(toastArgs.UserInput));
            return;
        }

        var shareOp = TryExtractShareOperation(args);
        if (shareOp != null)
        {
            MainWindow? shareWindow;
            lock (_activationLock)
            {
                if (!_windowReady || MainWindow == null)
                {
                    _pendingShareOperation = shareOp;
                    _pendingBringToFront = true;
                    return;
                }
                shareWindow = MainWindow;
            }

            shareWindow.DispatcherQueue.TryEnqueue(() =>
            {
                shareWindow.BringToFront();
                _ = shareWindow.HandleShareOperationAsync(shareOp);
            });
            return;
        }

        var navigationUri = TryExtractNavigationUri(args);
        if (navigationUri != null)
        {
            MainWindow? window;
            lock (_activationLock)
            {
                if (!_windowReady || MainWindow == null)
                {
                    _pendingProtocolUri = navigationUri;
                    if (!IsSettingsWindowUri(navigationUri))
                        _pendingBringToFront = true;
                    return;
                }
                window = MainWindow;
            }

            window.DispatcherQueue.TryEnqueue(() =>
            {
                if (!IsSettingsWindowUri(navigationUri) || !Settings.IsAuthenticated)
                {
                    window.BringToFront();
                }
                window.HandleProtocolUri(navigationUri);
            });
            return;
        }

        var isRedirectedStartupTask = args.Kind == ExtendedActivationKind.StartupTask;
        var redirectedLaunchArgs = TryGetLaunchArgumentsString(args);
        var redirectedHasMinimized = LaunchArguments.HasMinimizedFlagInCommandLine(redirectedLaunchArgs);
        var redirectedHasRestarted = LaunchArguments.HasRestartedFlagInCommandLine(redirectedLaunchArgs);

        MainWindow? targetWindow;
        lock (_activationLock)
        {
            if (!_windowReady || MainWindow == null)
            {
                if (redirectedHasMinimized)
                {
                    return;
                }
                if (isRedirectedStartupTask)
                {
                    _pendingStartupTaskActivation = true;
                    return;
                }
                if (redirectedHasRestarted)
                {
                    _pendingRestartedLaunch = true;
                    return;
                }
                _pendingBringToFront = true;
                return;
            }
            targetWindow = MainWindow;
        }

        if (StartupActivationPolicy.ShouldSuppressRedirectedBringToFront(
            isStartupTaskActivation: isRedirectedStartupTask,
            hasMinimizedFlag: redirectedHasMinimized,
            hasRestartedFlag: redirectedHasRestarted,
            isAuthenticated: Settings.IsAuthenticated,
            startMinimizedSetting: Settings.Data.StartMinimized,
            isKioskActive: KioskState.IsKioskActive))
        {
            Logger.Info("App", $"Suppressed redirected activation (kind={args.Kind}, minimized={redirectedHasMinimized}, restarted={redirectedHasRestarted}) while Start Minimized is active.");
            return;
        }

        targetWindow.DispatcherQueue.TryEnqueue(targetWindow.BringToFront);
    }

    private static string? TryGetLaunchArgumentsString(Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.Launch &&
            args.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launchArgs)
        {
            return launchArgs.Arguments;
        }

        return null;
    }

    private static Uri? TryExtractNavigationUri(Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.Protocol &&
            args.Data is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs protoArgs)
        {
            return protoArgs.Uri;
        }

        if (args.Kind == ExtendedActivationKind.Launch &&
            args.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launchArgs &&
            LaunchArguments.TryParseNavigationUri(launchArgs.Arguments, out var launchUri))
        {
            return launchUri;
        }

        return null;
    }

    private static Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation? TryExtractShareOperation(
        Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.ShareTarget &&
            args.Data is Windows.ApplicationModel.Activation.IShareTargetActivatedEventArgs shareArgs)
        {
            return shareArgs.ShareOperation;
        }

        return null;
    }
}
