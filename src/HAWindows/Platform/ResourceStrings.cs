using Microsoft.Windows.ApplicationModel.Resources;

namespace HAWindows.Platform;

internal static class ResourceStrings
{
    private static readonly Lazy<ResourceLoader?> Loader = new(() =>
    {
        try
        {
            return new ResourceLoader();
        }
        catch
        {
            return null;
        }
    });

    public static string Get(string key, string fallback)
    {
        try
        {
            var value = Loader.Value?.GetString(key);
            return string.IsNullOrEmpty(value) ? fallback : value;
        }
        catch
        {
            return fallback;
        }
    }
}
