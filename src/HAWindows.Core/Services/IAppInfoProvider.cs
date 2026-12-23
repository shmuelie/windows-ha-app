using System.Reflection;

namespace HAWindows.Services;

/// <summary>
/// Provides application identity and version metadata without requiring WinUI.
/// </summary>
public interface IAppInfoProvider
{
    string AppName { get; }
    string Version { get; }
}

/// <summary>
/// Assembly-metadata fallback implementation of <see cref="IAppInfoProvider"/> for unpackaged runs and tests.
/// </summary>
public sealed class AssemblyAppInfoProvider : IAppInfoProvider
{
    public static AssemblyAppInfoProvider Default { get; } = new(typeof(AssemblyAppInfoProvider).Assembly);

    public AssemblyAppInfoProvider(Assembly? assembly = null, string appName = "HA Windows")
    {
        AppName = appName;
        Version = ResolveAssemblyVersion(assembly ?? Assembly.GetEntryAssembly() ?? typeof(AssemblyAppInfoProvider).Assembly);
    }

    public string AppName { get; }
    public string Version { get; }

    public static string ResolveAssemblyVersion(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            var plusIndex = informational.IndexOf('+');
            var clean = plusIndex > 0 ? informational[..plusIndex] : informational;
            if (!string.IsNullOrWhiteSpace(clean))
                return clean;
        }

        var v = assembly.GetName().Version;
        if (v is not null)
        {
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }

        return "1.0.0";
    }
}
