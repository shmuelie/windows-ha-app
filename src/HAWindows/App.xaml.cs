using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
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

    private readonly AppInstance? _mainInstance;
    private readonly bool _startMinimized;
    private readonly bool _kioskFlag;

    public KioskEnvironmentState KioskState { get; private set; } = KioskEnvironmentState.NormalDesktop;

    // Convenience accessors backed by DI container
    public IAppStoragePaths StoragePaths { get; } = DesktopAppStoragePaths.Default;
    public SettingsService Settings { get; } = new(DesktopAppStoragePaths.Default, DpapiSecretProtector.Instance);
    public NotificationHistoryService NotificationHistory { get; } = new(DesktopAppStoragePaths.Default);
    public AppLogger Logger => AppLogger.Shared;
    public AppLockService AppLock { get; private set; } = null!;
    public TokenService TokenService { get; private set; } = null!;
    public HaApiService HaApi { get; private set; } = null!;
    public WebhookService Webhook { get; private set; } = null!;
    public RegistrationService Registration { get; private set; } = null!;
    public SensorManager SensorManager { get; private set; } = null!;
    public WebSocketService WebSocket { get; private set; } = null!;
    public NotificationService Notifications { get; private set; } = null!;
    public LocationService Location { get; private set; } = null!;
    public QuickControlsService QuickControls { get; private set; } = null!;
    public DynamicLightingService DynamicLighting { get; private set; } = null!;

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

        // Load settings
        await Settings.LoadAsync();
        _ = NotificationHistory.LoadAsync();
        RegisterCurrentSecretsForRedaction();

        KioskState = KioskModeResolver.Resolve(
            cliFlag: _kioskFlag,
            settingEnabled: Settings.Data.KioskLockdownEnabled,
            detector: new WindowsKioskEnvironmentDetector());
        if (KioskState.IsKioskActive)
        {
            Logger.Info("App", $"Kiosk mode active (cli={KioskState.IsCliFlagSet}, setting={KioskState.IsSettingEnabled}, shellAbsent={KioskState.IsShellAbsent}, assignedAccess={KioskState.IsAssignedAccessDetected}).");
        }

        // Build explicit AOT-safe DI container
        var services = new ServiceCollection();
        services.AddSingleton<IAppStoragePaths>(StoragePaths);
        services.AddSingleton<ISecretProtector>(DpapiSecretProtector.Instance);
        services.AddSingleton<IDeviceInfoProvider>(RegistryDeviceInfoProvider.Default);
        services.AddSingleton<IPermissionStatusProvider>(RegistryPermissionStatusProvider.Default);
        services.AddSingleton<IMicrophoneRecorderFactory>(Win32MicrophoneRecorderFactory.Default);
        services.AddSingleton<IKioskEnvironmentDetector, WindowsKioskEnvironmentDetector>();
        services.AddSingleton(AppLogger.Shared);
        services.AddSingleton<IAppInfoProvider, MsixAppInfoProvider>();
        services.AddSingleton(Settings);
        services.AddSingleton<AppLockService>(sp => new AppLockService(sp.GetRequiredService<SettingsService>()));
        services.AddSingleton(NotificationHistory);
        services.AddSingleton(Notifications);
        services.AddSingleton<INotificationHandler>(Notifications);
        services.AddSingleton<IAppNotificationService>(Notifications);
        services.AddSingleton<TokenService>(sp => new TokenService(sp.GetRequiredService<SettingsService>()));
        services.AddSingleton<HaApiService>(sp => new HaApiService(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<TokenService>()));
        services.AddSingleton<WebhookService>(sp => new WebhookService(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<HaApiService>(), sp.GetRequiredService<AppLogger>()));
        services.AddSingleton<RegistrationService>(sp => new RegistrationService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<HaApiService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<IAppInfoProvider>(),
            sp.GetRequiredService<IDeviceInfoProvider>()));
        services.AddSingleton<SensorManager>(sp =>
        {
            var settingsService = sp.GetRequiredService<SettingsService>();
            var sensors = Sensors.DesktopSensorCatalog.CreateAllSensors(
                sp.GetRequiredService<IAppInfoProvider>(),
                () => settingsService.Data.UserIdleThresholdSeconds);
            return new SensorManager(
                sp.GetRequiredService<WebhookService>(),
                settingsService,
                sensors,
                sp.GetRequiredService<AppLogger>());
        });
        services.AddSingleton<WebSocketService>(sp => new WebSocketService(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<TokenService>(), sp.GetRequiredService<AppLogger>()));
        services.AddSingleton<LocationService>(sp => new LocationService(sp.GetRequiredService<WebhookService>(), sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<AppLogger>()));
        services.AddSingleton<IAssistService>(sp => new AssistService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<AppLogger>()));
        services.AddSingleton<QuickControlsService>(sp => new QuickControlsService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<HaApiService>(),
            sp.GetRequiredService<AppLogger>()));
        services.AddSingleton<DynamicLightingService>(sp => new DynamicLightingService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<AppLogger>()));

        services.AddSingleton<IUiDispatcher, WinUiDispatcher>();
        services.AddSingleton<IDialogService, WinUiDialogService>();
        services.AddSingleton<IStartupTaskService, MsixStartupTaskService>();
        services.AddSingleton<INavigationService, MainWindowNavigationService>();
        services.AddSingleton<IThemeService, WinUiThemeService>();
        services.AddSingleton<ITroubleshootingPlatformService, WinUiTroubleshootingPlatformService>();

        services.AddTransient<SetupViewModel>(sp => new SetupViewModel(
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<RegistrationService>(),
            sp.GetRequiredService<INavigationService>(),
            settings: sp.GetRequiredService<SettingsService>()));
        services.AddTransient<DashboardViewModel>(sp => new DashboardViewModel(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>(),
            appInfo: sp.GetRequiredService<IAppInfoProvider>()));
        services.AddTransient<SensorsViewModel>(sp => new SensorsViewModel(
            sp.GetRequiredService<SensorManager>(),
            sp.GetRequiredService<IUiDispatcher>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IPermissionStatusProvider>()));
        services.AddTransient<SensorDetailViewModel>(sp => new SensorDetailViewModel(
            sp.GetRequiredService<SensorManager>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IUiDispatcher>()));
        services.AddTransient<NotificationHistoryViewModel>(sp => new NotificationHistoryViewModel(
            sp.GetRequiredService<NotificationHistoryService>(),
            sp.GetRequiredService<IUiDispatcher>()));
        services.AddTransient<AssistViewModel>(sp => new AssistViewModel(
            sp.GetRequiredService<IAssistService>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<IUiDispatcher>(),
            sp.GetRequiredService<IMicrophoneRecorderFactory>()));
        services.AddTransient<QuickControlsViewModel>(sp => new QuickControlsViewModel(
            sp.GetRequiredService<QuickControlsService>(),
            sp.GetRequiredService<IUiDispatcher>()));
        services.AddTransient<SettingsViewModel>(sp => new SettingsViewModel(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<SensorManager>(),
            sp.GetRequiredService<LocationService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<IAppNotificationService>(),
            sp.GetRequiredService<IStartupTaskService>(),
            sp.GetRequiredService<IDialogService>(),
            sp.GetRequiredService<INavigationService>(),
            sp.GetRequiredService<IAppInfoProvider>(),
            sp.GetRequiredService<IThemeService>(),
            sp.GetRequiredService<AppLockService>()));
        services.AddTransient<TroubleshootingViewModel>(sp => new TroubleshootingViewModel(
            sp.GetRequiredService<AppLogger>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<WebSocketService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<SensorManager>(),
            sp.GetRequiredService<LocationService>(),
            sp.GetRequiredService<IUiDispatcher>(),
            sp.GetRequiredService<ITroubleshootingPlatformService>()));

        Services = services.BuildServiceProvider();

        // Populate convenience properties from DI
        TokenService = Services.GetRequiredService<TokenService>();
        HaApi = Services.GetRequiredService<HaApiService>();
        Webhook = Services.GetRequiredService<WebhookService>();
        Registration = Services.GetRequiredService<RegistrationService>();
        SensorManager = Services.GetRequiredService<SensorManager>();
        WebSocket = Services.GetRequiredService<WebSocketService>();
        Location = Services.GetRequiredService<LocationService>();
        QuickControls = Services.GetRequiredService<QuickControlsService>();
        DynamicLighting = Services.GetRequiredService<DynamicLightingService>();
        if (Settings.Data.DynamicLightingEnabled)
            DynamicLighting.Start();
        AppLock = Services.GetRequiredService<AppLockService>();
        AppLock.InitializeForStartup();

        var initialProtocolUri = TryExtractNavigationUri(activationArgs);
        if (initialProtocolUri == null &&
            LaunchArguments.TryParseNavigationUri(Environment.GetCommandLineArgs().Skip(1), out var cliNavUri))
        {
            initialProtocolUri = cliNavUri;
        }

        var initialShareOperation = TryExtractShareOperation(activationArgs);

        MainWindow = new MainWindow();

        Uri? pendingProtocolUri;
        Windows.ApplicationModel.DataTransfer.ShareTarget.ShareOperation? pendingShareOp;
        bool pendingBringToFront;
        lock (_activationLock)
        {
            _windowReady = true;
            pendingProtocolUri = _pendingProtocolUri;
            _pendingProtocolUri = null;
            pendingShareOp = _pendingShareOperation;
            _pendingShareOperation = null;
            pendingBringToFront = _pendingBringToFront;
            _pendingBringToFront = false;
        }

        if (LaunchArguments.HasRestartedFlag(Environment.GetCommandLineArgs().Skip(1)))
        {
            Logger.Info("App", "HA Windows relaunched automatically by Windows Restart Manager.");
        }

        var hasShareOperation = initialShareOperation != null || pendingShareOp != null;
        var launchMinimized = !KioskState.IsKioskActive &&
                              !hasShareOperation &&
                              (_startMinimized || (Settings.IsAuthenticated && Settings.Data.StartMinimized));
        var targetsSettingsOnly = !KioskState.GateSettingsAndAdminActions &&
                                  !hasShareOperation &&
                                  (IsSettingsWindowUri(initialProtocolUri) ||
                                   (initialProtocolUri == null && IsSettingsWindowUri(pendingProtocolUri)));
        var shouldShowMainWindow = KioskState.IsKioskActive ||
                                   hasShareOperation ||
                                   (!targetsSettingsOnly && (initialProtocolUri != null || pendingProtocolUri != null)) ||
                                   pendingBringToFront ||
                                   !Settings.IsAuthenticated;
        if (!shouldShowMainWindow && (launchMinimized || targetsSettingsOnly))
        {
            MainWindow.EnsureTrayIconCreated();
            MainWindow.UpdateRestartRegistration(isHiddenToTray: true);
        }
        else
        {
            MainWindow.Activate();
            MainWindow.UpdateRestartRegistration(isHiddenToTray: false);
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

        Notifications.FlushPendingNavigation();
    }

    public void RegisterCurrentSecretsForRedaction()
    {
        var d = Settings.Data;
        AppLogger.Shared.RegisterSecret(d.AccessToken);
        AppLogger.Shared.RegisterSecret(d.RefreshToken);
        AppLogger.Shared.RegisterSecret(d.WebhookId);
        AppLogger.Shared.RegisterSecret(d.WebhookSecret);
        AppLogger.Shared.RegisterSecret(d.CloudhookUrl);
    }

    public void RefreshKioskState()
    {
        KioskState = KioskModeResolver.Resolve(
            cliFlag: _kioskFlag,
            settingEnabled: Settings.Data.KioskLockdownEnabled,
            detector: new WindowsKioskEnvironmentDetector());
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

        MainWindow? targetWindow;
        lock (_activationLock)
        {
            if (!_windowReady || MainWindow == null)
            {
                _pendingBringToFront = true;
                return;
            }
            targetWindow = MainWindow;
        }

        targetWindow.DispatcherQueue.TryEnqueue(targetWindow.BringToFront);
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
