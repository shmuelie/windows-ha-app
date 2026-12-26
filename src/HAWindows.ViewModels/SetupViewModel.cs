using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using HAWindows.Services;

namespace HAWindows.ViewModels;

public enum SetupStep
{
    ServerEntry,
    OAuth,
    Progress,
}

public sealed partial class SetupViewModel : ObservableObject
{
    public static readonly Uri OAuthCallbackUri = new($"{TokenService.ClientId}/auth/callback");

    private readonly TokenService _tokenService;
    private readonly RegistrationService _registration;
    private readonly INavigationService _navigation;
    private readonly SettingsService? _settings;
    private readonly Func<string, CancellationToken, Task<HttpResponseMessage>> _probeServerAsync;
    private readonly Func<CancellationToken, Task<IReadOnlyList<DiscoveredHomeAssistantServer>>> _discoverServersAsync;
    private string? _oauthState;
    private string? _selectedServerName;

    public ObservableCollection<DiscoveredHomeAssistantServer> DiscoveredServers { get; } = new();

    [ObservableProperty]
    public partial bool IsDiscovering { get; set; }

    [ObservableProperty]
    public partial bool HasDiscoveredServers { get; set; }

    [ObservableProperty]
    public partial bool IsAddingAdditionalServer { get; set; }

    [ObservableProperty]
    public partial string ServerUrl { get; set; }

    [ObservableProperty]
    public partial string? NormalizedServerUrl { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; }

    [ObservableProperty]
    public partial bool IsErrorOpen { get; set; }

    [ObservableProperty]
    public partial bool IsConnecting { get; set; }

    [ObservableProperty]
    public partial SetupStep CurrentStep { get; set; }

    [ObservableProperty]
    public partial string ProgressMessage { get; set; }

    public SetupViewModel(
        TokenService tokenService,
        RegistrationService registration,
        INavigationService navigation,
        Func<string, CancellationToken, Task<HttpResponseMessage>>? probeServerAsync = null,
        Func<CancellationToken, Task<IReadOnlyList<DiscoveredHomeAssistantServer>>>? discoverServersAsync = null,
        SettingsService? settings = null)
    {
        _tokenService = tokenService;
        _registration = registration;
        _navigation = navigation;
        _settings = settings;
        _probeServerAsync = probeServerAsync ?? DefaultProbeServerAsync;
        _discoverServersAsync = discoverServersAsync ?? DefaultDiscoverServersAsync;

        ServerUrl = string.Empty;
        ErrorMessage = string.Empty;
        ProgressMessage = "Connecting...";
        CurrentStep = SetupStep.ServerEntry;
    }

    private static Task<IReadOnlyList<DiscoveredHomeAssistantServer>> DefaultDiscoverServersAsync(CancellationToken ct) =>
        new MdnsDiscoveryService().DiscoverAsync(TimeSpan.FromSeconds(3), ct);

    public async Task DiscoverLocalServersAsync(CancellationToken ct = default)
    {
        if (IsDiscovering) return;
        IsDiscovering = true;
        try
        {
            var found = await _discoverServersAsync(ct);
            DiscoveredServers.Clear();
            foreach (var server in found)
            {
                DiscoveredServers.Add(server);
            }
            HasDiscoveredServers = DiscoveredServers.Count > 0;
        }
        catch
        {
            HasDiscoveredServers = DiscoveredServers.Count > 0;
        }
        finally
        {
            IsDiscovering = false;
        }
    }

    public void SelectDiscoveredServer(DiscoveredHomeAssistantServer server)
    {
        _selectedServerName = server.Name;
        ServerUrl = server.Url;
    }

