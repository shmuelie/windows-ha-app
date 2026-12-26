using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HAWindows.Models;

namespace HAWindows.Services;

/// <summary>
/// Sends webhook messages to the Home Assistant instance.
/// Handles URL fallback: cloudhook → remote UI → local instance.
/// </summary>
public sealed class WebhookService
{
    private readonly SettingsService _settings;
    private readonly HaApiService _api;
    private readonly AppLogger _logger;
    private string? _activeWebhookUrl;

    public event Action? RegistrationExpired;

    public string? ActiveWebhookUrl => _activeWebhookUrl;
    public DateTimeOffset? LastSuccessUtc { get; private set; }
    public string? LastError { get; private set; }

    public WebhookService(SettingsService settings, HaApiService api, AppLogger? logger = null)
    {
        _settings = settings;
        _api = api;
        _logger = logger ?? AppLogger.Shared;
    }

    public void Reset()
    {
        _activeWebhookUrl = null;
        LastError = null;
    }

    internal List<string> GetWebhookUrls()
    {
        var urls = new List<string>();
        var webhookId = _settings.Data.WebhookId;

        if (!string.IsNullOrEmpty(webhookId))
        {
            var localUrl = !string.IsNullOrEmpty(_settings.Data.ServerUrl)
                ? $"{_settings.Data.ServerUrl.TrimEnd('/')}/api/webhook/{webhookId}"
                : null;
            var cloudUrl = !string.IsNullOrEmpty(_settings.Data.CloudhookUrl)
                ? _settings.Data.CloudhookUrl
                : null;
            var remoteUrl = !string.IsNullOrEmpty(_settings.Data.RemoteUiUrl)
                ? $"{_settings.Data.RemoteUiUrl.TrimEnd('/')}/api/webhook/{webhookId}"
                : null;

            if (IsOnHomeWifi(_settings.Data.HomeWifiSsid))
            {
                if (localUrl != null) urls.Add(localUrl);
                if (cloudUrl != null) urls.Add(cloudUrl);
                if (remoteUrl != null) urls.Add(remoteUrl);
            }
            else
            {
                if (cloudUrl != null) urls.Add(cloudUrl);
                if (remoteUrl != null) urls.Add(remoteUrl);
                if (localUrl != null) urls.Add(localUrl);
            }
        }

        return urls;
    }

    internal static bool IsOnHomeWifi(string? homeWifiSsid)
    {
        if (string.IsNullOrWhiteSpace(homeWifiSsid))
            return false;

        try
        {
            var profile = Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            if (profile?.IsWlanConnectionProfile == true)
            {
                var currentSsid = profile.WlanConnectionProfileDetails?.GetConnectedSsid();
                return string.Equals(currentSsid, homeWifiSsid.Trim(), StringComparison.OrdinalIgnoreCase);
            }
        }
        catch { }

        return false;
    }

