using Microsoft.UI.Xaml;
using HAWindows.Helpers;
using HAWindows.Services;
using Microsoft.Windows.AppLifecycle;

namespace HAWindows;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;
    public MainWindow? MainWindow { get; private set; }

    private readonly AppInstance? _mainInstance;
    private readonly bool _startMinimized;

    // Services (simple service locator for this app)
    public SettingsService Settings { get; } = new();
    public TokenService TokenService { get; private set; } = null!;
    public HaApiService HaApi { get; private set; } = null!;
    public WebhookService Webhook { get; private set; } = null!;
    public RegistrationService Registration { get; private set; } = null!;
    public SensorManager SensorManager { get; private set; } = null!;
    public WebSocketService WebSocket { get; private set; } = null!;
    public NotificationService Notifications { get; private set; } = null!;
    public LocationService Location { get; private set; } = null!;

    public App() : this(null, false)
    {
    }

    public App(AppInstance? mainInstance, bool startMinimized)
    {
        _mainInstance = mainInstance;
        _startMinimized = startMinimized;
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
        System.Diagnostics.Debug.WriteLine($"[{source}] {ex}");
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HAWindows");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"[{DateTimeOffset.UtcNow:o}] [{source}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }

    private readonly object _activationLock = new();
    private bool _windowReady;
    private Uri? _pendingProtocolUri;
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

        // Initialize services
        TokenService = new TokenService(Settings);
        HaApi = new HaApiService(Settings, TokenService);
        Webhook = new WebhookService(Settings, HaApi);
        Registration = new RegistrationService(Settings, HaApi, Webhook);
        SensorManager = new SensorManager(Webhook, Settings);
        WebSocket = new WebSocketService(Settings, TokenService);
        Location = new LocationService(Webhook, Settings);

        var initialProtocolUri =
            activationArgs.Kind == ExtendedActivationKind.Protocol &&
            activationArgs.Data is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs protoArgs
                ? protoArgs.Uri
                : null;

        MainWindow = new MainWindow();

        Uri? pendingProtocolUri;
        bool pendingBringToFront;
        lock (_activationLock)
        {
            _windowReady = true;
            pendingProtocolUri = _pendingProtocolUri;
            _pendingProtocolUri = null;
            pendingBringToFront = _pendingBringToFront;
            _pendingBringToFront = false;
        }

        var launchMinimized = _startMinimized || (Settings.IsAuthenticated && Settings.Data.StartMinimized);
        var shouldShowWindow = initialProtocolUri != null || pendingProtocolUri != null || pendingBringToFront;
        if (!shouldShowWindow && launchMinimized)
        {
            MainWindow.EnsureTrayIconCreated();
        }
        else
        {
            MainWindow.Activate();
        }

        if (initialProtocolUri != null)
        {
            MainWindow.HandleProtocolUri(initialProtocolUri);
        }

        if (pendingProtocolUri != null)
        {
            MainWindow.HandleProtocolUri(pendingProtocolUri);
        }

        Notifications.FlushPendingNavigation();
    }

    private void OnAppInstanceActivated(object? sender, Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        if (args.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification &&
            args.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs notifArgs)
        {
            Notifications?.HandleActivatedArgs(notifArgs);
            return;
        }

        if (args.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.Protocol &&
            args.Data is Windows.ApplicationModel.Activation.IProtocolActivatedEventArgs protoArgs)
        {
            MainWindow? window;
            lock (_activationLock)
            {
                if (!_windowReady || MainWindow == null)
                {
                    _pendingProtocolUri = protoArgs.Uri;
                    _pendingBringToFront = true;
                    return;
                }
                window = MainWindow;
            }

            window.DispatcherQueue.TryEnqueue(() =>
            {
                window.BringToFront();
                window.HandleProtocolUri(protoArgs.Uri);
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
}
