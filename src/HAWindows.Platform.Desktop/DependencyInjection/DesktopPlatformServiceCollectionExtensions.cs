using HAWindows.Helpers;
using HAWindows.Services;
using Microsoft.Extensions.DependencyInjection;

namespace HAWindows.DependencyInjection;

/// <summary>
/// Explicit, Native AOT-safe dependency injection registrations for full-trust desktop platform adapters.
/// </summary>
public static class DesktopPlatformServiceCollectionExtensions
{
    public static IServiceCollection AddHAWindowsDesktopPlatform(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IAppStoragePaths>(DesktopAppStoragePaths.Default);
        services.AddSingleton<ISecretProtector>(DpapiSecretProtector.Instance);
        services.AddSingleton<IDeviceInfoProvider>(RegistryDeviceInfoProvider.Default);
        services.AddSingleton<IPermissionStatusProvider>(RegistryPermissionStatusProvider.Default);
        services.AddSingleton<IMicrophoneRecorderFactory>(Win32MicrophoneRecorderFactory.Default);
        services.AddSingleton<IKioskEnvironmentDetector>(_ => new WindowsKioskEnvironmentDetector());

        return services;
    }
}
