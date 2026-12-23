using System.Text.Json.Serialization;

namespace HAWindows.Models;

public sealed class WebhookRequest
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("data")]
    public object? Data { get; set; }
}

public sealed class LocationUpdateData
{
    [JsonPropertyName("gps")]
    public double[]? Gps { get; set; }

    [JsonPropertyName("gps_accuracy")]
    public int? GpsAccuracy { get; set; }

    [JsonPropertyName("battery")]
    public int? Battery { get; set; }

    [JsonPropertyName("speed")]
    public int? Speed { get; set; }

    [JsonPropertyName("altitude")]
    public int? Altitude { get; set; }

    [JsonPropertyName("course")]
    public int? Course { get; set; }

    [JsonPropertyName("vertical_accuracy")]
    public int? VerticalAccuracy { get; set; }
}

public sealed class CallServiceData
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = "";

    [JsonPropertyName("service")]
    public string Service { get; set; } = "";

    [JsonPropertyName("service_data")]
    public Dictionary<string, object>? ServiceData { get; set; }
}

public sealed class FireEventData
{
    [JsonPropertyName("event_type")]
    public string EventType { get; set; } = "";

    [JsonPropertyName("event_data")]
    public Dictionary<string, object>? EventData { get; set; }
}

public sealed class UpdateRegistrationData
{
    [JsonPropertyName("app_version")]
    public string? AppVersion { get; set; }

    [JsonPropertyName("device_name")]
    public string? DeviceName { get; set; }

    [JsonPropertyName("manufacturer")]
    public string? Manufacturer { get; set; }

    [JsonPropertyName("model")]
    public string? Model { get; set; }

    [JsonPropertyName("os_version")]
    public string? OsVersion { get; set; }

    [JsonPropertyName("app_data")]
    public Dictionary<string, object>? AppData { get; set; }
}

public sealed class ConversationProcessData
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("language")]
    public string? Language { get; set; }

    [JsonPropertyName("conversation_id")]
    public string? ConversationId { get; set; }
}
