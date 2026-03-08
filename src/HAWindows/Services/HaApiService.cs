using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace HAWindows.Services;

/// <summary>
/// HTTP client for Home Assistant REST API with automatic token management.
/// </summary>
public sealed class HaApiService
{
    private readonly SettingsService _settings;
    private readonly TokenService _tokenService;
    private readonly HttpClient _client;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public HaApiService(SettingsService settings, TokenService tokenService)
    {
        _settings = settings;
        _tokenService = tokenService;
        _client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    private string BaseUrl => _settings.Data.ServerUrl ?? "";

    private async Task SetAuthHeaderAsync()
    {
        var token = await _tokenService.GetAccessTokenAsync();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<T?> GetAsync<T>(string path) where T : class
    {
        await SetAuthHeaderAsync();
        var response = await _client.GetAsync($"{BaseUrl}{path}");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, JsonOptions);
    }

    public async Task<TResponse?> PostAsync<TRequest, TResponse>(string path, TRequest data)
        where TResponse : class
    {
        await SetAuthHeaderAsync();
        var json = JsonSerializer.Serialize(data, JsonOptions);
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await _client.PostAsync($"{BaseUrl}{path}", content);
        response.EnsureSuccessStatusCode();
        var responseJson = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<TResponse>(responseJson, JsonOptions);
    }

    public async Task<HttpResponseMessage> PostRawAsync(string url, string json)
    {
        var content = new StringContent(json, Encoding.UTF8, "application/json");
        return await _client.PostAsync(url, content);
    }

    public async Task<string> GetRawAsync(string path)
    {
        await SetAuthHeaderAsync();
        var response = await _client.GetAsync($"{BaseUrl}{path}");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync();
    }
}
