using HAWindows.Sensors;
using HAWindows.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HAWindows.DependencyInjection;

/// <summary>
/// Explicit, Native AOT-safe dependency injection registrations for full-trust desktop sensors.
/// </summary>
public static class DesktopSensorsServiceCollectionExtensions
{
    public static IServiceCollection AddHAWindowsDesktopSensors(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<ISensor>(_ => new MemoryUsageSensor());
        services.AddSingleton<ISensor>(_ => new MemoryAvailableSensor());
        services.AddSingleton<ISensor>(_ => new CpuUsageSensor());
        services.AddSingleton<ISensor>(_ => new DisplayCountSensor());
        services.AddSingleton<ISensor>(_ => new PrimaryDisplayResolutionSensor());
        services.AddSingleton<ISensor>(_ => new DisplayBrightnessSensor());
        services.AddSingleton<ISensor>(_ => new NightLightSensor());
        services.AddSingleton<ISensor>(_ => new DisplayHdrSensor());
        services.AddSingleton<ISensor>(_ => new AudioVolumeSensor());
        services.AddSingleton<ISensor>(_ => new AudioMutedSensor());
        services.AddSingleton<ISensor>(_ => new ActiveWindowSensor());
        services.AddSingleton<ISensor>(_ => new ScreenStateSensor());
        services.AddSingleton<ISensor>(sp =>
        {
            var settings = sp.GetRequiredService<SettingsService>();
            return new UserActiveSensor(() => settings.Data.UserIdleThresholdSeconds);
        });
        services.AddSingleton<ISensor>(_ => new FocusAssistSensor());
        services.AddSingleton<ISensor>(_ => new PowerPlanSensor());
        services.AddSingleton<ISensor>(_ => new PendingRebootSensor());
        services.AddSingleton<ISensor>(_ => new ProcessCountSensor());
        services.AddSingleton<ISensor>(_ => new CurrentUserSensor());
        services.AddSingleton<ISensor>(_ => new MicrophoneInUseSensor());
        services.AddSingleton<ISensor>(_ => new CameraInUseSensor());
        services.AddSingleton<ISensor>(_ => new SystemThemeSensor());

        return services;
    }
}