    public async Task<string?> SendAsync(string type, object? data = null)
    {
        var sentWebhookId = _settings.Data.WebhookId;
        var webhookUrls = GetWebhookUrls();
        if (webhookUrls.Count == 0) return null;

        var payload = new WebhookRequest { Type = type, Data = data };
        var json = JsonSerializer.Serialize(payload, AppJsonContext.Default.WebhookRequest);

        // Try cached URL first (only if it still matches current configured URLs)
        var cachedUrl = _activeWebhookUrl;
        if (cachedUrl != null && webhookUrls.Contains(cachedUrl, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var response = await _api.PostRawAsync(cachedUrl, json);
                if (response.IsSuccessStatusCode)
                {
                    LastSuccessUtc = DateTimeOffset.UtcNow;
                    LastError = null;
                    return await response.Content.ReadAsStringAsync();
                }

                if (response.StatusCode == HttpStatusCode.Gone)
                {
                    LastError = "Registration deleted (HTTP 410)";
                    _logger.Warning("Webhook", $"Webhook '{type}' returned HTTP 410 Gone; registration deleted.");
                    await HandleRegistrationDeletedAsync(sentWebhookId);
                    throw new InvalidOperationException("Registration deleted (410). Re-register required.");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                _activeWebhookUrl = null;
                LastError = ex.Message;
                _logger.Warning("Webhook", $"Cached webhook URL failed for '{type}': {ex.Message}");
            }
        }
        else if (cachedUrl != null)
        {
            _activeWebhookUrl = null;
        }

        // Fallback through URL priority
        foreach (var url in webhookUrls)
        {
            if (string.Equals(url, cachedUrl, StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                using var response = await _api.PostRawAsync(url, json);
                if (response.IsSuccessStatusCode)
                {
                    if (string.Equals(_settings.Data.WebhookId, sentWebhookId, StringComparison.Ordinal))
                        _activeWebhookUrl = url;
                    LastSuccessUtc = DateTimeOffset.UtcNow;
                    LastError = null;
                    return await response.Content.ReadAsStringAsync();
                }

                if (response.StatusCode == HttpStatusCode.Gone)
                {
                    LastError = "Registration deleted (HTTP 410)";
                    _logger.Warning("Webhook", $"Webhook '{type}' returned HTTP 410 Gone; registration deleted.");
                    await HandleRegistrationDeletedAsync(sentWebhookId);
                    throw new InvalidOperationException("Registration deleted (410). Re-register required.");
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                LastError = ex.Message;
                _logger.Warning("Webhook", $"Webhook URL failed for '{type}': {ex.Message}");
                continue;
            }
        }

        _logger.Error("Webhook", $"All webhook URLs failed for '{type}'.");
        return null;
    }

    private async Task HandleRegistrationDeletedAsync(string? expiredWebhookId)
    {
        // Ignore stale 410 responses if a newer registration has already replaced the webhook ID
        if (string.IsNullOrEmpty(expiredWebhookId) ||
            !string.Equals(_settings.Data.WebhookId, expiredWebhookId, StringComparison.Ordinal))
        {
            return;
        }

        _activeWebhookUrl = null;
        _settings.Data.WebhookId = null;
        _settings.Data.WebhookSecret = null;
        _settings.Data.CloudhookUrl = null;
        await _settings.SaveAsync();
        RegistrationExpired?.Invoke();
    }

    public async Task<T?> SendAsync<T>(string type, JsonTypeInfo<T> responseTypeInfo, object? data = null) where T : class
    {
        var responseJson = await SendAsync(type, data);
        if (string.IsNullOrEmpty(responseJson)) return default;

        try
        {
            return JsonSerializer.Deserialize(responseJson, responseTypeInfo);
        }
        catch
        {
            return default;
        }
    }

    public async Task<bool> RegisterSensorAsync(SensorRegistration sensor)
    {
        return await SendAsync("register_sensor", sensor) != null;
    }

    public async Task<Dictionary<string, SensorUpdateResult>?> UpdateSensorsAsync(IEnumerable<SensorUpdate> updates)
    {
        var responseJson = await SendAsync("update_sensor_states", updates.ToArray());
        if (string.IsNullOrEmpty(responseJson)) return null;

        try
        {
            return JsonSerializer.Deserialize(responseJson, AppJsonContext.Default.DictionaryStringSensorUpdateResult);
        }
        catch
        {
            return null;
        }
    }

    public async Task UpdateLocationAsync(LocationUpdateData location)
    {
        await SendAsync("update_location", location);
    }

    public async Task CallServiceAsync(string domain, string service, Dictionary<string, object>? serviceData = null)
    {
        await SendAsync("call_service", new CallServiceData
        {
            Domain = domain,
            Service = service,
            ServiceData = serviceData
        });
    }

    public async Task<string?> ProcessConversationAsync(string text, string? language = null, string? conversationId = null)
    {
        return await SendAsync("conversation_process", new ConversationProcessData
        {
            Text = text,
            Language = language,
            ConversationId = conversationId,
        });
    }

    public async Task<string?> RenderTemplateAsync(string key, string template, Dictionary<string, object>? variables = null)
    {
        var data = new Dictionary<string, object>
        {
            [key] = new Dictionary<string, object?>
            {
                ["template"] = template,
                ["variables"] = variables,
            }
        };
        return await SendAsync("render_template", data);
    }
}
