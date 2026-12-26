using System.Net.Http;
using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages OAuth2 tokens: storage, refresh, and revocation.
/// </summary>
public sealed partial class TokenService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly HttpClient _httpClient;
    private DateTime _tokenExpiry = DateTime.MinValue;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public const string ClientId = "https://github.com/shmuelie/windows-ha-app";

    public TokenService(SettingsService settings, HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _httpClient = handler != null
            ? new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient(ClientCertificateService.CreateHttpMessageHandler(settings), disposeHandler: true)
            {
                Timeout = TimeSpan.FromSeconds(30),
            };
    }

    public async Task<string?> GetAccessTokenAsync(bool forceRefresh = false)
    {
        if (!forceRefresh && !string.IsNullOrEmpty(_settings.Data.AccessToken) && DateTime.UtcNow < _tokenExpiry)
        {
            return _settings.Data.AccessToken;
        }

        return await RefreshAccessTokenAsync(forceRefresh);
    }

    public int GetRemainingExpirySeconds()
    {
        var remaining = (int)(_tokenExpiry - DateTime.UtcNow).TotalSeconds;
        return Math.Max(remaining, 1);
    }

    private static DateTime ComputeTokenExpiry(int expiresIn)
    {
        if (expiresIn <= 0) return DateTime.MinValue;
        var buffer = expiresIn > 30 ? 30 : 0;
        return DateTime.UtcNow.AddSeconds(expiresIn - buffer);
    }

    public async Task<string?> RefreshAccessTokenAsync(bool forceRefresh = false)
    {
        if (string.IsNullOrEmpty(_settings.Data.RefreshToken) || string.IsNullOrEmpty(_settings.Data.ServerUrl))
            return null;

        await _refreshLock.WaitAsync();
        try
        {
            // Double-check after acquiring lock
            if (!forceRefresh && !string.IsNullOrEmpty(_settings.Data.AccessToken) && DateTime.UtcNow < _tokenExpiry)
                return _settings.Data.AccessToken;

            var serverUrl = (ServerUrlResolver.ResolveBaseUrl(_settings.Data) ?? _settings.Data.ServerUrl!).TrimEnd('/');
            using var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = _settings.Data.RefreshToken,
                ["client_id"] = ClientId,
            });

            using var response = await _httpClient.PostAsync($"{serverUrl}/auth/token", content);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync();
            var tokenResponse = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);
            if (tokenResponse == null || string.IsNullOrEmpty(tokenResponse.AccessToken)) return null;

            _settings.Data.AccessToken = tokenResponse.AccessToken;
            if (!string.IsNullOrEmpty(tokenResponse.RefreshToken))
                _settings.Data.RefreshToken = tokenResponse.RefreshToken;
            _tokenExpiry = ComputeTokenExpiry(tokenResponse.ExpiresIn);

            await _settings.SaveAsync();
            return tokenResponse.AccessToken;
        }
        catch
        {
            return null;
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    public async Task<TokenResponse?> ExchangeCodeAsync(string serverUrl, string code)
    {
        var normalizedUrl = serverUrl.TrimEnd('/');
        using var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = ClientId,
        });

        using var response = await _httpClient.PostAsync($"{normalizedUrl}/auth/token", content);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync();
        var tokenResponse = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);
        if (tokenResponse == null) return null;

        _settings.Data.ServerUrl = normalizedUrl;
        _settings.Data.AccessToken = tokenResponse.AccessToken;
        _settings.Data.RefreshToken = tokenResponse.RefreshToken ?? _settings.Data.RefreshToken;
        _tokenExpiry = ComputeTokenExpiry(tokenResponse.ExpiresIn);

        await _settings.SaveAsync();
        return tokenResponse;
    }

    public async Task RevokeAsync()
    {
        if (!string.IsNullOrEmpty(_settings.Data.RefreshToken) && !string.IsNullOrEmpty(_settings.Data.ServerUrl))
        {
            try
            {
                var serverUrl = (ServerUrlResolver.ResolveBaseUrl(_settings.Data) ?? _settings.Data.ServerUrl).TrimEnd('/');
                using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["token"] = _settings.Data.RefreshToken,
                });

                using var _ = await _httpClient.PostAsync($"{serverUrl}/auth/revoke", content);
            }
            catch { }
        }

        _tokenExpiry = DateTime.MinValue;
        var activeId = _settings.Data.ActiveServerId;
        if (!string.IsNullOrEmpty(activeId))
        {
            _settings.Data.Servers.RemoveAll(s => s.Id == activeId);
        }
        _settings.Data.ActiveServerId = null;
        _settings.Data.ServerUrl = null;
        _settings.Data.AccessToken = null;
        _settings.Data.RefreshToken = null;
        _settings.Data.WebhookId = null;
        _settings.Data.WebhookSecret = null;
        _settings.Data.CloudhookUrl = null;
        _settings.Data.RemoteUiUrl = null;
        await _settings.SaveAsync();
    }

    public void Dispose()
    {
        _httpClient.Dispose();
        _refreshLock.Dispose();
    }
}
