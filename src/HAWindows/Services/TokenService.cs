using System.Net.Http;
using System.Text.Json;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Manages OAuth2 tokens: storage, refresh, and revocation.
/// </summary>
public sealed class TokenService
{
    private readonly SettingsService _settings;
    private DateTime _tokenExpiry = DateTime.MinValue;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public const string ClientId = "https://github.com/shmuelie/windows-ha-app";

    public TokenService(SettingsService settings)
    {
        _settings = settings;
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

            using var client = new HttpClient();
            var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = _settings.Data.RefreshToken,
                ["client_id"] = ClientId,
            });

            using var response = await client.PostAsync($"{_settings.Data.ServerUrl}/auth/token", content);
            if (!response.IsSuccessStatusCode) return null;

            var json = await response.Content.ReadAsStringAsync();
            var tokenResponse = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);
            if (tokenResponse == null) return null;

            _settings.Data.AccessToken = tokenResponse.AccessToken;
            _tokenExpiry = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn - 30);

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
        using var client = new HttpClient();
        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["client_id"] = ClientId,
        });

        using var response = await client.PostAsync($"{serverUrl}/auth/token", content);
        if (!response.IsSuccessStatusCode) return null;

        var json = await response.Content.ReadAsStringAsync();
        var tokenResponse = JsonSerializer.Deserialize(json, AppJsonContext.Default.TokenResponse);
        if (tokenResponse == null) return null;

        _settings.Data.ServerUrl = serverUrl;
        _settings.Data.AccessToken = tokenResponse.AccessToken;
        _settings.Data.RefreshToken = tokenResponse.RefreshToken ?? _settings.Data.RefreshToken;
        _tokenExpiry = DateTime.UtcNow.AddSeconds(tokenResponse.ExpiresIn - 30);

        await _settings.SaveAsync();
        return tokenResponse;
    }

    public async Task RevokeAsync()
    {
        if (string.IsNullOrEmpty(_settings.Data.RefreshToken) || string.IsNullOrEmpty(_settings.Data.ServerUrl))
            return;

        try
        {
            using var client = new HttpClient();
            var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["token"] = _settings.Data.RefreshToken,
                ["action"] = "revoke",
            });

            using var _ = await client.PostAsync($"{_settings.Data.ServerUrl}/auth/token", content);
        }
        catch { }

        _settings.Data.AccessToken = null;
        _settings.Data.RefreshToken = null;
        _settings.Data.WebhookId = null;
        _settings.Data.WebhookSecret = null;
        _settings.Data.CloudhookUrl = null;
        _settings.Data.RemoteUiUrl = null;
        await _settings.SaveAsync();
    }
}
