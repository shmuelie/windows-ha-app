using HAWindows.Services;
using HAWindows.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace HAWindows.DependencyInjection;

/// <summary>
/// Explicit, Native AOT-safe dependency injection registrations for shared MVVM ViewModels.
/// </summary>
public static class ViewModelsServiceCollectionExtensions
{
    public static IServiceCollection AddHAWindowsViewModels(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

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
            sp.GetService<IPermissionStatusProvider>()));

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
            sp.GetService<IMicrophoneRecorderFactory>()));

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

        return services;
    }
}