    private static async Task<HttpResponseMessage> DefaultProbeServerAsync(string configUrl, CancellationToken ct)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        return await client.GetAsync(configUrl, ct);
    }

    public static bool TryNormalizeServerUrl(string? input, out string normalized, out string? error)
    {
        var url = (input ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(url))
        {
            normalized = string.Empty;
            error = "Please enter a server URL";
            return false;
        }

        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = $"http://{url}";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var parsedUri) ||
            parsedUri.Scheme is not ("http" or "https") ||
            string.IsNullOrWhiteSpace(parsedUri.Host))
        {
            normalized = string.Empty;
            error = "Please enter a valid http:// or https:// server URL";
            return false;
        }

        normalized = parsedUri.GetLeftPart(UriPartial.Authority).TrimEnd('/') + parsedUri.AbsolutePath.TrimEnd('/');
        error = null;
        return true;
    }

    public async Task<string?> ValidateAndBuildAuthUrlAsync(CancellationToken ct = default)
    {
        if (!TryNormalizeServerUrl(ServerUrl, out var url, out var error))
        {
            ShowError(error!);
            return null;
        }

        NormalizedServerUrl = url;
        IsConnecting = true;
        IsErrorOpen = false;

        try
        {
            using var response = await _probeServerAsync($"{url}/auth/providers", ct);
            if (!response.IsSuccessStatusCode)
            {
                ShowError($"Could not connect to server (HTTP {(int)response.StatusCode})");
                return null;
            }

            var clientId = Uri.EscapeDataString(TokenService.ClientId);
            var redirectUri = Uri.EscapeDataString(OAuthCallbackUri.AbsoluteUri);
            _oauthState = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var state = Uri.EscapeDataString(_oauthState);

            CurrentStep = SetupStep.OAuth;
            return $"{url}/auth/authorize?client_id={clientId}&redirect_uri={redirectUri}&state={state}";
        }
        catch (Exception ex)
        {
            ShowError($"Connection failed: {ex.Message}");
            return null;
        }
        finally
        {
            IsConnecting = false;
        }
    }

    public static bool IsOAuthCallbackUri(Uri uri) =>
        string.Equals(uri.Scheme, OAuthCallbackUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(uri.Host, OAuthCallbackUri.Host, StringComparison.OrdinalIgnoreCase) &&
        uri.Port == OAuthCallbackUri.Port &&
        string.Equals(uri.AbsolutePath.TrimEnd('/'), OAuthCallbackUri.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    public bool TryValidateOAuthCallback(Uri callbackUri, out string? code)
    {
        code = null;
        var queryParams = ParseQueryString(callbackUri.Query);
        var returnedState = queryParams.GetValueOrDefault("state");
        var expectedState = _oauthState;
        _oauthState = null;

        if (string.IsNullOrEmpty(expectedState) ||
            string.IsNullOrEmpty(returnedState) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expectedState),
                Encoding.UTF8.GetBytes(returnedState)))
        {
            ShowError("Authentication failed: invalid or missing OAuth state parameter");
            return false;
        }

        code = queryParams.GetValueOrDefault("code");
        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(NormalizedServerUrl))
        {
            ShowError("Authentication failed: no authorization code received");
            return false;
        }

        return true;
    }

    public async Task<bool> CompleteAuthAsync(string code, bool delayBeforeNavigate = true)
    {
        CurrentStep = SetupStep.Progress;
        ProgressMessage = "Exchanging tokens...";

        try
        {
            if (_settings != null && IsAddingAdditionalServer)
            {
                // Preserve current active server profile before replacing top-level credentials for the new server
                _settings.SyncTopLevelToActiveServer();
                _settings.Data.ActiveServerId = null;
                _settings.Data.DeviceId = Guid.NewGuid().ToString("N");
                _settings.Data.WebhookId = null;
                _settings.Data.WebhookSecret = null;
                _settings.Data.CloudhookUrl = null;
                _settings.Data.RemoteUiUrl = null;
            }

            var tokenResponse = await _tokenService.ExchangeCodeAsync(NormalizedServerUrl!, code);
            if (tokenResponse == null)
            {
                ShowError("Failed to exchange authorization code for tokens");
                return false;
            }

            ProgressMessage = "Registering device...";
            var registered = await _registration.RegisterDeviceAsync();
            if (!registered)
            {
                ShowError("Failed to register device with Home Assistant. Ensure mobile_app integration is loaded.");
                return false;
            }

            if (_settings != null)
            {
                await _settings.SaveNewServerProfileAsync(_selectedServerName);
            }

            ProgressMessage = "Connected!";
            if (delayBeforeNavigate)
            {
                await Task.Delay(500);
            }

            _navigation.NavigateToDashboard();
            return true;
        }
        catch (Exception ex)
        {
            ShowError($"Setup failed: {ex.Message}");
            return false;
        }
    }

    public void BackToServerEntry()
    {
        CurrentStep = SetupStep.ServerEntry;
    }

    public void ShowError(string message)
    {
        CurrentStep = SetupStep.ServerEntry;
        ErrorMessage = message;
        IsErrorOpen = true;
    }

    public static Dictionary<string, string> ParseQueryString(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query)) return result;

        var q = query.TrimStart('?');
        foreach (var pair in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            var key = Uri.UnescapeDataString(parts[0]);
            var value = parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "";
            result[key] = value;
        }
        return result;
    }
}
