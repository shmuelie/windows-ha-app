using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HAWindows.Services;

/// <summary>
/// HTTP client for Home Assistant REST API with automatic token management.
/// </summary>
public sealed class HaApiService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly HttpClient _client;

    public HaApiService(SettingsService settings, TokenService tokenService, HttpMessageHandler? handler = null)
    {
        _settings = settings;
        _tokenService = tokenService;
        _client = handler != null
            ? new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) }
            : new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    private string BaseUrl => (_settings.Data.ServerUrl ?? "").TrimEnd('/');

    private async Task<HttpResponseMessage> SendAuthenticatedWithRetryAsync(
        Func<string, HttpRequestMessage> requestFactory)
    {
        var token = await _tokenService.GetAccessTokenAsync();
        if (string.IsNullOrEmpty(token))
            throw new InvalidOperationException("No valid access token available.");

        using var request = requestFactory(token);
        var response = await _client.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;

        response.Dispose();
        var refreshedToken = await _tokenService.GetAccessTokenAsync(forceRefresh: true);
        if (string.IsNullOrEmpty(refreshedToken))
            throw new HttpRequestException("Unauthorized and token refresh failed.", null, HttpStatusCode.Unauthorized);

        using var retryRequest = requestFactory(refreshedToken);
        return await _client.SendAsync(retryRequest);
    }

    private HttpRequestMessage BuildRequest(HttpMethod method, string url, string token, string? jsonBody = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (jsonBody != null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        return request;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types registered in AppJsonContext")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JsonSerializerIsReflectionEnabledByDefault=true")]
    public async Task<T?> GetAsync<T>(string path) where T : class
    {
        using var response = await SendAuthenticatedWithRetryAsync(
            token => BuildRequest(HttpMethod.Get, $"{BaseUrl}{path}", token));
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, AppJsonContext.Default.Options);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types registered in AppJsonContext")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JsonSerializerIsReflectionEnabledByDefault=true")]
    public async Task<TResponse?> PostAsync<TRequest, TResponse>(string path, TRequest data)
        where TResponse : class
    {
        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.Options);
        using var response = await SendAuthenticatedWithRetryAsync(
            token => BuildRequest(HttpMethod.Post, $"{BaseUrl}{path}", token, json));
        response.EnsureSuccessStatusCode();
        var responseJson = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<TResponse>(responseJson, AppJsonContext.Default.Options);
    }

    public async Task<HttpResponseMessage> PostRawAsync(string url, string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await _client.PostAsync(url, content);
    }

    public async Task<string> GetRawAsync(string path)
    {
        using var response = await SendAuthenticatedWithRetryAsync(
            token => BuildRequest(HttpMethod.Get, $"{BaseUrl}{path}", token));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    public void Dispose() => _client.Dispose();
}
