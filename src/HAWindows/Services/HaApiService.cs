using System.Diagnostics.CodeAnalysis;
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

    public HaApiService(SettingsService settings, TokenService tokenService)
    {
        _settings = settings;
        _tokenService = tokenService;
        _client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    private string BaseUrl => _settings.Data.ServerUrl ?? "";

    private async Task<HttpRequestMessage> CreateAuthenticatedRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        var token = await _tokenService.GetAccessTokenAsync();
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types registered in AppJsonContext")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JsonSerializerIsReflectionEnabledByDefault=true")]
    public async Task<T?> GetAsync<T>(string path) where T : class
    {
        using var request = await CreateAuthenticatedRequest(HttpMethod.Get, $"{BaseUrl}{path}");
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, AppJsonContext.Default.Options);
    }

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Types registered in AppJsonContext")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "JsonSerializerIsReflectionEnabledByDefault=true")]
    public async Task<TResponse?> PostAsync<TRequest, TResponse>(string path, TRequest data)
        where TResponse : class
    {
        using var request = await CreateAuthenticatedRequest(HttpMethod.Post, $"{BaseUrl}{path}");
        var json = JsonSerializer.Serialize(data, AppJsonContext.Default.Options);
        request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var responseJson = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<TResponse>(responseJson, AppJsonContext.Default.Options);
    }

    public async Task<HttpResponseMessage> PostRawAsync(string url, string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await _client.PostAsync(url, content);
    }

    public async Task<string> GetRawAsync(string path)
    {
        using var request = await CreateAuthenticatedRequest(HttpMethod.Get, $"{BaseUrl}{path}");
        using var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }

    public void Dispose() => _client.Dispose();
}
