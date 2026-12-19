using System.Text.Json;
using System.Text.Json.Serialization;
using HAWindows.Models;

namespace HAWindows;

/// <summary>
/// JSON source generator context for NativeAOT compatibility.
/// Provides compile-time serialization metadata for all types used with System.Text.Json.
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(TokenResponse))]
[JsonSerializable(typeof(RegistrationRequest))]
[JsonSerializable(typeof(RegistrationResponse))]
[JsonSerializable(typeof(WebhookRequest))]
[JsonSerializable(typeof(LocationUpdateData))]
[JsonSerializable(typeof(CallServiceData))]
[JsonSerializable(typeof(FireEventData))]
[JsonSerializable(typeof(UpdateRegistrationData))]
[JsonSerializable(typeof(ConversationProcessData))]
[JsonSerializable(typeof(SensorRegistration))]
[JsonSerializable(typeof(SensorUpdate))]
[JsonSerializable(typeof(SensorUpdate[]))]
[JsonSerializable(typeof(SensorUpdateResult))]
[JsonSerializable(typeof(SensorUpdateError))]
[JsonSerializable(typeof(Dictionary<string, SensorUpdateResult>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(Dictionary<string, object?>))]
[JsonSerializable(typeof(List<Dictionary<string, object>>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
[JsonSerializable(typeof(WebSocketAuthMessage))]
[JsonSerializable(typeof(WebSocketSubscribeMessage))]
[JsonSerializable(typeof(WebSocketConfirmMessage))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = false)]
public partial class AppJsonContext : JsonSerializerContext;

/// <summary>
/// Same as AppJsonContext but with WriteIndented for settings file.
/// </summary>
[JsonSerializable(typeof(AppSettings))]
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true)]
public partial class SettingsJsonContext : JsonSerializerContext;

// Strongly-typed DTOs to replace anonymous types in WebSocketService
public sealed class WebSocketAuthMessage
{
    [JsonPropertyName("type")]
    public string Type { get; set; } = "auth";

    [JsonPropertyName("access_token")]
    public string AccessToken { get; set; } = "";
}

public sealed class WebSocketSubscribeMessage
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "mobile_app/push_notification_channel";

    [JsonPropertyName("webhook_id")]
    public string WebhookId { get; set; } = "";

    [JsonPropertyName("support_confirm")]
    public bool SupportConfirm { get; set; } = true;
}

public sealed class WebSocketConfirmMessage
{
    [JsonPropertyName("id")]
    public int Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "mobile_app/push_notification_confirm";

    [JsonPropertyName("webhook_id")]
    public string WebhookId { get; set; } = "";

    [JsonPropertyName("confirm_id")]
    public string ConfirmId { get; set; } = "";
}
