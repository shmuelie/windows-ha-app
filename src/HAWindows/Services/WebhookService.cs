using System.Text;
using System.Text.Json;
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
    private string? _activeWebhookUrl;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    public WebhookService(SettingsService settings, HaApiService api)
    {
        _settings = settings;
        _api = api;
    }

    private List<string> GetWebhookUrls()
    {
        var urls = new List<string>();
        var webhookId = _settings.Data.WebhookId;

        if (!string.IsNullOrEmpty(webhookId))
        {
            if (!string.IsNullOrEmpty(_settings.Data.CloudhookUrl))
                urls.Add(_settings.Data.CloudhookUrl);

            if (!string.IsNullOrEmpty(_settings.Data.RemoteUiUrl))
                urls.Add($"{_settings.Data.RemoteUiUrl.TrimEnd('/')}/api/webhook/{webhookId}");

            if (!string.IsNullOrEmpty(_settings.Data.ServerUrl))
                urls.Add($"{_settings.Data.ServerUrl.TrimEnd('/')}/api/webhook/{webhookId}");
        }

        return urls;
    }

    public async Task<string?> SendAsync(string type, object? data = null)
    {
        var webhookUrls = GetWebhookUrls();
        if (webhookUrls.Count == 0) return null;

        var payload = new WebhookRequest { Type = type, Data = data };
        var json = JsonSerializer.Serialize(payload, JsonOptions);

        // Try cached URL first
        if (_activeWebhookUrl != null)
        {
            try
            {
                using var response = await _api.PostRawAsync(_activeWebhookUrl, json);
                if (response.IsSuccessStatusCode)
                    return await response.Content.ReadAsStringAsync();

                if ((int)response.StatusCode == 410)
                    throw new InvalidOperationException("Registration deleted (410).");
            }
            catch (HttpRequestException)
            {
                _activeWebhookUrl = null;
            }
        }

        // Fallback through URL priority
        foreach (var url in webhookUrls)
        {
            try
            {
                using var response = await _api.PostRawAsync(url, json);
                if (response.IsSuccessStatusCode)
                {
                    _activeWebhookUrl = url;
                    return await response.Content.ReadAsStringAsync();
                }

                if ((int)response.StatusCode == 410)
                    throw new InvalidOperationException("Registration deleted (410). Re-register required.");
            }
            catch (HttpRequestException)
            {
                continue;
            }
        }

        return null;
    }

    public async Task<T?> SendAsync<T>(string type, object? data = null) where T : class
    {
        var responseJson = await SendAsync(type, data);
        if (string.IsNullOrEmpty(responseJson)) return default;

        try
        {
            return JsonSerializer.Deserialize<T>(responseJson, JsonOptions);
        }
        catch
        {
            return default;
        }
    }

    public async Task RegisterSensorAsync(SensorRegistration sensor)
    {
        await SendAsync("register_sensor", sensor);
    }

    public async Task<Dictionary<string, SensorUpdateResult>?> UpdateSensorsAsync(IEnumerable<SensorUpdate> updates)
    {
        var responseJson = await SendAsync("update_sensor_states", updates.ToArray());
        if (string.IsNullOrEmpty(responseJson)) return null;

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, SensorUpdateResult>>(responseJson, JsonOptions);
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
