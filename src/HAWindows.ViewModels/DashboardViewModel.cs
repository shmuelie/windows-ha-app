using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly Func<string, bool> _isOnHomeWifi;

    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$]*$")]
    private static partial Regex ValidJsIdentifierRegex();

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    public DashboardViewModel(
        SettingsService settings,
        TokenService tokenService,
        Func<string, bool>? isOnHomeWifi = null)
    {
        _settings = settings;
        _tokenService = tokenService;
        _isOnHomeWifi = isOnHomeWifi ?? WebhookService.IsOnHomeWifi;

        ConnectionStatus = "Connected";
        IsLoading = true;
    }

    public static bool IsValidJsIdentifier(string? identifier) =>
        !string.IsNullOrEmpty(identifier) && ValidJsIdentifierRegex().IsMatch(identifier);

    public string? ResolveDashboardBaseUrl()
    {
        var data = _settings.Data;
        if (!string.IsNullOrWhiteSpace(data.HomeWifiSsid) &&
            !_isOnHomeWifi(data.HomeWifiSsid) &&
            !string.IsNullOrEmpty(data.RemoteUiUrl))
        {
            return data.RemoteUiUrl;
        }

        return data.ServerUrl;
    }

    public static string BuildDashboardUrl(string serverUrl)
    {
        if (!Uri.TryCreate(serverUrl, UriKind.Absolute, out var uri))
            return serverUrl;

        var builder = new UriBuilder(uri);
        var query = builder.Query.TrimStart('?');
        if (!query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Any(p => p.Equals("external_auth=1", StringComparison.OrdinalIgnoreCase)))
        {
            builder.Query = string.IsNullOrEmpty(query) ? "external_auth=1" : $"{query}&external_auth=1";
        }

        return builder.Uri.AbsoluteUri;
    }

    public string[] GetTrustedOrigins()
    {
        var origins = new List<string>();
        AddOriginIfValid(origins, _settings.Data.ServerUrl);
        AddOriginIfValid(origins, _settings.Data.RemoteUiUrl);
        return origins.ToArray();
    }

    public bool IsTrustedHaOrigin(string? candidateUrl)
    {
        if (!Uri.TryCreate(candidateUrl, UriKind.Absolute, out var candidate))
            return false;
        if (candidate.Scheme is not ("http" or "https"))
            return false;

        foreach (var configured in new[] { _settings.Data.ServerUrl, _settings.Data.RemoteUiUrl })
        {
            if (Uri.TryCreate(configured, UriKind.Absolute, out var allowed) &&
                string.Equals(candidate.Scheme, allowed.Scheme, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(candidate.Host, allowed.Host, StringComparison.OrdinalIgnoreCase) &&
                candidate.Port == allowed.Port)
            {
                return true;
            }
        }

        return false;
    }

    public Task<string?> GetAccessTokenAsync(bool forceRefresh = false) =>
        _tokenService.GetAccessTokenAsync(forceRefresh);

    public int GetRemainingExpirySeconds() =>
        _tokenService.GetRemainingExpirySeconds();

    public void OnNavigationCompleted(bool isSuccess, string? errorStatus = null)
    {
        IsLoading = false;
        ConnectionStatus = isSuccess ? "Connected" : $"Error: {errorStatus}";
    }

    public void OnWebViewUnavailable(string message)
    {
        IsLoading = false;
        ConnectionStatus = message;
    }

    private static void AddOriginIfValid(List<string> origins, string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme is not ("http" or "https")) return;
        var origin = uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}"
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}";
        if (!origins.Contains(origin, StringComparer.OrdinalIgnoreCase))
            origins.Add(origin);
    }
}
