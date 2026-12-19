using Microsoft.UI.Xaml;
using HAWindows.Services;
using Windows.ApplicationModel;

namespace HAWindows;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;
    public MainWindow? MainWindow { get; private set; }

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

    public App()
    {
        this.InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Register AppNotificationManager BEFORE GetActivatedEventArgs so cold-start toast clicks fire NotificationInvoked
        Notifications = new NotificationService();

        // Single instance handling
        var activationArgs = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
        var mainInstance = Microsoft.Windows.AppLifecycle.AppInstance.FindOrRegisterForKey("HAWindowsMain");
        if (!mainInstance.IsCurrent)
        {
            await mainInstance.RedirectActivationToAsync(activationArgs);
            Environment.Exit(0);
            return;
        }
        mainInstance.Activated += OnAppInstanceActivated;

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

        MainWindow = new MainWindow();
        if (!(Settings.IsAuthenticated && Settings.Data.StartMinimized))
        {
            MainWindow.Activate();
        }

        Notifications.FlushPendingNavigation();
    }

    private void OnAppInstanceActivated(object? sender, Microsoft.Windows.AppLifecycle.AppActivationArguments args)
    {
        MainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            MainWindow?.BringToFront();
        });
    }
}
