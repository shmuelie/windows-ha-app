using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using HAWindows.Helpers;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public sealed partial class DashboardViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly IAppInfoProvider _appInfo;
    private readonly Func<string, bool>? _customIsOnHomeWifi;

    [GeneratedRegex(@"^[A-Za-z_$][A-Za-z0-9_$]*$")]
    private static partial Regex ValidJsIdentifierRegex();

    [ObservableProperty]
    public partial string ConnectionStatus { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsFrontendLoaded { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectionBannerOpen))]
    public partial bool IsDisconnected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnectionBannerOpen))]
    public partial string ConnectionBannerMessage { get; set; }

    public bool IsConnectionBannerOpen => IsDisconnected || !string.IsNullOrEmpty(ConnectionBannerMessage);

    public string AppVersion => _appInfo.Version;

    public DashboardViewModel(
        SettingsService settings,
        TokenService tokenService,
        Func<string, bool>? isOnHomeWifi = null,
        IAppInfoProvider? appInfo = null)
    {
        _settings = settings;
        _tokenService = tokenService;
        _customIsOnHomeWifi = isOnHomeWifi;
        _appInfo = appInfo ?? AssemblyAppInfoProvider.Default;

        ConnectionStatus = "Connecting...";
        ConnectionBannerMessage = string.Empty;
        IsLoading = true;
    }

    public ExternalBusConfigResponse CreateConfigResponse(long id) =>
        ExternalBusProtocol.CreateConfigResponse(id, _appInfo.Version);

    public string SerializeConfigResponse(long id) =>
        ExternalBusProtocol.SerializeConfigResponse(id, _appInfo.Version);

    public static bool IsValidJsIdentifier(string? identifier) =>
        !string.IsNullOrEmpty(identifier) && ValidJsIdentifierRegex().IsMatch(identifier);

    public string? ResolveDashboardBaseUrl()
    {
        var data = _settings.Data;
        if (_customIsOnHomeWifi != null)
        {
            var configuredSsids = ServerUrlResolver.ParseSsids(data.HomeWifiSsid, data.HomeWifiSsids);
            if (configuredSsids.Count > 0 &&
                !configuredSsids.Any(ssid => _customIsOnHomeWifi(ssid)) &&
                !string.IsNullOrEmpty(data.RemoteUiUrl))
            {
                return data.RemoteUiUrl;
            }
            return data.ServerUrl;
        }

        return ServerUrlResolver.ResolveBaseUrl(data);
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

    public void OnNavigationStarted()
    {
        IsFrontendLoaded = false;
        IsLoading = true;
        ConnectionBannerMessage = string.Empty;
        IsDisconnected = false;
        ConnectionStatus = "Connecting...";
    }

    public void OnNavigationCompleted(bool isSuccess, string? errorStatus = null)
    {
        if (!isSuccess)
        {
            IsLoading = false;
            IsFrontendLoaded = false;
            IsDisconnected = true;
            ConnectionStatus = $"Error: {errorStatus}";
            ConnectionBannerMessage = $"Unable to load Home Assistant ({errorStatus}).";
            return;
        }

        ConnectionStatus = IsFrontendLoaded ? "Connected" : "Loading...";
        ConnectionBannerMessage = string.Empty;
    }

    public void OnFrontendLoaded()
    {
        IsFrontendLoaded = true;
        IsLoading = false;
        IsDisconnected = false;
        ConnectionBannerMessage = string.Empty;
        ConnectionStatus = "Connected";
    }

    public void OnLoadingFallbackTimeout()
    {
        if (IsLoading)
        {
            IsLoading = false;
            if (!IsDisconnected)
                ConnectionStatus = "Connected";
        }
    }

    public void HandleConnectionStatus(string eventName)
    {
        if (string.Equals(eventName, "connected", StringComparison.OrdinalIgnoreCase))
        {
            IsDisconnected = false;
            ConnectionBannerMessage = string.Empty;
            ConnectionStatus = "Connected";
        }
        else if (string.Equals(eventName, "disconnected", StringComparison.OrdinalIgnoreCase))
        {
            IsDisconnected = true;
            ConnectionStatus = "Disconnected";
            ConnectionBannerMessage = "Disconnected from Home Assistant. Reconnecting...";
        }
    }

    public void OnWebViewUnavailable(string message)
    {
        IsLoading = false;
        IsFrontendLoaded = false;
        IsDisconnected = true;
        ConnectionStatus = message;
        ConnectionBannerMessage = message;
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
