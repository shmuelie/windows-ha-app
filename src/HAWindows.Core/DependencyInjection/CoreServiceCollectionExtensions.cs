using HAWindows.Sensors;
using HAWindows.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HAWindows.DependencyInjection;

/// <summary>
/// Explicit, Native AOT-safe dependency injection registrations for HAWindows.Core services and shared sensors.
/// </summary>
public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddHAWindowsCore(
        this IServiceCollection services,
        IEnumerable<string>? defaultEnabledSensorIds = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var sensorIdSnapshot = defaultEnabledSensorIds?.ToArray();

        services.TryAddSingleton<IAppInfoProvider>(_ => AssemblyAppInfoProvider.Default);
        services.TryAddSingleton<ISecretProtector>(_ => PassthroughSecretProtector.Instance);
        services.TryAddSingleton<IDeviceInfoProvider>(_ => UnknownDeviceInfoProvider.Default);
        services.TryAddSingleton<IPermissionStatusProvider>(_ => EmptyPermissionStatusProvider.Default);

        services.TryAddSingleton<AppLogger>(sp =>
        {
            var paths = sp.GetService<IAppStoragePaths>();
            var logger = paths != null ? new AppLogger(paths) : AppLogger.Shared;
            AppLogger.ConfigureShared(logger);
            return logger;
        });

        services.TryAddSingleton<SettingsService>(sp => new SettingsService(
            sp.GetRequiredService<IAppStoragePaths>(),
            sp.GetRequiredService<ISecretProtector>(),
            sensorIdSnapshot));

        services.TryAddSingleton<NotificationHistoryService>(sp =>
            new NotificationHistoryService(sp.GetRequiredService<IAppStoragePaths>()));

        services.TryAddSingleton<AppLockService>(sp =>
            new AppLockService(sp.GetRequiredService<SettingsService>()));

        services.TryAddSingleton<TokenService>(sp =>
            new TokenService(sp.GetRequiredService<SettingsService>()));

        services.TryAddSingleton<HaApiService>(sp => new HaApiService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>()));

        services.TryAddSingleton<WebhookService>(sp => new WebhookService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<HaApiService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<RegistrationService>(sp => new RegistrationService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<HaApiService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<IAppInfoProvider>(),
            sp.GetRequiredService<IDeviceInfoProvider>()));

        services.TryAddSingleton<SensorManager>(sp => new SensorManager(
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetServices<ISensor>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<WebSocketService>(sp => new WebSocketService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<LocationService>(sp => new LocationService(
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<IAssistService>(sp => new AssistService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<QuickControlsService>(sp => new QuickControlsService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<HaApiService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<DynamicLightingService>(sp => new DynamicLightingService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<IMediaSessionController>(sp => new MediaSessionController(
            sp.GetRequiredService<AppLogger>(),
            () => sp.GetRequiredService<SensorManager>().NotifyExternalEvent("MediaCommand")));

        services.TryAddSingleton<IMediaPlaybackService>(sp => new MediaPlaybackService(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<AppLogger>()));

        services.TryAddSingleton<AppSessionCoordinator>(sp => new AppSessionCoordinator(
            sp.GetRequiredService<SettingsService>(),
            sp.GetRequiredService<NotificationHistoryService>(),
            sp.GetRequiredService<AppLogger>(),
            sp.GetRequiredService<AppLockService>(),
            sp.GetRequiredService<TokenService>(),
            sp.GetRequiredService<WebhookService>(),
            sp.GetRequiredService<RegistrationService>(),
            sp.GetRequiredService<SensorManager>(),
            sp.GetRequiredService<WebSocketService>(),
            sp.GetRequiredService<LocationService>(),
            sp.GetRequiredService<DynamicLightingService>(),
            sp.GetService<IMediaPlaybackService>()));

        return services;
    }

    public static IServiceCollection AddHAWindowsCoreSensors(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ISensor>(_ => new BatteryLevelSensor());
        services.AddSingleton<ISensor>(_ => new BatteryStateSensor());
        services.AddSingleton<ISensor>(_ => new NetworkTypeSensor());
        services.AddSingleton<ISensor>(_ => new WifiSsidSensor());
        services.AddSingleton<ISensor>(_ => new WifiSignalSensor());
        services.AddSingleton<ISensor>(sp => new StorageFreeSensor(sp.GetService<IStorageSpaceProbe>()));
        services.AddSingleton<ISensor>(sp => new StorageUsedPercentSensor(sp.GetService<IStorageSpaceProbe>()));
        services.AddSingleton<ISensor>(_ => new DynamicLightingSensor());
        services.AddSingleton<ISensor>(_ => new BluetoothStateSensor());
        services.AddSingleton<ISensor>(_ => new ConnectedBluetoothDevicesSensor());
        services.AddSingleton<ISensor>(_ => new AudioOutputSensor());
        services.AddSingleton<ISensor>(_ => new AudioInputSensor());
        services.AddSingleton<ISensor>(_ => new MediaSessionSensor());
        services.AddSingleton<ISensor>(_ => new HumanPresenceDeviceSensor());
        services.AddSingleton<ISensor>(_ => new AmbientLightSensor());
        services.AddSingleton<ISensor>(_ => new PowerSourceSensor());
        services.AddSingleton<ISensor>(_ => new EnergySaverSensor());
        services.AddSingleton<ISensor>(_ => new UptimeSensor());
        services.AddSingleton<ISensor>(sp => new AppVersionSensor(sp.GetService<IAppInfoProvider>()));

        return services;
    }
}
